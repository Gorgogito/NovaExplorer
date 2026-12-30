using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using NovaExplorer.Core.Services;

namespace NovaExplorer.App;

/// <summary>Pantalla de Ajustes: reúne las opciones generales y da acceso a los diálogos específicos. Los cambios se guardan al momento.</summary>
public sealed class SettingsWindow : Window
{
    private static SettingsWindow? _open;
    private readonly StackPanel _panel = new() { Margin = new Thickness(20, 8, 20, 20) };

    public static void Open(MainWindow owner)
    {
        if (_open is not null) { _open.Activate(); return; }
        _open = new SettingsWindow(owner);
        _open.Closed += (_, _) => _open = null;
        _open.Show();
    }

    private SettingsWindow(MainWindow owner)
    {
        Owner = owner;
        Title = "Ajustes";
        Width = 560; Height = 640; MinWidth = 420; MinHeight = 320;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "BgBrush");
        ThemeManager.StyleTitleBar(this);

        Head("Búsqueda");
        AddSearch();

        Head("Privacidad y bloqueador");
        Toggle("Bloquear anuncios y rastreadores", null, App.AdBlock.Enabled, on => App.AdBlock.Enabled = on, "Set_AdBlock");
        Toggle("Mejorar conexiones a HTTPS", "Si el sitio no lo admite, vuelve a http.", App.Settings.HttpsUpgrade, on => App.Settings.HttpsUpgrade = on, "Set_Https");
        Toggle("Quitar rastreadores de las direcciones", "Elimina parámetros como utm_source o fbclid.", App.Settings.StripTracking, on => App.Settings.StripTracking = on, "Set_Strip");

        Links(("Listas y filtros propios…", () => FiltersWindow.Open(owner)));

        if (!owner.IsPrivate)
        {
            Head("Historial y datos");
            AddHistory();
            Links(("Borrar datos de navegación…", () => ClearDataWindow.Open(owner)));
        }

        Head("Rendimiento");
        Toggle("Suspender pestañas inactivas", "Libera memoria a los 5 y 30 minutos sin usarlas; antes si el equipo va con batería.", App.Settings.ResourceSaver, on => App.Settings.ResourceSaver = on, "Set_Saver");

        Head("Apariencia y teclado");
        Links(("Temas y fondos…", () => Dialogs.Themes(owner)), ("Atajos de teclado…", () => Dialogs.Shortcuts(owner)));

        if (!owner.IsPrivate)
        {
            Head("Entre dispositivos e IA");
            Links(("Sincronización…", () => Dialogs.Sync(owner)), ("Aria…", owner.OpenAriaSettings));
        }

        Head("Navegador predeterminado");
        Note("Windows solo permite que lo elijas tú: busca NovaExplorer en la lista y pulsa «Establecer como predeterminado».");
        Links(("Abrir la configuración de Windows", () => Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true })));

        Note($"NovaExplorer {typeof(App).Assembly.GetName().Version?.ToString(3)}", 24);
        Content = new ScrollViewer { Content = _panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private void AddSearch()
    {
        var current = App.Settings.SearchTemplate;
        var combo = new ComboBox { Padding = new Thickness(8, 5, 8, 5) };
        AutomationProperties.SetName(combo, "Buscador");
        AutomationProperties.SetAutomationId(combo, "Set_Engine");
        foreach (var e in SearchEngines.All) combo.Items.Add(e.Name);
        combo.Items.Add("Otro…");
        var index = Array.FindIndex(SearchEngines.All, e => e.Template == current);
        combo.SelectedIndex = index >= 0 ? index : SearchEngines.All.Length;

        var own = new StackPanel { Margin = new Thickness(0, 8, 0, 0), Visibility = index >= 0 ? Visibility.Collapsed : Visibility.Visible };
        var box = new TextBox { Text = index >= 0 ? "" : current.Replace("{0}", "%s"), Padding = new Thickness(6, 4, 6, 4) };
        AutomationProperties.SetName(box, "Dirección del buscador");
        AutomationProperties.SetAutomationId(box, "Set_EngineUrl");
        const string help = "Escribe la dirección de búsqueda con %s donde va el texto, por ejemplo https://ejemplo.com/buscar?q=%s";
        var status = Text(help, 12, "SubTextBrush", 4);
        own.Children.Add(box);
        own.Children.Add(status);
        box.TextChanged += (_, _) =>
        {
            var ok = SearchEngines.Normalize(box.Text);
            if (ok is not null) App.Settings.SearchTemplate = ok;
            status.Text = ok is not null ? "Guardado." : help;
        };
        combo.SelectionChanged += (_, _) =>
        {
            var i = combo.SelectedIndex;
            own.Visibility = i < SearchEngines.All.Length ? Visibility.Collapsed : Visibility.Visible;
            if (i < SearchEngines.All.Length) App.Settings.SearchTemplate = SearchEngines.All[i].Template;
            else box.Focus();
        };
        _panel.Children.Add(combo);
        _panel.Children.Add(own);
    }

    private void AddHistory()
    {
        (string Name, int Days)[] options = [("Siempre", 0), ("Un año", 365), ("6 meses", 180), ("90 días", 90), ("30 días", 30)];
        var combo = new ComboBox { Padding = new Thickness(8, 5, 8, 5), ItemsSource = options.Select(o => o.Name), Margin = new Thickness(0, 4, 0, 4) };
        AutomationProperties.SetName(combo, "Conservar el historial");
        AutomationProperties.SetAutomationId(combo, "Set_History");
        int Current() => Math.Max(0, Array.FindIndex(options, o => o.Days == App.Settings.HistoryDays));
        combo.SelectedIndex = Current();
        combo.SelectionChanged += (_, _) =>
        {
            var days = options[combo.SelectedIndex].Days;
            if (days == App.Settings.HistoryDays) return;
            var limit = DateTime.UtcNow.AddDays(-days);
            var old = days == 0 ? 0 : App.History.CountBefore(limit);
            if (old > 0 && MessageBox.Show(this, $"Se borrarán ahora {old:N0} visitas anteriores al {limit.ToLocalTime():d}. No se puede deshacer.\n\n¿Continuar?", "Historial",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) { combo.SelectedIndex = Current(); return; }
            App.Settings.HistoryDays = days;
            if (old > 0) App.History.Purge(limit);
        };
        Note("Conservar el historial");
        _panel.Children.Add(combo);
    }

    private static TextBlock Text(string text, double size, string brush, double top)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    private void Head(string text)
    {
        var t = Text(text, 15, "TextBrush", 20);
        t.FontWeight = FontWeights.SemiBold;
        t.Margin = new Thickness(0, 20, 0, 8);
        _panel.Children.Add(t);
    }

    private void Note(string text, double top = 0) => _panel.Children.Add(Text(text, 12, "SubTextBrush", top));

    private void Toggle(string label, string? detail, bool value, Action<bool> apply, string id)
    {
        var content = new StackPanel { Children = { Text(label, 13, "TextBrush", 0) } };
        if (detail is not null) content.Children.Add(Text(detail, 12, "SubTextBrush", 1));
        var c = new CheckBox { Content = content, IsChecked = value, Margin = new Thickness(0, 5, 0, 5) };
        AutomationProperties.SetName(c, label);
        AutomationProperties.SetAutomationId(c, id);
        c.Click += (_, _) => apply(c.IsChecked == true);
        _panel.Children.Add(c);
    }

    private void Links(params (string Text, Action Open)[] items)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var (text, open) in items)
        {
            var b = new Button { Content = text, Style = (Style)FindResource("PillButton"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 8) };
            b.Click += (_, _) => open();
            row.Children.Add(b);
        }
        _panel.Children.Add(row);
    }
}
