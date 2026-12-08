using NovaExplorer.Core.Data;
using NovaExplorer.Core.Models;

namespace NovaExplorer.Core.Services;

public sealed class SpeedDialService
{
    private readonly NovaDatabase _db;

    public SpeedDialService(NovaDatabase db, SettingsService settings)
    {
        _db = db;
        if (settings.Get("speeddial_seeded") == "1") return;
        (string, string)[] defaults =
        [
            ("YouTube", "https://www.youtube.com/"),
            ("Wikipedia", "https://www.wikipedia.org/"),
            ("GitHub", "https://github.com/"),
            ("Reddit", "https://www.reddit.com/"),
            ("Claude", "https://claude.ai/"),
        ];
        foreach (var (t, u) in defaults) Add(t, u);
        settings.Set("speeddial_seeded", "1");
    }

    public List<SpeedDialItem> GetAll()
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id,title,url,position FROM speed_dial ORDER BY position, id";
        var list = new List<SpeedDialItem>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new SpeedDialItem(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt32(3)));
        return list;
    }

    public void Add(string title, string url)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO speed_dial(title,url,position)
            VALUES($t,$u,(SELECT COALESCE(MAX(position),0)+1 FROM speed_dial))
            """;
        cmd.Parameters.AddWithValue("$t", string.IsNullOrWhiteSpace(title) ? url : title);
        cmd.Parameters.AddWithValue("$u", url);
        cmd.ExecuteNonQuery();
    }

    public void Remove(string url)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM speed_dial WHERE url=$u";
        cmd.Parameters.AddWithValue("$u", url);
        cmd.ExecuteNonQuery();
    }
}
