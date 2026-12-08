using System.Windows;
using System.Windows.Media;

namespace NovaExplorer.App;

public static class ThemeManager
{
    public static bool IsDark { get; private set; } = true;

    public static void Apply(bool dark, string? accent = null)
    {
        IsDark = dark;
        var dict = new ResourceDictionary { Source = new Uri($"Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative) };
        var res = Application.Current.Resources;
        res.MergedDictionaries.Clear();
        res.MergedDictionaries.Add(dict);
        // El color de acento personalizado se sobrepone al del tema.
        if (!string.IsNullOrEmpty(accent) && new BrushConverter().ConvertFromString(accent) is Brush b) res["AccentBrush"] = b;
        else res.Remove("AccentBrush");
    }
}
