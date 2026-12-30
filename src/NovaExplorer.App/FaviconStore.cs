using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;
using NovaExplorer.Core;

namespace NovaExplorer.App;

/// <summary>
/// Iconos de los sitios guardados en disco por host: sirven para los accesos directos de la nueva pestaña y para las
/// pestañas restauradas que aún no se han cargado. Se llenan al visitar un sitio; para un acceso directo nunca visitado
/// se pide <c>/favicon.ico</c> al propio sitio (nunca a un servicio de terceros).
/// </summary>
public static class FaviconStore
{
    private const int MaxBytes = 60_000;      // la página de nueva pestaña se carga como texto: los iconos deben ser pequeños
    private static readonly Dictionary<string, BitmapSource> Memory = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Tried = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 1_000_000 };
    private static string Dir => Path.Combine(AppPaths.DataDir, "favicons");

    private static string? HostOf(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) && u.Host.Length is > 0 and < 150
            ? u.Host.ToLowerInvariant() : null;

    private static string FileFor(string host) => Path.Combine(Dir, host.Replace(':', '_') + ".png");

    /// <summary>Decodifica a un mapa de bits ya inmovilizado (a partir de bytes en memoria, no del flujo original).</summary>
    public static BitmapSource? Decode(byte[] data)
    {
        try
        {
            var dec = BitmapDecoder.Create(new MemoryStream(data), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            // Un .ico trae varios tamaños: el más pequeño que llegue a 32 px (o el mayor que haya).
            var frame = dec.Frames.Where(f => f.PixelWidth >= 32).OrderBy(f => f.PixelWidth).FirstOrDefault()
                        ?? dec.Frames.OrderByDescending(f => f.PixelWidth).First();
            if (frame.CanFreeze) frame.Freeze();
            return frame;
        }
        catch { return null; }
    }

    public static BitmapSource? TryGet(string? url)
    {
        if (HostOf(url) is not { } host) return null;
        if (Memory.TryGetValue(host, out var hit)) return hit;
        try
        {
            var file = FileFor(host);
            if (!File.Exists(file) || Decode(File.ReadAllBytes(file)) is not { } bmp) return null;
            return Memory[host] = bmp;
        }
        catch { return null; }
    }

    /// <summary>Olvida todos los iconos: su lista revela los sitios visitados.</summary>
    public static void Clear()
    {
        Memory.Clear();
        Tried.Clear();
        if (Directory.Exists(Dir)) foreach (var f in Directory.EnumerateFiles(Dir, "*.png")) File.Delete(f);
    }

    public static void Save(string? url, BitmapSource icon)
    {
        if (HostOf(url) is not { } host) return;
        Memory[host] = icon;
        try
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(icon));
            using var ms = new MemoryStream();
            enc.Save(ms);
            if (ms.Length > MaxBytes) return;
            Directory.CreateDirectory(Dir);
            File.WriteAllBytes(FileFor(host), ms.ToArray());
        }
        catch { }
    }

    /// <summary>El icono guardado como URI de datos, o null.</summary>
    public static string? DataUri(string url)
    {
        if (HostOf(url) is not { } host) return null;
        try
        {
            var file = FileFor(host);
            return File.Exists(file) ? "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(file)) : null;
        }
        catch { return null; }
    }

    /// <summary>Pide al propio sitio los iconos que falten (una vez por ejecución). Devuelve true si consiguió alguno.</summary>
    public static async Task<bool> FetchMissingAsync(IEnumerable<string> urls)
    {
        var hosts = urls.Where(u => TryGet(u) is null).Select(u => (Url: u, Host: HostOf(u)))
            .Where(x => x.Host is not null && Tried.Add(x.Host)).ToList();
        var results = await Task.WhenAll(hosts.Select(async x =>
        {
            try
            {
                var data = await Http.GetByteArrayAsync($"https://{x.Host}/favicon.ico");
                if (Decode(data) is not { } bmp) return false;
                Save(x.Url, bmp);
                return TryGet(x.Url) is not null;
            }
            catch { return false; }
        }));
        return results.Any(r => r);
    }
}
