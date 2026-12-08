namespace NovaExplorer.Core.Services;

/// <summary>Búsqueda difusa de pestañas: todas las palabras deben aparecer en título o URL; el título pesa más.</summary>
public static class TabSearch
{
    public static int Score(string query, string title, string url)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return 1;
        var score = 0;
        foreach (var w in words)
        {
            var ti = title.IndexOf(w, StringComparison.CurrentCultureIgnoreCase);
            var ui = url.IndexOf(w, StringComparison.OrdinalIgnoreCase);
            if (ti < 0 && ui < 0) return 0;
            if (ti >= 0) score += ti == 0 ? 30 : IsWordStart(title, ti) ? 20 : 10;
            if (ui >= 0) score += 5;
        }
        return score;
    }

    private static bool IsWordStart(string s, int i) => i == 0 || !char.IsLetterOrDigit(s[i - 1]);

    public static IEnumerable<T> Filter<T>(IEnumerable<T> items, string query, Func<T, string> title, Func<T, string> url) =>
        items.Select(i => (item: i, s: Score(query, title(i), url(i))))
             .Where(x => x.s > 0)
             .OrderByDescending(x => x.s)
             .Select(x => x.item);
}
