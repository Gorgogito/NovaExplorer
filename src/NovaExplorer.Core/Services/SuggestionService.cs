using NovaExplorer.Core.Data;

namespace NovaExplorer.Core.Services;

public enum SuggestionKind { Tab, Bookmark, History }

public sealed record Suggestion(SuggestionKind Kind, string Title, string Url, object? Tab = null);

/// <summary>Sugerencias de la barra de direcciones: pestañas abiertas, marcadores e historial, sin salir del equipo.</summary>
public sealed class SuggestionService(NovaDatabase db)
{
    /// <summary>Páginas que contienen todas las palabras, de más a menos útiles y sin repetir dirección (puede llamarse fuera del hilo de UI).</summary>
    public List<Suggestion> Find(string query, IReadOnlyList<Suggestion> openTabs, int limit = 7)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return [];
        var best = new Dictionary<string, (Suggestion Item, int Score)>(StringComparer.OrdinalIgnoreCase);
        void Consider(Suggestion s, int bonus)
        {
            var match = TabSearch.Score(query, s.Title, s.Url);
            if (match == 0) return;
            // Lo que se escribe suele ser el comienzo del sitio: «git» → github.com.
            if (words.Length == 1 && Short(s.Url).StartsWith(words[0], StringComparison.OrdinalIgnoreCase)) match += 60;
            var key = Short(s.Url);
            var score = match + bonus;
            // La misma página en varios sitios: se queda la primera clase (pestaña, marcador, historial) con la mejor puntuación.
            best[key] = best.TryGetValue(key, out var old) ? (old.Item, Math.Max(old.Score, score)) : (s, score);
        }

        foreach (var t in openTabs) Consider(t, 25);
        using var c = db.Open();
        void Each(string select, string tail, Action<System.Data.Common.DbDataReader> row)
        {
            using var cmd = c.CreateCommand();
            var where = string.Join(" AND ", words.Select((_, i) => $"(title LIKE $w{i} ESCAPE '\\' OR url LIKE $w{i} ESCAPE '\\')"));
            for (var i = 0; i < words.Length; i++)
                cmd.Parameters.AddWithValue("$w" + i, "%" + words[i].Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%");
            cmd.CommandText = $"{select} WHERE {where} {tail}";
            using var r = cmd.ExecuteReader();
            while (r.Read()) row(r);
        }
        Each("SELECT title,url FROM bookmarks", "LIMIT 200", r => Consider(new(SuggestionKind.Bookmark, r.GetString(0), r.GetString(1)), 20));
        // Con MAX(), SQLite toma el título de la visita más reciente.
        Each("SELECT title,url,COUNT(*),MAX(visited_utc) FROM history", "GROUP BY url ORDER BY COUNT(*) DESC, MAX(visited_utc) DESC LIMIT 200", r =>
        {
            var days = (DateTime.UtcNow - DateTime.Parse(r.GetString(3)).ToUniversalTime()).TotalDays;
            Consider(new(SuggestionKind.History, r.GetString(0), r.GetString(1)), Math.Min(r.GetInt32(2), 20) + (days < 1 ? 10 : days < 7 ? 6 : days < 30 ? 3 : 0));
        });
        return [.. best.Values.OrderByDescending(x => x.Score).ThenBy(x => x.Item.Url.Length).Take(limit).Select(x => x.Item)];
    }

    /// <summary>Dirección sin esquema, «www.» ni barra final: para mostrarla y para reconocer la misma página.</summary>
    public static string Short(string url)
    {
        var i = url.IndexOf("://", StringComparison.Ordinal);
        var s = i < 0 ? url : url[(i + 3)..];
        if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) s = s[4..];
        return s.TrimEnd('/');
    }
}
