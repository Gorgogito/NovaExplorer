using NovaExplorer.Core.Data;
using NovaExplorer.Core.Models;

namespace NovaExplorer.Core.Services;

public sealed class BookmarkService(NovaDatabase db)
{
    public bool Exists(string url)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM bookmarks WHERE url=$u";
        cmd.Parameters.AddWithValue("$u", url);
        return cmd.ExecuteScalar() is not null;
    }

    public void Add(string title, string url)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO bookmarks(title,url,created_utc) VALUES($t,$u,$d)";
        cmd.Parameters.AddWithValue("$t", string.IsNullOrWhiteSpace(title) ? url : title);
        cmd.Parameters.AddWithValue("$u", url);
        cmd.Parameters.AddWithValue("$d", DateTime.UtcNow.ToString("o"));
        cmd.ExecuteNonQuery();
    }

    public void Remove(string url)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM bookmarks WHERE url=$u";
        cmd.Parameters.AddWithValue("$u", url);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Devuelve true si tras la operación la URL queda marcada.</summary>
    public bool Toggle(string title, string url)
    {
        if (Exists(url)) { Remove(url); return false; }
        Add(title, url);
        return true;
    }

    public List<Bookmark> Search(string? text = null, int limit = 500)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT id,title,url,created_utc FROM bookmarks
            WHERE $q IS NULL OR title LIKE $like OR url LIKE $like
            ORDER BY created_utc DESC LIMIT $n
            """;
        cmd.Parameters.AddWithValue("$q", string.IsNullOrWhiteSpace(text) ? DBNull.Value : text);
        cmd.Parameters.AddWithValue("$like", $"%{text}%");
        cmd.Parameters.AddWithValue("$n", limit);
        var list = new List<Bookmark>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new Bookmark(r.GetInt64(0), r.GetString(1), r.GetString(2), DateTime.Parse(r.GetString(3)).ToUniversalTime()));
        return list;
    }
}
