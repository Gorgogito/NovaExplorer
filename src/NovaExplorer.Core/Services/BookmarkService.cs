using NovaExplorer.Core.Data;
using NovaExplorer.Core.Models;

namespace NovaExplorer.Core.Services;

/// <summary>Marcadores. La carpeta es una ruta («Trabajo/Proyectos»; vacía = sin carpeta) y existe mientras tenga algún marcador.</summary>
public sealed class BookmarkService(NovaDatabase db)
{
    // Un marcador está en la carpeta $f o en alguna de sus subcarpetas.
    private const string Inside = "(folder=$f OR substr(folder,1,length($f)+1)=$f||'/')";

    /// <summary>Añade un nivel a una ruta; una «/» dentro del nombre no crea otro.</summary>
    public static string Combine(string parent, string name)
    {
        name = name.Replace('/', '-').Trim();
        return name.Length == 0 ? parent : parent.Length == 0 ? name : parent + "/" + name;
    }

    /// <summary>Limpia una ruta escrita por el usuario: sin espacios sobrantes ni niveles vacíos.</summary>
    public static string NormalizeFolder(string? path) =>
        string.Join('/', (path ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private int Exec(string sql, params (string, object)[] ps)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in ps) cmd.Parameters.AddWithValue(k, v);
        return cmd.ExecuteNonQuery();
    }

    public bool Exists(string url) => Get(url) is not null;

    public Bookmark? Get(string url) => Query("WHERE url=$u", ("$u", url)).FirstOrDefault();

    public void Add(string title, string url, string folder = "") =>
        Exec("INSERT OR IGNORE INTO bookmarks(title,url,created_utc,folder) VALUES($t,$u,$d,$f)",
            ("$t", string.IsNullOrWhiteSpace(title) ? url : title), ("$u", url), ("$d", DateTime.UtcNow.ToString("o")), ("$f", NormalizeFolder(folder)));

    public void Remove(string url) => Exec("DELETE FROM bookmarks WHERE url=$u", ("$u", url));

    /// <summary>Devuelve true si tras la operación la URL queda marcada.</summary>
    public bool Toggle(string title, string url)
    {
        if (Exists(url)) { Remove(url); return false; }
        Add(title, url);
        return true;
    }

    /// <summary>Cambia un marcador. Devuelve false si la dirección nueva ya la usa otro.</summary>
    public bool Update(long id, string title, string url, string folder) =>
        Exec("UPDATE OR IGNORE bookmarks SET title=$t, url=$u, folder=$f WHERE id=$i",
            ("$t", string.IsNullOrWhiteSpace(title) ? url : title.Trim()), ("$u", url), ("$f", NormalizeFolder(folder)), ("$i", id)) == 1;

    public void Move(IEnumerable<long> ids, string folder)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        foreach (var id in ids)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE bookmarks SET folder=$f WHERE id=$i";
            cmd.Parameters.AddWithValue("$f", NormalizeFolder(folder));
            cmd.Parameters.AddWithValue("$i", id);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>Todas las rutas, con las intermedias («Trabajo» aunque solo haya marcadores en «Trabajo/Proyectos»), en orden alfabético.</summary>
    public List<string> Folders()
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT folder FROM bookmarks WHERE folder<>''";
        var set = new HashSet<string>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var parts = r.GetString(0).Split('/');
            for (var i = 1; i <= parts.Length; i++) set.Add(string.Join('/', parts.Take(i)));
        }
        // Se compara nivel a nivel para que cada carpeta quede seguida de las suyas.
        return [.. set.Order(Comparer<string>.Create((a, b) =>
        {
            string[] x = a.Split('/'), y = b.Split('/');
            for (var i = 0; i < Math.Min(x.Length, y.Length); i++)
                if (string.Compare(x[i], y[i], StringComparison.CurrentCultureIgnoreCase) is not 0 and var d) return d;
            return x.Length != y.Length ? x.Length - y.Length : string.CompareOrdinal(a, b);
        }))];
    }

    /// <summary>Cambia la ruta de una carpeta con todo lo que contiene. Si ya existe otra igual, se juntan.</summary>
    public void RenameFolder(string folder, string newPath)
    {
        newPath = NormalizeFolder(newPath);
        if (folder.Length == 0 || newPath.Length == 0) return;
        Exec($"UPDATE bookmarks SET folder=$n||substr(folder,length($f)+1) WHERE {Inside}", ("$f", folder), ("$n", newPath));
    }

    /// <summary>Elimina la carpeta y sus marcadores. Devuelve cuántos eran.</summary>
    public int DeleteFolder(string folder) => folder.Length == 0 ? 0 : Exec($"DELETE FROM bookmarks WHERE {Inside}", ("$f", folder));

    /// <summary>Guarda marcadores importados. Los que ya existían no se tocan y los que no son páginas web se omiten.</summary>
    public (int Added, int Existing, int Skipped) Import(IEnumerable<ImportedBookmark> items)
    {
        int added = 0, existing = 0, skipped = 0;
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        foreach (var b in items)
        {
            if (!Uri.TryCreate(b.Url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) { skipped++; continue; }
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR IGNORE INTO bookmarks(title,url,created_utc,folder) VALUES($t,$u,$d,$f)";
            cmd.Parameters.AddWithValue("$t", string.IsNullOrWhiteSpace(b.Title) ? b.Url : b.Title);
            cmd.Parameters.AddWithValue("$u", b.Url);
            cmd.Parameters.AddWithValue("$d", (b.CreatedUtc ?? DateTime.UtcNow).ToString("o"));
            cmd.Parameters.AddWithValue("$f", NormalizeFolder(b.Folder));
            if (cmd.ExecuteNonQuery() == 1) added++; else existing++;
        }
        tx.Commit();
        return (added, existing, skipped);
    }

    /// <param name="folder">Null: todas. Vacía: solo los que no tienen carpeta. Otra: esa y sus subcarpetas.</param>
    public List<Bookmark> Search(string? text = null, int limit = 500, string? folder = null)
    {
        var where = "WHERE ($q='' OR title LIKE $like OR url LIKE $like)" + (folder is null ? "" : folder.Length == 0 ? " AND folder=$f" : $" AND {Inside}");
        return Query(where + " ORDER BY created_utc DESC LIMIT $n", ("$q", (text ?? "").Trim()), ("$like", $"%{text?.Trim()}%"), ("$n", limit), ("$f", folder ?? ""));
    }

    private List<Bookmark> Query(string tail, params (string, object)[] ps)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id,title,url,created_utc,folder FROM bookmarks " + tail;
        foreach (var (k, v) in ps) cmd.Parameters.AddWithValue(k, v);
        var list = new List<Bookmark>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new Bookmark(r.GetInt64(0), r.GetString(1), r.GetString(2), DateTime.Parse(r.GetString(3)).ToUniversalTime(), r.GetString(4)));
        return list;
    }
}
