using System.Net;
using System.Net.Http.Headers;

namespace NovaExplorer.Core.AdBlock;

/// <param name="Note">Para qué sirve, en palabras del usuario.</param>
public sealed record FilterList(string Id, string Name, string Note, string Url, bool Enabled = true);

public static class FilterListCatalog
{
    private const string AdGuard = "https://filters.adtidy.org/extension/ublock/filters/";
    private const string UAssets = "https://ublockorigin.github.io/uAssets/filters/";

    public static readonly FilterList[] Defaults =
    [
        new("easylist", "EasyList", "Anuncios", "https://easylist.to/easylist/easylist.txt"),
        new("easyprivacy", "EasyPrivacy", "Rastreadores", "https://easylist.to/easylist/easyprivacy.txt"),
        new("ubo-filters", "uBlock filters", "Anuncios y avisos contra bloqueadores (incluye YouTube)", UAssets + "filters.min.txt"),
        new("ubo-badware", "uBlock – Badware", "Sitios peligrosos o engañosos", UAssets + "badware.min.txt"),
        new("ubo-privacy", "uBlock – Privacidad", "Rastreadores", UAssets + "privacy.min.txt"),
        new("ubo-unbreak", "uBlock – Unbreak", "Arregla sitios que otras listas estropean", UAssets + "unbreak.min.txt"),
        new("ubo-quick-fixes", "uBlock – Quick fixes", "Correcciones urgentes", UAssets + "quick-fixes.min.txt"),
        new("ubo-cookies", "uBlock – Avisos de cookies", "Oculta los avisos de cookies", UAssets + "annoyances-cookies.txt"),
        new("peter-lowe", "Peter Lowe's Ad servers", "Servidores de anuncios y rastreo", "https://pgl.yoyo.org/adservers/serverlist.php?hostformat=adblockplus&showintro=0&mimetype=plaintext"),
        new("adguard-es", "AdGuard – Español y portugués", "Anuncios de sitios en español y portugués", AdGuard + "9.txt", Enabled: false),
        new("adguard-social", "AdGuard – Redes sociales", "Botones de «Me gusta», compartir y similares", AdGuard + "4.txt", Enabled: false),
        new("ubo-annoyances", "uBlock – Otras molestias", "Ventanas de suscripción, avisos flotantes y similares", UAssets + "annoyances-others.txt", Enabled: false),
    ];

    public const string ResourcesUrl = "https://raw.githubusercontent.com/brave/adblock-resources/master/dist/resources.json";
}

/// <summary>Descarga, valida y cachea en disco las listas (con ETag) y los recursos de scriptlets.</summary>
public sealed class FilterListStore
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);
    private readonly HttpClient _http;
    public string Directory { get; }

    public FilterListStore(string directory, HttpClient? http = null)
    {
        Directory = directory;
        System.IO.Directory.CreateDirectory(directory);
        _http = http ?? CreateClient();
    }

    private static HttpClient CreateClient()
    {
        var c = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(90) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("NovaExplorer/0.2");
        return c;
    }

    public string PathFor(FilterList l) => Path.Combine(Directory, l.Id + ".txt");
    public string ResourcesPath => Path.Combine(Directory, "resources.json");

    /// <summary>Filtros propios del usuario (sintaxis ABP/uBO), se suman a las listas descargadas.</summary>
    public string CustomPath => Path.Combine(Directory, "custom.txt");

    public bool IsStale(string path) => !File.Exists(path) || DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > MaxAge;

    /// <summary>Descarga las listas desactualizadas. Devuelve true si algún archivo cambió.</summary>
    public async Task<bool> UpdateAsync(IEnumerable<FilterList> lists, bool force, CancellationToken ct = default)
    {
        var targets = lists.Where(l => l.Enabled).Select(l => (Url: l.Url, Path: PathFor(l), IsList: true))
            .Append((Url: FilterListCatalog.ResourcesUrl, Path: ResourcesPath, IsList: false)).ToList();

        var results = await Task.WhenAll(targets.Select(t => FetchAsync(t.Url, t.Path, t.IsList, force, ct)));
        return results.Any(r => r);
    }

    private async Task<bool> FetchAsync(string url, string path, bool isList, bool force, CancellationToken ct)
    {
        if (!force && !IsStale(path)) return false;
        var etagPath = path + ".etag";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (File.Exists(path) && File.Exists(etagPath) && EntityTagHeaderValue.TryParse(await File.ReadAllTextAsync(etagPath, ct), out var etag))
                req.Headers.IfNoneMatch.Add(etag);

            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (resp.StatusCode == HttpStatusCode.NotModified)
            {
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                return false;
            }
            if (!resp.IsSuccessStatusCode) return false;

            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!LooksValid(body, isList)) return false;

            var tmp = path + ".tmp";
            await File.WriteAllTextAsync(tmp, body, ct);
            File.Move(tmp, path, overwrite: true);
            if (resp.Headers.ETag is { } e) await File.WriteAllTextAsync(etagPath, e.ToString(), ct);
            else if (File.Exists(etagPath)) File.Delete(etagPath);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            if (ct.IsCancellationRequested) throw;
            return false; // se conserva la copia anterior
        }
    }

    /// <summary>Rechaza páginas de error HTML o respuestas truncadas antes de reemplazar una lista buena.</summary>
    public static bool LooksValid(string body, bool isList)
    {
        if (body.Length < 100) return false;
        var head = body.AsSpan(0, Math.Min(body.Length, 512)).TrimStart();
        if (head.StartsWith("<", StringComparison.Ordinal)) return false;
        return isList || head.StartsWith("[", StringComparison.Ordinal);
    }

    /// <summary>Huella del contenido actual en disco; si cambia, la caché binaria del motor deja de ser válida.</summary>
    public string Fingerprint(IEnumerable<FilterList> lists, string nativeVersion)
    {
        var parts = new List<string> { nativeVersion };
        foreach (var l in lists.Where(l => l.Enabled))
        {
            var fi = new FileInfo(PathFor(l));
            if (fi.Exists) parts.Add($"{l.Id}:{fi.Length}:{fi.LastWriteTimeUtc.Ticks}");
        }
        var cu = new FileInfo(CustomPath);
        if (cu.Exists) parts.Add($"custom:{cu.Length}:{cu.LastWriteTimeUtc.Ticks}");
        var r = new FileInfo(ResourcesPath);
        if (r.Exists) parts.Add($"res:{r.Length}:{r.LastWriteTimeUtc.Ticks}");
        return string.Join('|', parts);
    }
}
