using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

namespace NovaExplorer.App;

/// <summary>Borrar historial, cookies y caché de un periodo. No toca marcadores, ajustes ni las apps de la barra lateral.</summary>
public sealed class ClearDataWindow : Window
{
    private static readonly (string Name, TimeSpan? Span)[] Ranges =
        [("Última hora", TimeSpan.FromHours(1)), ("Últimas 24 horas", TimeSpan.FromDays(1)), ("Últimos 7 días", TimeSpan.FromDays(7)), ("Últimas 4 semanas", TimeSpan.FromDays(28)), ("Desde siempre", null)];

    private readonly MainWindow _main;
    private readonly TextBlock _status;

    public static void Open(MainWindow owner)
    {
        if (!owner.IsPrivate) new ClearDataWindow(owner).ShowDialog();
    }

    private ClearDataWindow(MainWindow owner)
    {
        _main = owner;
        Owner = owner;
        Title = "Borrar datos de navegación";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "BgBrush");
        ThemeManager.StyleTitleBar(this);

        var panel = new StackPanel { Margin = new Thickness(18) };
        var range = new ComboBox { ItemsSource = Ranges.Select(r => r.Name), SelectedIndex = 0, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 12) };
        AutomationProperties.SetName(range, "Periodo");
        panel.Children.Add(range);
        CheckBox Check(string name, string detail, bool on)
        {
            var c = new CheckBox { IsChecked = on, Margin = new Thickness(0, 5, 0, 5), Content = new StackPanel { Children = { Text(name, 13, "TextBrush"), Text(detail, 12, "SubTextBrush") } } };
            AutomationProperties.SetName(c, name);
            panel.Children.Add(c);
            return c;
        }
        var history = Check("Historial", "Páginas visitadas y pestañas cerradas que se pueden reabrir.", true);
        var cache = Check("Imágenes y archivos en caché", "Los sitios pueden tardar más en cargar la próxima vez.", true);
        var cookies = Check("Cookies y datos de los sitios", "Cerrará tu sesión en la mayoría de los sitios.", false);
        panel.Children.Add(Text("No afecta a tus marcadores ni a las apps de la barra lateral.", 12, "SubTextBrush"));
        _status = Text("", 12, "TextBrush");
        _status.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(_status);

        var style = (Style)FindResource("PillButton");
        var ok = new Button { Content = "Borrar", Style = style, Padding = new Thickness(18, 6, 18, 6) };
        var close = new Button { Content = "Cerrar", IsCancel = true, IsDefault = true, Style = style, Padding = new Thickness(18, 6, 18, 6), Margin = new Thickness(8, 0, 0, 0) };
        ok.Click += async (_, _) =>
        {
            if (history.IsChecked != true && cache.IsChecked != true && cookies.IsChecked != true) { _status.Text = "Elige qué quieres borrar."; return; }
            ok.IsEnabled = false;
            _status.Text = "Borrando…";
            _status.Text = await _main.ClearDataAsync(Ranges[range.SelectedIndex].Span, history.IsChecked == true, cache.IsChecked == true, cookies.IsChecked == true) ?? "Listo.";
            ok.IsEnabled = true;
        };
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), Children = { ok, close } });
        Content = panel;
    }

    private static TextBlock Text(string text, double size, string brush)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }
}

public partial class MainWindow
{
    /// <summary>Borra los datos elegidos (<paramref name="span"/> null = desde siempre). Devuelve un mensaje si algo no se pudo borrar.</summary>
    internal async Task<string?> ClearDataAsync(TimeSpan? span, bool history, bool cache, bool cookies)
    {
        try
        {
            var since = DateTime.UtcNow - span;
            if (history)
            {
                App.History.ClearSince(since);
                _closedTabs.Clear();
                if (span is null) { FaviconStore.Clear(); RefreshNewTabPages(); }
            }
            CoreWebView2BrowsingDataKinds kinds = 0;
            if (history) kinds |= CoreWebView2BrowsingDataKinds.BrowsingHistory | CoreWebView2BrowsingDataKinds.DownloadHistory;   // enlaces visitados y lista interna de descargas
            if (cache) kinds |= CoreWebView2BrowsingDataKinds.DiskCache;
            if (cookies) kinds |= CoreWebView2BrowsingDataKinds.AllSite;
            if (kinds == 0) return null;
            // El perfil solo es accesible desde una vista viva; todas las pestañas normales comparten el mismo.
            if ((_current?.Core ?? _tabs.Select(t => t.Core).FirstOrDefault(c => c is not null)) is not { } core)
                return "Abre una pestaña y vuelve a intentarlo: no se pudo acceder a los datos de los sitios.";
            if (since is { } from) await core.Profile.ClearBrowsingDataAsync(kinds, from.ToLocalTime(), DateTime.Now);
            else await core.Profile.ClearBrowsingDataAsync(kinds);
            return null;
        }
        catch (Exception ex)
        {
            Diag.Error("borrar datos", ex);
            return "No se pudo borrar todo. Detalles: menú ⋯ → «Abrir registro de errores».";
        }
    }
}
