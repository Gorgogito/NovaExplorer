using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using NovaExplorer.Core.AdBlock;

namespace NovaExplorer.App;

/// <summary>Listas del bloqueador y reglas propias. Nada cambia hasta pulsar «Guardar y aplicar».</summary>
public sealed class FiltersWindow : Window
{
    private static FiltersWindow? _open;
    private readonly Dictionary<string, CheckBox> _checks = [];
    private readonly TextBox _rules;
    private readonly TextBlock _status;
    private readonly Button _save;
    private string _loaded;

    public static FiltersWindow Open(Window owner)
    {
        if (_open is null)
        {
            _open = new FiltersWindow(owner);
            _open.Closed += (_, _) => _open = null;
            _open.Show();
        }
        else _open.Activate();
        return _open;
    }

    private FiltersWindow(Window owner)
    {
        Owner = owner;
        Title = "Listas y filtros propios";
        Width = 620; Height = 720; MinWidth = 440; MinHeight = 400;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "BgBrush");
        ThemeManager.StyleTitleBar(this);

        var root = new DockPanel { Margin = new Thickness(18) };
        _save = new Button { Content = "Guardar y aplicar", Style = (Style)FindResource("PillButton"), Padding = new Thickness(18, 7, 18, 7) };
        AutomationProperties.SetAutomationId(_save, "Filters_Save");
        _save.Click += async (_, _) => await SaveAsync();
        _status = Text("", 12, "SubTextBrush");
        _status.Margin = new Thickness(12, 0, 0, 0);
        _status.VerticalAlignment = VerticalAlignment.Center;
        var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(_save, Dock.Left);
        bottom.Children.Add(_save);
        bottom.Children.Add(_status);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star), MinHeight = 90 });
        root.Children.Add(body);
        void Put(UIElement e, int row) { Grid.SetRow(e, row); body.Children.Add(e); }

        Put(Head("Listas"), 0);
        var lists = new StackPanel();
        foreach (var l in App.AdBlock.Lists)
        {
            var date = App.AdBlock.ListDate(l) is { } d ? $" · revisada el {d:d MMM, HH:mm}" : "";
            var c = new CheckBox { IsChecked = l.Enabled, Margin = new Thickness(0, 4, 0, 4), Content = new StackPanel { Children = { Text(l.Name, 13, "TextBrush"), Text(l.Note + date, 12, "SubTextBrush") } } };
            AutomationProperties.SetName(c, l.Name);
            AutomationProperties.SetAutomationId(c, "List_" + l.Id);
            _checks[l.Id] = c;
            lists.Children.Add(c);
        }
        Put(new ScrollViewer { Content = lists, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, 1);

        var rulesHead = new StackPanel { Margin = new Thickness(0, 14, 0, 6), Children = { Head("Mis reglas"), Text("Una por línea, con la sintaxis de uBlock Origin. Aquí aparecen también las que creas al ocultar elementos o permitir dominios. Las líneas que empiezan por ! son comentarios.", 12, "SubTextBrush") } };
        Put(rulesHead, 2);
        _loaded = App.AdBlock.CustomText;
        _rules = new TextBox
        {
            Text = _loaded, AcceptsReturn = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12.5, Padding = new Thickness(6),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(1),
        };
        _rules.SetResourceReference(BackgroundProperty, "SurfaceBrush");
        _rules.SetResourceReference(ForegroundProperty, "TextBrush");
        _rules.SetResourceReference(BorderBrushProperty, "BorderBrushNova");
        _rules.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "TextBrush");
        AutomationProperties.SetName(_rules, "Mis reglas");
        AutomationProperties.SetAutomationId(_rules, "Filters_Rules");
        Put(_rules, 3);
        Content = root;
        Activated += (_, _) => MergeOutsideChanges();
    }

    private static string Normal(string text) => text.Replace("\r\n", "\n");

    /// <summary>Incorpora lo que haya cambiado fuera (al ocultar un elemento, por ejemplo) sin perder lo escrito aquí.</summary>
    private void MergeOutsideChanges()
    {
        var now = App.AdBlock.CustomText;
        if (now == _loaded) return;
        var mine = Normal(_rules.Text);
        if (mine == Normal(_loaded)) _rules.Text = now;
        else
        {
            var before = CustomRules.Lines(_loaded).ToHashSet();
            var after = CustomRules.Lines(now).ToHashSet();
            var kept = mine.Split('\n').Where(l => after.Contains(l.Trim()) || !before.Contains(l.Trim()));
            var here = CustomRules.Lines(mine).ToHashSet();
            _rules.Text = string.Join('\n', kept.Concat(after.Where(l => !before.Contains(l) && !here.Contains(l))));
        }
        _loaded = now;
    }

    internal async Task SaveAsync()
    {
        MergeOutsideChanges();
        _save.IsEnabled = false;
        _status.Text = "Aplicando…";
        try
        {
            var failed = await App.AdBlock.ApplyAsync(_checks.Where(c => c.Value.IsChecked == true).Select(c => c.Key).ToHashSet(), Normal(_rules.Text));
            _loaded = App.AdBlock.CustomText;
            _status.Text = failed.Count == 0 ? "Aplicado. Recarga las páginas abiertas para ver el cambio."
                : $"Aplicado, pero no se pudo descargar: {string.Join(", ", failed.Select(l => l.Name))}. Se volverá a intentar cada hora.";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or OperationCanceledException or InvalidOperationException)
        {
            Diag.Error("filtros", ex);
            _status.Text = "No se pudo aplicar: " + ex.Message;
        }
        finally { _save.IsEnabled = true; }
    }

    private static TextBlock Text(string text, double size, string brush)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    private static TextBlock Head(string text)
    {
        var t = Text(text, 15, "TextBrush");
        t.FontWeight = FontWeights.SemiBold;
        t.Margin = new Thickness(0, 0, 0, 6);
        return t;
    }
}
