namespace NovaExplorer.Core.AdBlock;

/// <summary>Reglas propias del usuario (custom.txt, sintaxis ABP/uBO) creadas desde la interfaz.</summary>
public static class CustomRules
{
    /// <summary>El sitio sin «www.»: la regla vale también para sus subdominios.</summary>
    public static string Site(string host) => (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host).ToLowerInvariant();

    private static bool IsHost(string h) => h.Length > 0 && Uri.CheckHostName(h) is UriHostNameType.Dns or UriHostNameType.IPv4;

    /// <summary>Regla que oculta un elemento en un sitio, o null si el selector no es un selector CSS corriente.</summary>
    public static string? Hide(string host, string? selector)
    {
        var s = selector?.Trim() ?? "";
        // «+js(…)» y «^…» no serían un selector, sino otra clase de regla.
        if (!IsHost(Site(host)) || s.Length is 0 or > 1000 || s[0] is '+' or '^' || s.Any(char.IsControl)) return null;
        return $"{Site(host)}##{s}";
    }

    /// <summary>Regla que deja pasar las peticiones a un dominio solo cuando las hace el sitio indicado.</summary>
    public static string? Allow(string blockedHost, string siteHost) =>
        IsHost(blockedHost) && IsHost(Site(siteHost)) ? $"@@||{blockedHost.ToLowerInvariant()}^$domain={Site(siteHost)}" : null;

    public static IEnumerable<string> Lines(string text) => text.Split('\n').Select(l => l.Trim());

    /// <summary>Reglas creadas desde la interfaz para ese sitio.</summary>
    public static List<string> ForSite(string text, string host)
    {
        var site = Site(host);
        return [.. Lines(text).Where(l => l.StartsWith(site + "##", StringComparison.OrdinalIgnoreCase)
            || (l.StartsWith("@@||", StringComparison.Ordinal) && l.EndsWith("^$domain=" + site, StringComparison.OrdinalIgnoreCase)))];
    }
}
