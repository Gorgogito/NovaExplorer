using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace NovaExplorer.App;

/// <summary>Editar un marcador o mover varios a una carpeta. Devuelven true si se guardó algo.</summary>
internal static class BookmarkDialog
{
    public static bool Edit(Window owner, string url)
    {
        if (App.Bookmarks.Get(url) is not { } b) return false;
        var title = Box(b.Title, "Título");
        var address = Box(b.Url, "Dirección");
        var folder = FolderBox(b.Folder);
        return Show(owner, "Editar marcador", [("Título", title), ("Dirección", address), ("Carpeta", folder)], () =>
        {
            if (!Uri.TryCreate(address.Text.Trim(), UriKind.Absolute, out _)) return "Escribe una dirección completa, por ejemplo https://ejemplo.com";
            return App.Bookmarks.Update(b.Id, title.Text, address.Text.Trim(), folder.Text) ? null : "Ya hay otro marcador con esa dirección.";
        });
    }

    public static bool Move(Window owner, IReadOnlyList<long> ids)
    {
        var folder = FolderBox("");
        return Show(owner, $"Mover {ids.Count} marcadores", [("Carpeta", folder)], () => { App.Bookmarks.Move(ids, folder.Text); return null; });
    }

    private static TextBox Box(string text, string name)
    {
        var b = new TextBox { Text = text, Padding = new Thickness(6, 5, 6, 5) };
        AutomationProperties.SetName(b, name);
        return b;
    }

    private static ComboBox FolderBox(string current)
    {
        var c = new ComboBox { IsEditable = true, ItemsSource = App.Bookmarks.Folders(), Text = current, Padding = new Thickness(6, 5, 6, 5) };
        AutomationProperties.SetName(c, "Carpeta");
        return c;
    }

    private static bool Show(Window owner, string title, (string Label, Control Field)[] fields, Func<string?> save)
    {
        var win = new Window { Owner = owner, Title = title, Width = 460, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        win.SetResourceReference(Control.BackgroundProperty, "BgBrush");
        ThemeManager.StyleTitleBar(win);
        var panel = new StackPanel { Margin = new Thickness(18, 8, 18, 18) };
        TextBlock Text(string t, string brush)
        {
            var l = new TextBlock { Text = t, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 4) };
            l.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return l;
        }
        foreach (var (label, field) in fields) { panel.Children.Add(Text(label, "TextBrush")); panel.Children.Add(field); }
        panel.Children.Add(Text("Escribe un nombre nuevo para crear la carpeta; con / la metes en otra (Trabajo/Proyectos). Vacía: sin carpeta.", "SubTextBrush"));
        var error = Text("", "TextBrush");
        error.Visibility = Visibility.Collapsed;
        panel.Children.Add(error);
        var style = (Style)win.FindResource("PillButton");
        var ok = new Button { Content = "Guardar", IsDefault = true, Style = style, Padding = new Thickness(18, 6, 18, 6) };
        var cancel = new Button { Content = "Cancelar", IsCancel = true, Style = style, Padding = new Thickness(18, 6, 18, 6), Margin = new Thickness(8, 0, 0, 0) };
        ok.Click += (_, _) =>
        {
            if (save() is { } problem) { error.Text = problem; error.Visibility = Visibility.Visible; }
            else win.DialogResult = true;
        };
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), Children = { ok, cancel } });
        win.Content = panel;
        win.Loaded += (_, _) => fields[0].Field.Focus();
        return win.ShowDialog() == true;
    }
}
