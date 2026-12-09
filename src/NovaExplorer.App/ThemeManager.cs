using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using NovaExplorer.Core;

namespace NovaExplorer.App;

/// <summary>Un tema completo: colores de la interfaz y fondo de la página de nueva pestaña.</summary>
public sealed record Theme(string Id, string Name, bool Dark, string Bg, string Surface, string TabActive, string Hover,
    string Text, string SubText, string Accent, string Border, string PageBg);

public static class ThemeManager
{
    public const string SystemId = "system";

    public static readonly Theme[] All =
    [
        new("nova-dark", "Nova", true, "#1B1C20", "#26272D", "#33353D", "#3A3C45", "#ECECF1", "#9A9CA8", "#7C6CFF", "#3A3C45", "#1B1C20"),
        new("midnight", "Medianoche", true, "#0E1424", "#162036", "#1F2C48", "#26365A", "#E6ECFA", "#8D9BBD", "#5B8CFF", "#26365A", "linear-gradient(160deg,#0a0f1f,#16264a 60%,#1d3a6b)"),
        new("ocean", "Océano", true, "#0C1C22", "#12292F", "#1B3A42", "#224852", "#E4F4F6", "#8AB3BA", "#22C3C3", "#224852", "linear-gradient(160deg,#071418,#0f3a44 60%,#12606b)"),
        new("forest", "Bosque", true, "#121A14", "#1B261E", "#26362A", "#2F4234", "#E8F2EA", "#93AB98", "#4CC36B", "#2F4234", "linear-gradient(160deg,#0b120d,#173222 60%,#215237)"),
        new("sunset", "Atardecer", true, "#1E1418", "#2B1C22", "#3B2630", "#48303B", "#F8ECEE", "#B99AA3", "#FF7A59", "#48303B", "linear-gradient(160deg,#1a0f1f,#4a1f3d 55%,#a8432f)"),
        new("rose", "Rosa", true, "#1D1420", "#291B2D", "#392640", "#46304F", "#F7ECF8", "#B79BBE", "#E45CC3", "#46304F", "linear-gradient(160deg,#160c1c,#3d1b4a 60%,#7a2a72)"),
        new("graphite", "Grafito", true, "#161616", "#202020", "#2C2C2C", "#383838", "#EDEDED", "#9B9B9B", "#C8C8C8", "#383838", "#161616"),
        new("nova-light", "Nova claro", false, "#E9EAEE", "#F6F6F8", "#FFFFFF", "#DADBE1", "#1D1E23", "#6B6D78", "#5B49E8", "#CFD0D8", "#E9EAEE"),
        new("lavender", "Lavanda", false, "#ECE8F7", "#F6F3FC", "#FFFFFF", "#DDD6EF", "#25203A", "#716C8A", "#7A52E0", "#D3CCE8", "linear-gradient(160deg,#f1ecfb,#ddd2f6)"),
        new("mint", "Menta", false, "#E4F1EC", "#F1F8F5", "#FFFFFF", "#D0E4DC", "#16302A", "#5F7F76", "#169C7B", "#C3DBD1", "linear-gradient(160deg,#eaf6f1,#cfe9de)"),
        new("sand", "Arena", false, "#F1EBE0", "#F8F4EC", "#FFFFFF", "#E4DAC8", "#2E2619", "#80745E", "#D2761F", "#DDD1BB", "linear-gradient(160deg,#f6f0e4,#eadcc0)"),
        new("sky", "Cielo", false, "#E3EEF8", "#F0F6FC", "#FFFFFF", "#CFE0F0", "#14283D", "#5C7791", "#2B7BD6", "#BFD3E6", "linear-gradient(160deg,#e9f2fb,#c9def4)"),
    ];

    /// <summary>Tema efectivo en este momento (si se eligió "sistema", el de Windows).</summary>
    public static Theme Current { get; private set; } = All[0];
    public static bool IsDark => Current.Dark;

    /// <summary>Se dispara tras aplicar un tema (para repintar páginas de nueva pestaña, etc.).</summary>
    public static event Action? Changed;

    private static string _id = All[0].Id;
    private static string? _accent;
    public static string CurrentId => _id;
    public static string? CurrentAccent => string.IsNullOrEmpty(_accent) ? null : _accent;
    private static bool _hooked;

    public static Theme Find(string id) => All.FirstOrDefault(t => t.Id == id) ?? All[0];

    public static bool SystemPrefersDark()
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int v && v == 0; }
        catch { return true; }
    }

    /// <summary>Aplica un tema por id ("system" sigue al de Windows) con un acento opcional que sustituye al del tema.</summary>
    public static void Apply(string id, string? accent = null)
    {
        _id = id; _accent = accent;
        if (!_hooked)
        {
            _hooked = true;
            // Si el tema es "sistema", se reaplica cuando Windows cambia entre claro y oscuro.
            SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (_id == SystemId && e.Category == UserPreferenceCategory.General)
                    Application.Current?.Dispatcher.BeginInvoke(() => Apply(_id, _accent));
            };
        }
        Current = id == SystemId ? Find(SystemPrefersDark() ? "nova-dark" : "nova-light") : Find(id);
        var t = Current;
        Brush B(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }
        var dict = new ResourceDictionary
        {
            ["BgBrush"] = B(t.Bg), ["SurfaceBrush"] = B(t.Surface), ["TabActiveBrush"] = B(t.TabActive), ["HoverBrush"] = B(t.Hover),
            ["TextBrush"] = B(t.Text), ["SubTextBrush"] = B(t.SubText), ["BorderBrushNova"] = B(t.Border),
            ["AccentBrush"] = B(!string.IsNullOrEmpty(accent) && IsColor(accent) ? accent : t.Accent),
        };
        var res = Application.Current.Resources;
        res.MergedDictionaries.Clear();
        res.MergedDictionaries.Add(dict);
        Changed?.Invoke();
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Pinta la barra de título de Windows con el tema (oscura/clara y del color de fondo) y la mantiene al día.</summary>
    public static void StyleTitleBar(Window w)
    {
        void Do()
        {
            try
            {
                var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                if (h == IntPtr.Zero) return;
                var dark = Current.Dark ? 1 : 0;
                DwmSetWindowAttribute(h, 20, ref dark, 4);
                var c = (Color)ColorConverter.ConvertFromString(Current.Surface);
                var bgr = c.R | (c.G << 8) | (c.B << 16);
                DwmSetWindowAttribute(h, 35, ref bgr, 4);
                var t = (Color)ColorConverter.ConvertFromString(Current.Text);
                var txt = t.R | (t.G << 8) | (t.B << 16);
                DwmSetWindowAttribute(h, 36, ref txt, 4);
            }
            catch { }
        }
        Action onChanged = () => w.Dispatcher.BeginInvoke(Do);
        w.SourceInitialized += (_, _) => { Do(); Changed += onChanged; };
        w.Closed += (_, _) => Changed -= onChanged;
    }

    private static bool IsColor(string s) { try { _ = ColorConverter.ConvertFromString(s); return true; } catch { return false; } }

    // ───────────── Imagen de fondo de la nueva pestaña ─────────────

    private static string WallpaperFile => Path.Combine(AppPaths.DataDir, "wallpaper.jpg");

    /// <summary>Copia la imagen reducida (JPEG ≤ ~1,4 MB, para poder incrustarla en la página) y la guarda como fondo.</summary>
    public static string ImportWallpaper(string source)
    {
        var dec = BitmapDecoder.Create(new Uri(source), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        BitmapSource frame = dec.Frames[0];
        byte[]? data = null;
        foreach (var maxW in new[] { 1920, 1600, 1280, 960 })
        {
            var scale = Math.Min(1.0, maxW / (double)frame.PixelWidth);
            BitmapSource img = scale < 1 ? new TransformedBitmap(frame, new ScaleTransform(scale, scale)) : frame;
            if (img.Format != PixelFormats.Bgr32 && img.Format != PixelFormats.Bgr24) img = new FormatConvertedBitmap(img, PixelFormats.Bgr32, null, 0);
            var enc = new JpegBitmapEncoder { QualityLevel = 80 };
            enc.Frames.Add(BitmapFrame.Create(img));
            using var ms = new MemoryStream();
            enc.Save(ms);
            data = ms.ToArray();
            if (data.Length <= 1_400_000) break;
        }
        Directory.CreateDirectory(AppPaths.DataDir);
        File.WriteAllBytes(WallpaperFile, data!);
        return WallpaperFile;
    }

    /// <summary>La imagen de fondo como URI de datos, o null si no hay o no se puede leer.</summary>
    public static string? WallpaperDataUri(string path)
    {
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            var bytes = File.ReadAllBytes(path);
            return bytes.Length > 1_900_000 ? null : "data:image/jpeg;base64," + Convert.ToBase64String(bytes);
        }
        catch { return null; }
    }
}
