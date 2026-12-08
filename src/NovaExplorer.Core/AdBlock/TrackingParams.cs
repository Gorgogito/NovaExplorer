using System.Text;

namespace NovaExplorer.Core.AdBlock;

/// <summary>Limpieza de parámetros de rastreo y mejora a HTTPS para navegaciones de nivel superior.</summary>
public static class UrlCleaner
{
    private static readonly HashSet<string> Exact = new(StringComparer.OrdinalIgnoreCase)
    {
        "fbclid", "gclid", "gclsrc", "dclid", "gbraid", "wbraid", "msclkid", "yclid", "twclid", "ttclid", "li_fat_id",
        "igshid", "mc_eid", "mc_cid", "_hsenc", "_hsmi", "__hssc", "__hstc", "mkt_tok", "oly_enc_id", "oly_anon_id",
        "vero_id", "_openstat", "wickedid", "rb_clickid", "s_cid", "ref_src", "ref_url",
    };

    /// <summary>Quita parámetros de rastreo conocidos. Devuelve la misma cadena si no cambia nada.</summary>
    public static string StripTracking(string url)
    {
        var q = url.IndexOf('?');
        if (q < 0 || !(url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
            return url;

        var hash = url.IndexOf('#', q);
        var query = hash < 0 ? url[(q + 1)..] : url[(q + 1)..hash];
        var tail = hash < 0 ? "" : url[hash..];

        var kept = new List<string>();
        var removed = false;
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var key = Uri.UnescapeDataString(eq < 0 ? pair : pair[..eq]);
            if (Exact.Contains(key) || key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase)) removed = true;
            else kept.Add(pair);
        }
        if (!removed) return url;

        var sb = new StringBuilder(url[..q]);
        if (kept.Count > 0) sb.Append('?').Append(string.Join('&', kept));
        return sb.Append(tail).ToString();
    }

    /// <summary>Si es http:// hacia un host público con puerto por defecto, devuelve la versión https.</summary>
    public static bool TryUpgradeToHttps(string url, out string https)
    {
        https = url;
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        if (!u.IsDefaultPort) return false;
        var host = u.Host;
        if (!host.Contains('.') || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase)
            || System.Net.IPAddress.TryParse(host.Trim('[', ']'), out _)) return false;
        https = "https://" + url["http://".Length..];
        return true;
    }
}
