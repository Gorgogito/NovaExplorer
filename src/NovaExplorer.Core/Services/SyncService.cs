using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NovaExplorer.Core.Data;

namespace NovaExplorer.Core.Services;

/// <summary>Estado sincronizable: por tipo, clave → valor (texto/JSON).</summary>
public sealed class SyncState
{
    public SortedDictionary<string, string> Bookmarks { get; set; } = [];
    public SortedDictionary<string, string> SpeedDial { get; set; } = [];
    public SortedDictionary<string, string> Allow { get; set; } = [];
    public SortedDictionary<string, string> Apps { get; set; } = [];
    public SortedDictionary<string, string> Settings { get; set; } = [];

    public IEnumerable<(string Kind, SortedDictionary<string, string> Map)> Kinds()
    {
        yield return ("bookmarks", Bookmarks); yield return ("speeddial", SpeedDial); yield return ("allow", Allow);
        yield return ("apps", Apps); yield return ("settings", Settings);
    }
}

public sealed record SyncResult(int Remotes, int Unreadable, int Added, int Removed, int Changed, bool Wrote);

public sealed class SyncPasswordException(string message) : Exception(message);

/// <summary>
/// Sincronización por carpeta compartida (OneDrive, Dropbox, Syncthing…) sin servidor. Cada dispositivo escribe SOLO su archivo
/// cifrado (<c>nova-&lt;id&gt;.nsync</c>) y lee los de los demás, de modo que nunca hay dos escritores sobre el mismo archivo.
/// La mezcla es de tres vías (base = resultado de la última sincronización), así que las eliminaciones se propagan sin lápidas.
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

    /// <summary>Mezcla de tres vías por clave. Eliminar vs. modificar: gana la modificación. Ambos cambian: gana el remoto.</summary>
    public static SortedDictionary<string, string> Merge(IReadOnlyDictionary<string, string> b, IReadOnlyDictionary<string, string> l, IReadOnlyDictionary<string, string> r)
    {
        var res = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var k in b.Keys.Concat(l.Keys).Concat(r.Keys).Distinct())
        {
            b.TryGetValue(k, out var bv); l.TryGetValue(k, out var lv); r.TryGetValue(k, out var rv);
            var chL = lv != bv; var chR = rv != bv;
            string? v = !chL && !chR ? bv : chL && !chR ? lv : !chL ? rv : lv == rv ? lv : lv is null ? rv : rv is null ? lv : rv;
            if (v is not null) res[k] = v;
        }
        return res;
    }

    public static SyncState Merge(SyncState b, SyncState l, SyncState r)
    {
        var o = new SyncState();
        o.Bookmarks = Merge(b.Bookmarks, l.Bookmarks, r.Bookmarks);
        o.SpeedDial = Merge(b.SpeedDial, l.SpeedDial, r.SpeedDial);
        o.Allow = Merge(b.Allow, l.Allow, r.Allow);
        o.Apps = Merge(b.Apps, l.Apps, r.Apps);
        o.Settings = Merge(b.Settings, l.Settings, r.Settings);
        return o;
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
            Exec("INSERT INTO bookmarks(title,url,created_utc) VALUES($t,$u,$c) ON CONFLICT(url) DO UPDATE SET title=$t",
                ("$t", d.RootElement.GetProperty("t").GetString()!), ("$u", url), ("$c", d.RootElement.GetProperty("c").GetString()!));
        }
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
            var list = new List<(int i, string Name, string Url, string Glyph)>();
            foreach (var (name, json) in m.Apps)
            {
                using var d = JsonDocument.Parse(json);
                list.Add((d.RootElement.GetProperty("i").GetInt32(), name, d.RootElement.GetProperty("u").GetString()!, d.RootElement.GetProperty("g").GetString()!));
            }
            var apps = list.OrderBy(a => a.i).Select(a => new { Name = a.Name, Url = a.Url, Glyph = a.Glyph });
            Exec("INSERT INTO settings(key,value) VALUES('sidebar_apps',$v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$v", JsonSerializer.Serialize(apps)));
        }
        tx.Commit();
        return (add, rem, chg);
    }

    // ───────────── Sincronización ─────────────

    private static readonly JsonSerializerOptions Opt = new() { WriteIndented = false };

    private static byte[] Pack(SyncState s) => JsonSerializer.SerializeToUtf8Bytes(s, Opt);
    private static SyncState Unpack(byte[] b) => JsonSerializer.Deserialize<SyncState>(b, Opt) ?? new();

    private SyncState LoadBase()
    {
        try { return settings.Get("sync_base") is { Length: > 0 } j ? Unpack(Encoding.UTF8.GetBytes(j)) : new(); }
        catch (JsonException) { return new(); }
    }

    public string OwnFile(string folder) => Path.Combine(folder, $"nova-{DeviceId}{FileExtension}");

    public SyncResult Run(string folder, string pass)
    {
        if (string.IsNullOrEmpty(pass)) throw new SyncPasswordException("Falta la contraseña de sincronización.");
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("La carpeta de sincronización no existe o no está disponible.");

        var own = OwnFile(folder);
        var local = ReadLocal();
        var baseState = LoadBase();
        SyncState cur = local;
        int remotes = 0, bad = 0;
        foreach (var f in Directory.EnumerateFiles(folder, "nova-*" + FileExtension))
        {
            if (string.Equals(f, own, StringComparison.OrdinalIgnoreCase)) continue;
            try { cur = Merge(baseState, cur, Unpack(SyncCrypto.Decrypt(File.ReadAllBytes(f), pass))); remotes++; }
            catch (Exception ex) when (ex is CryptographicException or JsonException or IOException) { bad++; }
        }
        if (bad > 0 && remotes == 0) throw new SyncPasswordException("No se pudo descifrar ningún archivo: la contraseña es distinta a la de los otros dispositivos (o los archivos están dañados).");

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
