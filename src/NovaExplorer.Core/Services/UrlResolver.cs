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
            return "https://" + input;

        return string.Format(searchTemplate, Uri.EscapeDataString(input));
    }

    /// <summary>Argumento de línea de comandos: las rutas de archivos existentes pasan a file://; lo demás queda igual.</summary>
    public static string? FromCommandLine(string? arg) =>
        !string.IsNullOrWhiteSpace(arg) && File.Exists(arg) ? new Uri(Path.GetFullPath(arg)).AbsoluteUri : arg;

    private static bool LooksLikeHost(string s)
    {
        if (!Uri.TryCreate("https://" + s, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out _)) return true;
        return host.Contains('.') && !host.StartsWith('.') && !host.EndsWith('.');
    }
}
