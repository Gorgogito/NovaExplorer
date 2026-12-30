using System.Text;
using NovaExplorer.Core.Data;
using NovaExplorer.Core.Services;

namespace NovaExplorer.Core.AdBlock;

public enum AdBlockState { Loading, Ready, NoLists, Error, Disabled }

/// <summary>Orquesta listas, motor nativo, caché binaria, actualización diaria y lista de sitios permitidos.</summary>
public sealed class AdBlockService : IDisposable
{
    private readonly NovaDatabase _db;
    private readonly SettingsService _settings;
    private readonly FilterListStore _store;
    private readonly string _cachePath, _fingerprintPath;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _buildLock = new(1, 1);
    private readonly object _allowLock = new();
    private HashSet<string> _allow = [];
    private volatile AdBlockEngine? _engine;
    private long _totalBlocked;

    /// <summary>El catálogo con lo que el usuario haya activado o desactivado.</summary>
    public IReadOnlyList<FilterList> Lists { get; private set; } = FilterListCatalog.Defaults;
    public AdBlockState State { get; private set; } = AdBlockState.Loading;
    public string StatusText { get; private set; } = "Cargando listas…";
    public DateTime? LastUpdateUtc { get; private set; }
    public long TotalBlocked => Interlocked.Read(ref _totalBlocked);
    public event Action? StatusChanged;

    public AdBlockService(NovaDatabase db, SettingsService settings, string? dataDir = null, HttpClient? http = null)
    {
        _db = db;
        _settings = settings;
        dataDir ??= Path.Combine(NovaExplorer.Core.AppPaths.DataDir, "adblock");
        _store = new FilterListStore(dataDir, http);
        _enabled = settings.Get("adblock_enabled") != "0";
        _cachePath = Path.Combine(dataDir, "engine.bin");
        _fingerprintPath = Path.Combine(dataDir, "engine.fp");
        LoadAllowlist();
        LoadListChoices();
    }

    private volatile bool _enabled;

    /// <summary>Interruptor global. Se cachea en memoria: se consulta en cada petición de red.</summary>
    public bool Enabled
    {
        get => _enabled;
        set { _enabled = value; _settings.Set("adblock_enabled", value ? "1" : "0"); Report(value ? (_engine is null ? AdBlockState.Loading : AdBlockState.Ready) : AdBlockState.Disabled, null); }
    }

    public AdBlockEngine? Engine => _engine;

    /// <summary>Espera (hasta <paramref name="timeout"/>) a que el motor esté construido; devuelve cuánto esperó. Sin motor no se bloquea nada.</summary>
    public async Task<TimeSpan> WaitReadyAsync(TimeSpan timeout)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (_engine is null && State == AdBlockState.Loading && sw.Elapsed < timeout) await Task.Delay(20);
        return sw.Elapsed;
    }

    // ───────────── Consulta ─────────────

    public CheckResult Check(string url, string sourceUrl, string requestType)
    {
        var e = _engine;
        if (e is null || !Enabled) return CheckResult.Allow;
        var r = e.Check(url, sourceUrl, requestType);
        if (r.Blocked && !r.IsException) Interlocked.Increment(ref _totalBlocked);
        return r;
    }

    public CosmeticResources Cosmetic(string url) => _engine?.Cosmetic(url) ?? CosmeticResources.Empty;

    // ───────────── Sitios permitidos ─────────────

    /// <summary>Lee la lista de la base de datos: al arrancar, al cambiarla y cuando la modifica la sincronización.</summary>
    public void LoadAllowlist()
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT host FROM adblock_allow";
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var r = cmd.ExecuteReader();
        while (r.Read()) set.Add(r.GetString(0));
        lock (_allowLock) _allow = set;
    }

    /// <summary>true si el host, o alguno de sus dominios padre, está en la lista de permitidos.</summary>
    public bool IsAllowlisted(string? host)
    {
        if (string.IsNullOrEmpty(host)) return false;
        lock (_allowLock)
        {
            if (_allow.Count == 0) return false;
            var h = host;
            while (true)
            {
                if (_allow.Contains(h)) return true;
                var dot = h.IndexOf('.');
                if (dot < 0 || h.IndexOf('.', dot + 1) < 0) return false; // no probar el TLD suelto
                h = h[(dot + 1)..];
            }
        }
    }

    public void SetAllowlisted(string host, bool allowed)
    {
        if (string.IsNullOrWhiteSpace(host)) return;
        using (var c = _db.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = allowed ? "INSERT OR IGNORE INTO adblock_allow(host) VALUES($h)" : "DELETE FROM adblock_allow WHERE host=$h";
            cmd.Parameters.AddWithValue("$h", host.ToLowerInvariant());
            cmd.ExecuteNonQuery();
        }
        LoadAllowlist();
    }

    // ───────────── Listas elegidas y reglas propias ─────────────

    private const string ListsKey = "adblock_lists";

    /// <summary>Solo se guarda lo que difiere del catálogo («id=1,id=0»), para que sus valores por defecto puedan cambiar.</summary>
    private void LoadListChoices()
    {
        var saved = (_settings.Get(ListsKey) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('='))
            .Where(x => x.Length == 2).GroupBy(x => x[0]).ToDictionary(g => g.Key, g => g.Last()[1] == "1");
        Lists = [.. FilterListCatalog.Defaults.Select(l => l with { Enabled = saved.TryGetValue(l.Id, out var on) ? on : l.Enabled })];
    }

    /// <summary>Guarda qué listas se usan y las reglas propias, descarga lo que falte y reconstruye el motor. Devuelve las listas que no se pudieron descargar.</summary>
    public async Task<List<FilterList>> ApplyAsync(IReadOnlySet<string> enabledIds, string customText)
    {
        _settings.Set(ListsKey, string.Join(',', FilterListCatalog.Defaults.Where(l => l.Enabled != enabledIds.Contains(l.Id)).Select(l => $"{l.Id}={(l.Enabled ? 0 : 1)}")));
        LoadListChoices();
        lock (_customLock) WriteCustom(customText);
        var lists = Lists;
        if (lists.Any(l => l.Enabled && !File.Exists(_store.PathFor(l)))) await _store.UpdateAsync(lists.Where(l => !File.Exists(_store.PathFor(l))), force: false, _cts.Token);
        await TryBuildFromDiskAsync();
        return [.. lists.Where(l => l.Enabled && !File.Exists(_store.PathFor(l)))];
    }

    /// <summary>Fecha de la última descarga o comprobación de una lista; null si no está en disco.</summary>
    public DateTime? ListDate(FilterList l) => File.Exists(_store.PathFor(l)) ? File.GetLastWriteTime(_store.PathFor(l)) : null;

    private readonly object _customLock = new();

    public string CustomText { get { lock (_customLock) return File.Exists(_store.CustomPath) ? File.ReadAllText(_store.CustomPath) : ""; } }

    private void WriteCustom(string text)
    {
        if (text == CustomText) return;
        var tmp = _store.CustomPath + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, _store.CustomPath, overwrite: true);
    }

    /// <summary>Añade una regla propia (si no estaba) y la pone en marcha.</summary>
    public async Task AddCustomRuleAsync(string rule)
    {
        lock (_customLock)
        {
            var text = CustomText;
            if (CustomRules.Lines(text).Contains(rule)) return;
            WriteCustom((text.Length == 0 || text.EndsWith('\n') ? text : text + "\n") + rule + "\n");
        }
        await TryBuildFromDiskAsync();
    }

    public async Task RemoveCustomRulesAsync(IReadOnlyCollection<string> rules)
    {
        lock (_customLock) WriteCustom(string.Join('\n', CustomText.Split('\n').Where(l => !rules.Contains(l.Trim()))));
        await TryBuildFromDiskAsync();
    }

    // ───────────── Ciclo de vida ─────────────

    /// <summary>Carga el motor (caché → listas locales → descarga) y programa actualizaciones diarias.</summary>
    public async Task InitializeAsync()
    {
        try
        {
            if (!await TryBuildFromDiskAsync())
            {
                Report(AdBlockState.Loading, "Descargando listas por primera vez…");
                await _store.UpdateAsync(Lists, force: false, _cts.Token);
                if (!await TryBuildFromDiskAsync(forceRebuild: true))
                    Report(AdBlockState.NoLists, "Sin listas: revisa tu conexión");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Report(AdBlockState.Error, "Error al cargar: " + ex.Message);
        }
        _ = Task.Run(UpdateLoopAsync);
    }

    private async Task UpdateLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                await UpdateListsAsync(force: false);
                await Task.Delay(TimeSpan.FromHours(1), _cts.Token);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Descarga listas (si hace falta) y reconstruye el motor. Devuelve true si hubo cambios.</summary>
    public async Task<bool> UpdateListsAsync(bool force)
    {
        try
        {
            var changed = await _store.UpdateAsync(Lists, force, _cts.Token);
            if (changed || _engine is null) await TryBuildFromDiskAsync(forceRebuild: changed);
            return changed;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            Report(AdBlockState.Error, "Error al actualizar: " + ex.Message);
            return false;
        }
    }

    private async Task<bool> TryBuildFromDiskAsync(bool forceRebuild = false)
    {
        await _buildLock.WaitAsync(_cts.Token);
        try
        {
            var built = await Task.Run(() => BuildEngine(forceRebuild));
            if (built is null) return false;
            var old = Interlocked.Exchange(ref _engine, built);
            if (old is not null) _ = Task.Delay(TimeSpan.FromSeconds(30)).ContinueWith(_ => old.Dispose());
            LastUpdateUtc = File.Exists(_store.ResourcesPath) ? File.GetLastWriteTimeUtc(_store.ResourcesPath) : DateTime.UtcNow;
            Report(Enabled ? AdBlockState.Ready : AdBlockState.Disabled, null);
            return true;
        }
        finally { _buildLock.Release(); }
    }

    private AdBlockEngine? BuildEngine(bool forceRebuild)
    {
        var native = NativeVersion();
        var fp = _store.Fingerprint(Lists, native);
        var lists = Lists;
        var available = lists.Where(l => l.Enabled && File.Exists(_store.PathFor(l))).ToList();
        // Sin ninguna lista activada el motor se queda solo con las reglas propias; con listas activadas y ninguna en disco, falta descargarlas.
        if (available.Count == 0 && lists.Any(l => l.Enabled) && !File.Exists(_store.CustomPath)) return null;

        AdBlockEngine? engine = null;
        if (!forceRebuild && File.Exists(_cachePath) && File.Exists(_fingerprintPath) && File.ReadAllText(_fingerprintPath) == fp)
            engine = AdBlockEngine.TryLoad(File.ReadAllBytes(_cachePath));

        if (engine is null)
        {
            var sb = new StringBuilder("\n");
            foreach (var l in available) sb.Append(File.ReadAllText(_store.PathFor(l))).Append('\n');
            if (File.Exists(_store.CustomPath)) sb.Append(File.ReadAllText(_store.CustomPath)).Append('\n');
            engine = AdBlockEngine.Create(sb.ToString());
            if (engine.Serialize() is { } bytes)
            {
                File.WriteAllBytes(_cachePath, bytes);
                File.WriteAllText(_fingerprintPath, fp);
            }
        }

        var brave = File.Exists(_store.ResourcesPath) ? File.ReadAllText(_store.ResourcesPath) : null;
        engine.SetResources(NovaScriptlets.Merge(brave));
        return engine;
    }

    private static string NativeVersion()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "nova_adblock.dll");
        var fi = new FileInfo(path);
        return fi.Exists ? $"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}" : "none";
    }

    private void Report(AdBlockState state, string? text)
    {
        State = state;
        StatusText = text ?? state switch
        {
            AdBlockState.Ready => "Protección activa",
            AdBlockState.Disabled => "Protección desactivada",
            AdBlockState.Loading => "Cargando listas…",
            AdBlockState.NoLists => "Sin listas",
            _ => "Error",
        };
        StatusChanged?.Invoke();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _engine?.Dispose();
        _cts.Dispose();
    }
}
