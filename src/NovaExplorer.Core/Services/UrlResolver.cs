namespace NovaExplorer.Core.Services;

/// <summary>Convierte lo escrito en la barra de direcciones en una URL navegable o una búsqueda.</summary>
public static class UrlResolver
{
    private static readonly string[] AllowedSchemes = ["http", "https", "file", "about", "view-source"];

    public static string? Resolve(string? input, string searchTemplate)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        input = input.Trim();

        // Esquema explícito (http://, https://, file://, about:blank...)
        var colon = input.IndexOf(':');
        if (colon > 0 && !input.Contains(' '))
        {
            var scheme = input[..colon].ToLowerInvariant();
            if (AllowedSchemes.Contains(scheme)) return input;
        }

        if (!input.Contains(' ') && LooksLikeHost(input))
            return (IsLocalOrIp(input) ? "http://" : "https://") + input;

        return searchTemplate.Replace("{0}", Uri.EscapeDataString(input));
    }

    /// <summary>¿Lo escrito se buscaría, en vez de abrirse como dirección?</summary>
    public static bool IsSearch(string input) => Resolve(input, "{0}") == Uri.EscapeDataString(input.Trim());

    /// <summary>Argumento de línea de comandos: las rutas de archivos existentes pasan a file://; lo demás queda igual.</summary>
    public static string? FromCommandLine(string? arg) =>
        !string.IsNullOrWhiteSpace(arg) && File.Exists(arg) ? new Uri(Path.GetFullPath(arg)).AbsoluteUri : arg;

    /// <summary>Direcciones IP y nombres de la red local: no suelen tener certificado, así que sin esquema se abren por http.</summary>
    private static bool IsLocalOrIp(string s) =>
        Uri.TryCreate("http://" + s, UriKind.Absolute, out var u) &&
        (u.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6 || u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
         || new[] { ".localhost", ".local", ".lan", ".internal" }.Any(x => u.Host.EndsWith(x, StringComparison.OrdinalIgnoreCase)));

    private static bool LooksLikeHost(string s)
    {
        if (!Uri.TryCreate("https://" + s, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out _)) return true;
        return host.Contains('.') && !host.StartsWith('.') && !host.EndsWith('.');
    }
}
