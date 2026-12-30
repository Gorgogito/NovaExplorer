using NovaExplorer.Core.Data;
using NovaExplorer.Core.Models;

namespace NovaExplorer.Core.Services;

public sealed class HistoryService(NovaDatabase db)
{
    public void Add(string title, string url)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO history(title,url,visited_utc) VALUES($t,$u,$d)";
        cmd.Parameters.AddWithValue("$t", string.IsNullOrWhiteSpace(title) ? url : title);
        cmd.Parameters.AddWithValue("$u", url);
        cmd.Parameters.AddWithValue("$d", DateTime.UtcNow.ToString("o"));
        cmd.ExecuteNonQuery();
    }

    public List<HistoryEntry> Search(string? text = null, int limit = 500)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT id,title,url,visited_utc FROM history
            WHERE $q IS NULL OR title LIKE $like OR url LIKE $like
            ORDER BY visited_utc DESC LIMIT $n
            """;
        cmd.Parameters.AddWithValue("$q", string.IsNullOrWhiteSpace(text) ? DBNull.Value : text);
        cmd.Parameters.AddWithValue("$like", $"%{text}%");
        cmd.Parameters.AddWithValue("$n", limit);
        var list = new List<HistoryEntry>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new HistoryEntry(r.GetInt64(0), r.GetString(1), r.GetString(2), DateTime.Parse(r.GetString(3)).ToUniversalTime()));
        return list;
    }

    public void Remove(long id)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM history WHERE id=$i";
        cmd.Parameters.AddWithValue("$i", id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Borra las visitas desde un momento dado (null: todas). Devuelve cuántas.</summary>
    public int ClearSince(DateTime? utc) => Delete("visited_utc >= $d", utc ?? DateTime.MinValue);

    /// <summary>Borra las visitas anteriores a un momento dado. Devuelve cuántas.</summary>
    public int Purge(DateTime olderThanUtc) => Delete("visited_utc < $d", olderThanUtc);

    public int CountBefore(DateTime utc)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM history WHERE visited_utc < $d";
        cmd.Parameters.AddWithValue("$d", utc.ToString("o"));
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    // Las fechas se guardan siempre en UTC con formato «o»: el orden del texto es el del tiempo.
    private int Delete(string where, DateTime utc)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA secure_delete=ON; DELETE FROM history WHERE " + where;   // sobrescribe lo borrado en el archivo
        cmd.Parameters.AddWithValue("$d", utc.ToString("o"));
        return cmd.ExecuteNonQuery();
    }
}
