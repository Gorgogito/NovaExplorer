namespace NovaExplorer.Core.Services;

/// <summary>Buscadores que se pueden elegir en Ajustes. <c>{0}</c> es el texto buscado.</summary>
public static class SearchEngines
{
    public static readonly (string Name, string Template)[] All =
    [
        ("DuckDuckGo", SettingsService.DefaultSearchTemplate),
        ("Google", "https://www.google.com/search?q={0}"),
        ("Bing", "https://www.bing.com/search?q={0}"),
        ("Brave Search", "https://search.brave.com/search?q={0}"),
        ("Startpage", "https://www.startpage.com/do/search?q={0}"),
        ("Ecosia", "https://www.ecosia.org/search?q={0}"),
    ];

    public static string NameOf(string template) => All.FirstOrDefault(e => e.Template == template).Name ?? "tu buscador";

    /// <summary>Valida una dirección de búsqueda propia (admite «%s», como otros navegadores). Null si no sirve.</summary>
    public static string? Normalize(string? template)
    {
        var t = (template ?? "").Trim().Replace("%s", "{0}");
        return t.Contains("{0}") && Uri.TryCreate(t.Replace("{0}", "x"), UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? t : null;
    }
}
