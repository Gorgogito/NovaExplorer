using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NovaExplorer.Core.Data;

namespace NovaExplorer.Core.Services;

/// <summary>Estado sincronizable: por tipo, clave → valor (texto/JSON).</summary>
public sealed class SyncState
{
    public SortedDictionary<string, string> Bookmarks { get; set; } = [];
    /// <summary>Carpeta de cada marcador que tiene una. Aparte de <see cref="Bookmarks"/>: las versiones ≤ 1.3 lo ignoran sin borrarlo.</summary>
    public SortedDictionary<string, string> Folders { get; set; } = [];
    public SortedDictionary<string, string> SpeedDial { get; set; } = [];
    public SortedDictionary<string, string> Allow { get; set; } = [];
    public SortedDictionary<string, string> Apps { get; set; } = [];
    public SortedDictionary<string, string> Settings { get; set; } = [];

    /// <summary>Por tipo, clave → momento del último cambio (ms Unix). Una clave con marca y sin valor es un borrado. Null en archivos ≤ 1.2.5.</summary>
    public SortedDictionary<string, SortedDictionary<string, long>>? Stamps { get; set; }

    internal long MaxStamp => Stamps is null ? 0 : Stamps.Values.SelectMany(m => m.Values).DefaultIfEmpty().Max();

    /// <summary>Claves con valor o con marca de borrado.</summary>
    internal IEnumerable<string> KeysOf(string kind, SortedDictionary<string, string> map) =>
        Stamps is not null && Stamps.TryGetValue(kind, out var m) ? map.Keys.Union(m.Keys) : map.Keys;

    /// <summary>Marca de la clave: 1 si tiene valor pero no marca (formato antiguo) y -1 si no se sabe nada de ella.</summary>
    internal long StampOf(string kind, string key, string? value) =>
        Stamps is not null && Stamps.TryGetValue(kind, out var m) && m.TryGetValue(key, out var t) ? t : value is null ? -1 : 1;

    public IEnumerable<(string Kind, SortedDictionary<string, string> Map)> Kinds()
    {
        yield return ("bookmarks", Bookmarks); yield return ("speeddial", SpeedDial); yield return ("allow", Allow);
        yield return ("folders", Folders); yield return ("apps", Apps); yield return ("settings", Settings);
    }
}

public sealed record SyncResult(int Remotes, int Unreadable, int Added, int Removed, int Changed, bool Wrote);

public sealed class SyncPasswordException(string message) : Exception(message);

/// <summary>
/// Sincronización por carpeta compartida (OneDrive, Dropbox, Syncthing…) sin servidor. Cada dispositivo escribe SOLO su archivo
/// cifrado (<c>nova-&lt;id&gt;.nsync</c>) y lee los de los demás, de modo que nunca hay dos escritores sobre el mismo archivo.
/// Cada elemento lleva la marca de su último cambio (también los borrados) y gana el más reciente, de modo que el archivo de un
/// equipo apagado hace días no deshace nada.
/// No se sincronizan historial, sesión de pestañas ni cookies.
/// </summary>
public sealed class SyncService(NovaDatabase db, SettingsService settings)
{
    public static readonly string[] SyncedSettings =
        ["theme", "theme_id", "emoji_style", "search", "https_upgrade", "strip_tracking", "resource_saver", "accent", "aria_model", "shortcuts"];

    public const string FileExtension = ".nsync";

    public string DeviceId
    {
        get
        {
            var id = settings.Get("sync_device");
            if (string.IsNullOrEmpty(id)) { id = Guid.NewGuid().ToString("N")[..12]; settings.Set("sync_device", id); }
            return id;
        }
    }

    // ───────────── Mezcla (pura) ─────────────

    /// <summary>
    /// Une dos estados: por cada clave gana la marca más reciente (también si es un borrado). No depende del orden ni de cuántas
    /// veces se lea el mismo archivo, así que uno antiguo nunca deshace un cambio. A igual marca decide el valor, igual en todos los equipos.
    /// </summary>
    public static SyncState Merge(SyncState a, SyncState b)
    {
        var o = new SyncState { Stamps = [] };
        foreach (var (((kind, am), (_, bm)), (_, om)) in a.Kinds().Zip(b.Kinds()).Zip(o.Kinds()))
        {
            var stamps = o.Stamps[kind] = [];
            foreach (var k in a.KeysOf(kind, am).Union(b.KeysOf(kind, bm)))
            {
                am.TryGetValue(k, out var av); bm.TryGetValue(k, out var bv);
                var at = a.StampOf(kind, k, av); var bt = b.StampOf(kind, k, bv);
                var useA = at != bt ? at > bt : string.CompareOrdinal(av, bv) >= 0;   // null (borrado) es el menor
                if ((useA ? av : bv) is { } v) om[k] = v;
                stamps[k] = Math.Max(at, bt);
            }
        }
        return o;
    }

    /// <summary>
    /// Pone marcas al estado local comparándolo con el de la última sincronización: lo que no cambió conserva la suya y lo que
    /// cambió (o se borró) recibe una nueva. En la primera sincronización de un equipo (<paramref name="previous"/> null) manda
    /// lo que ya haya en la carpeta y lo demás se conserva.
    /// </summary>
    public static SyncState Stamp(SyncState? previous, SyncState local, SyncState remote, long clock)
    {
        // Un reloj atrasado no debe hacer que un cambio nuevo parezca más viejo que lo ya visto.
        var now = Math.Max(clock, Math.Max(previous?.MaxStamp ?? 0, remote.MaxStamp) + 1);
        local.Stamps = [];
        foreach (var ((kind, lm), (_, rm)) in local.Kinds().Zip(remote.Kinds()))
        {
            var stamps = local.Stamps[kind] = [];
            if (previous is null)
            {
                foreach (var k in lm.Keys) stamps[k] = rm.ContainsKey(k) ? 0 : now;
                continue;
            }
            var pm = previous.Kinds().First(x => x.Kind == kind).Map;
            foreach (var k in previous.KeysOf(kind, pm).Union(lm.Keys))
            {
                pm.TryGetValue(k, out var pv); lm.TryGetValue(k, out var lv);
                stamps[k] = pv == lv ? previous.StampOf(kind, k, pv) : now;
            }
        }
        return local;
    }

    /// <summary>Numera las apps de forma consecutiva, como quedan al guardarlas: si no, la siguiente lectura parecería un cambio local.</summary>
    private static void RenumberApps(SyncState s)
    {
        var i = 0;
        foreach (var (name, u, g, _) in ParseApps(s))
            s.Apps[name] = JsonSerializer.Serialize(new { u, g, i = i++ });
    }

    private static List<(string Name, string Url, string Glyph, int Index)> ParseApps(SyncState s)
    {
        var list = new List<(string Name, string Url, string Glyph, int Index)>();
        foreach (var (name, json) in s.Apps)
        {
            using var d = JsonDocument.Parse(json);
            list.Add((name, d.RootElement.GetProperty("u").GetString()!, d.RootElement.GetProperty("g").GetString()!, d.RootElement.GetProperty("i").GetInt32()));
        }
        return [.. list.OrderBy(a => a.Index)];
    }

    // ───────────── Lectura / aplicación local ─────────────

    public SyncState ReadLocal()
    {
        var s = new SyncState();
        using var c = db.Open();
        void Each(string sql, Action<System.Data.Common.DbDataReader> f)
        {
            using var cmd = c.CreateCommand(); cmd.CommandText = sql;
            using var r = cmd.ExecuteReader(); while (r.Read()) f(r);
        }
        Each("SELECT url,title,created_utc FROM bookmarks", r => s.Bookmarks[r.GetString(0)] = JsonSerializer.Serialize(new { t = r.GetString(1), c = r.GetString(2) }));
        Each("SELECT url,folder FROM bookmarks WHERE folder<>''", r => s.Folders[r.GetString(0)] = r.GetString(1));
        Each("SELECT url,title,position FROM speed_dial", r => s.SpeedDial[r.GetString(0)] = JsonSerializer.Serialize(new { t = r.GetString(1), p = r.GetInt32(2) }));
        Each("SELECT host FROM adblock_allow", r => s.Allow[r.GetString(0)] = "1");
        foreach (var k in SyncedSettings) if (settings.Get(k) is { } v) s.Settings[k] = v;
        try
        {
            if (settings.Get("sidebar_apps") is { } json)
            {
                var i = 0;
                foreach (var e in JsonDocument.Parse(json).RootElement.EnumerateArray())
                    s.Apps[e.GetProperty("Name").GetString()!] = JsonSerializer.Serialize(new { u = e.GetProperty("Url").GetString(), g = e.GetProperty("Glyph").GetString(), i = i++ });
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { }
        return s;
    }

    /// <summary>Deja la base local igual que <paramref name="m"/>. Devuelve (altas, bajas, cambios) respecto a lo que había.</summary>
    public (int Added, int Removed, int Changed) ApplyLocal(SyncState m, SyncState local)
    {
        int add = 0, rem = 0, chg = 0;
        foreach (var ((kind, map), (_, was)) in m.Kinds().Zip(local.Kinds()))
        {
            add += map.Keys.Count(k => !was.ContainsKey(k));
            rem += was.Keys.Count(k => !map.ContainsKey(k));
            chg += map.Count(kv => was.TryGetValue(kv.Key, out var o) && o != kv.Value);
        }

        using var c = db.Open();
        using var tx = c.BeginTransaction();
        void Exec(string sql, params (string, object)[] ps)
        {
            using var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = sql;
            foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v);
            cmd.ExecuteNonQuery();
        }
        foreach (var k in local.Bookmarks.Keys.Where(k => !m.Bookmarks.ContainsKey(k))) Exec("DELETE FROM bookmarks WHERE url=$u", ("$u", k));
        foreach (var (url, json) in m.Bookmarks)
        {
            using var d = JsonDocument.Parse(json);
            Exec("INSERT INTO bookmarks(title,url,created_utc) VALUES($t,$u,$c) ON CONFLICT(url) DO UPDATE SET title=$t, created_utc=$c",
                ("$t", d.RootElement.GetProperty("t").GetString()!), ("$u", url), ("$c", d.RootElement.GetProperty("c").GetString()!));
        }
        foreach (var url in m.Folders.Keys.Union(local.Folders.Keys))
            Exec("UPDATE bookmarks SET folder=$f WHERE url=$u", ("$f", m.Folders.GetValueOrDefault(url, "")), ("$u", url));
        foreach (var k in local.SpeedDial.Keys.Where(k => !m.SpeedDial.ContainsKey(k))) Exec("DELETE FROM speed_dial WHERE url=$u", ("$u", k));
        foreach (var (url, json) in m.SpeedDial)
        {
            using var d = JsonDocument.Parse(json);
            Exec("INSERT INTO speed_dial(title,url,position) VALUES($t,$u,$p) ON CONFLICT(url) DO UPDATE SET title=$t, position=$p",
                ("$t", d.RootElement.GetProperty("t").GetString()!), ("$u", url), ("$p", d.RootElement.GetProperty("p").GetInt32()));
        }
        foreach (var k in local.Allow.Keys.Where(k => !m.Allow.ContainsKey(k))) Exec("DELETE FROM adblock_allow WHERE host=$h", ("$h", k));
        foreach (var h in m.Allow.Keys) Exec("INSERT OR IGNORE INTO adblock_allow(host) VALUES($h)", ("$h", h));
        foreach (var k in SyncedSettings)
        {
            if (m.Settings.TryGetValue(k, out var v)) Exec("INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$k", k), ("$v", v));
            else if (local.Settings.ContainsKey(k)) Exec("DELETE FROM settings WHERE key=$k", ("$k", k));
        }
        if (m.Apps.Count > 0 || local.Apps.Count > 0)
        {
            var apps = ParseApps(m).Select(a => new { a.Name, a.Url, a.Glyph });
            Exec("INSERT INTO settings(key,value) VALUES('sidebar_apps',$v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$v", JsonSerializer.Serialize(apps)));
        }
        tx.Commit();
        return (add, rem, chg);
    }

    // ───────────── Sincronización ─────────────

    private static readonly JsonSerializerOptions Opt = new() { WriteIndented = false };

    private static byte[] Pack(SyncState s) => JsonSerializer.SerializeToUtf8Bytes(s, Opt);
    private static SyncState Unpack(byte[] b) => JsonSerializer.Deserialize<SyncState>(b, Opt) ?? new();

    /// <summary>Estado de la última sincronización de este equipo, o null si es la primera.</summary>
    private SyncState? LoadBase()
    {
        try { return settings.Get("sync_base") is { Length: > 0 } j ? Unpack(Encoding.UTF8.GetBytes(j)) : null; }
        catch (JsonException) { return null; }
    }

    public string OwnFile(string folder) => Path.Combine(folder, $"nova-{DeviceId}{FileExtension}");

    public SyncResult Run(string folder, string pass)
    {
        if (string.IsNullOrEmpty(pass)) throw new SyncPasswordException("Falta la contraseña de sincronización.");
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("La carpeta de sincronización no existe o no está disponible.");

        var own = OwnFile(folder);
        var remote = new SyncState();
        int remotes = 0, bad = 0;
        foreach (var f in Directory.EnumerateFiles(folder, "nova-*" + FileExtension))
        {
            if (string.Equals(f, own, StringComparison.OrdinalIgnoreCase)) continue;
            try { remote = Merge(remote, Unpack(SyncCrypto.Decrypt(File.ReadAllBytes(f), pass))); remotes++; }
            catch (Exception ex) when (ex is CryptographicException or JsonException or IOException) { bad++; }
        }
        if (bad > 0 && remotes == 0) throw new SyncPasswordException("No se pudo descifrar ningún archivo: la contraseña es distinta a la de los otros dispositivos (o los archivos están dañados).");

        // Lo local se lee después de descifrar (que es lento), para no pisar lo que el usuario cambie mientras tanto.
        var local = Stamp(LoadBase(), ReadLocal(), remote, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var cur = Merge(local, remote);
        RenumberApps(cur);
        // La carpeta de un marcador que ya no existe no se puede guardar: se quita para que no parezca un cambio en la próxima lectura.
        foreach (var url in cur.Folders.Keys.Where(u => !cur.Bookmarks.ContainsKey(u)).ToList()) cur.Folders.Remove(url);
        var (add, rem, chg) = ApplyLocal(cur, local);
        settings.Set("sync_base", Encoding.UTF8.GetString(Pack(cur)));

        // El archivo propio solo se reescribe si cambió, para no generar subidas inútiles a la nube.
        var packed = Pack(cur);
        var hash = Convert.ToHexString(SHA256.HashData(packed));
        var wrote = false;
        if (settings.Get("sync_hash") != hash || !File.Exists(own))
        {
            var tmp = own + ".tmp";
            File.WriteAllBytes(tmp, SyncCrypto.Encrypt(packed, pass));
            File.Move(tmp, own, overwrite: true);
            settings.Set("sync_hash", hash);
            wrote = true;
        }
        settings.Set("sync_last", DateTime.UtcNow.ToString("o"));
        return new SyncResult(remotes, bad, add, rem, chg, wrote);
    }
}
