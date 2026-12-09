using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using NovaExplorer.Core;

namespace NovaExplorer.App;

/// <summary>
/// Emojis en color. WPF solo dibuja los emojis en un color; aquí se pintan con el motor de WebView2 (lienzo),
/// que sí soporta fuentes de color, y se guardan como PNG en disco para no repetir el trabajo.
/// Estilos: "windows" (Segoe UI Emoji) y "noto" (Noto Color Emoji de Google, incluida en la app).
/// </summary>
public static class EmojiRenderer
{
    public const int Size = 64;
    private static readonly Dictionary<string, BitmapSource> Memory = new();
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static string CacheDir => Path.Combine(AppPaths.DataDir, "emoji-cache");

    /// <summary>¿Es un emoji (y no un glifo Fluent de la zona privada)?</summary>
    public static bool IsEmoji(string g) => g.Length > 0 && !(g[0] >= '' && g[0] <= '');

    /// <summary>Primer "carácter" visible de un texto (un emoji puede ser varios puntos de código), o "".</summary>
    public static string FirstElement(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return "";
        var e = StringInfo.GetTextElementEnumerator(text);
        return e.MoveNext() ? (string)e.Current : "";
    }

    private static string Key(string emoji, string style) =>
        style + "-" + string.Join("_", emoji.EnumerateRunes().Select(r => r.Value.ToString("x")));

    public static BitmapSource? TryGet(string emoji, string style)
    {
        var key = Key(emoji, style);
        if (Memory.TryGetValue(key, out var bmp)) return bmp;
        var file = Path.Combine(CacheDir, key + ".png");
        if (!File.Exists(file)) return null;
        try { return Memory[key] = Decode(File.ReadAllBytes(file)); } catch { return null; }
    }

    private static BitmapSource Decode(byte[] png)
    {
        var b = new BitmapImage();
        b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = new MemoryStream(png); b.EndInit(); b.Freeze();
        return b;
    }

    /// <summary>Devuelve la imagen de cada emoji (dibujando los que no estén en caché). Los que fallen se omiten.</summary>
    public static async Task<Dictionary<string, BitmapSource>> GetAsync(IEnumerable<string> emojis, string style)
    {
        var result = new Dictionary<string, BitmapSource>();
        var missing = new List<string>();
        foreach (var e in emojis.Distinct())
        {
            if (TryGet(e, style) is { } hit) result[e] = hit; else missing.Add(e);
        }
        if (missing.Count == 0) return result;

        await Gate.WaitAsync();
        try
        {
            // Otro llamante pudo haberlos generado mientras se esperaba.
            missing = missing.Where(e => { if (TryGet(e, style) is { } h) { result[e] = h; return false; } return true; }).ToList();
            if (missing.Count == 0) return result;
            var pngs = await RenderAsync(missing, style);
            if (pngs is null) return result;
            Directory.CreateDirectory(CacheDir);
            for (var i = 0; i < missing.Count && i < pngs.Length; i++)
            {
                try
                {
                    File.WriteAllBytes(Path.Combine(CacheDir, Key(missing[i], style) + ".png"), pngs[i]);
                    result[missing[i]] = Memory[Key(missing[i], style)] = Decode(pngs[i]);
                }
                catch { }
            }
        }
        finally { Gate.Release(); }
        return result;
    }

    private static async Task<byte[][]?> RenderAsync(List<string> emojis, string style)
    {
        Window? host = null;
        try
        {
            var fonts = Path.Combine(AppContext.BaseDirectory, "fonts");
            if (!File.Exists(Path.Combine(fonts, "render.html"))) return null;
            var wv = new WebView2();
            host = new Window
            {
                WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize,
                Width = 80, Height = 80, Left = -20000, Top = -20000, Content = wv,
            };
            host.Show();
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(AppPaths.DataDir, "emoji-wv"));
            await wv.EnsureCoreWebView2Async(env);
            var core = wv.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping("nova-emoji.local", fonts, CoreWebView2HostResourceAccessKind.Allow);

            var loaded = new TaskCompletionSource();
            core.NavigationCompleted += (_, _) => loaded.TrySetResult();
            core.Navigate("https://nova-emoji.local/render.html");
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(15));

            var id = Guid.NewGuid().ToString("N");
            var done = new TaskCompletionSource<string>();
            core.WebMessageReceived += (_, e) => done.TrySetResult(e.WebMessageAsJson);
            await core.ExecuteScriptAsync($"render('{id}',{JsonSerializer.Serialize(emojis)},'{style}',{Size})");
            var json = await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("out").EnumerateArray()
                .Select(x => Convert.FromBase64String(x.GetString()![(x.GetString()!.IndexOf(',') + 1)..])).ToArray();
        }
        catch { return null; }
        finally
        {
            // El motor se libera tras cada tanda: no queda ningún proceso extra en reposo.
            try { if (host is not null) { (host.Content as WebView2)?.Dispose(); host.Close(); } } catch { }
        }
    }
}
