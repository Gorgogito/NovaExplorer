using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NovaExplorer.Core.Services;

namespace NovaExplorer.App;

public enum LibraryMode { Bookmarks, History }

/// <summary>Marcadores (con carpetas, edición e importación) o historial.</summary>
public partial class LibraryWindow : Window
{
    private sealed record Row(long Id, string Title, string Url, string Sub);

    private readonly LibraryMode _mode;
    private readonly MainWindow _main;
    private string? _folder;   // null = todas; "" = sin carpeta
    private bool _fillingFolders;

    public LibraryWindow(LibraryMode mode, MainWindow owner)
    {
        _mode = mode;
        _main = owner;
        Owner = owner;
        InitializeComponent();
        ThemeManager.StyleTitleBar(this);
        var bookmarks = mode == LibraryMode.Bookmarks;
        Title = bookmarks ? "Marcadores" : "Historial";
        EditBtn.Visibility = ImportBtn.Visibility = bookmarks ? Visibility.Visible : Visibility.Collapsed;
        ClearBtn.Visibility = !bookmarks && !owner.IsPrivate ? Visibility.Visible : Visibility.Collapsed;
        if (!bookmarks) { FolderColumn.Width = new GridLength(0); Folders.Visibility = Visibility.Collapsed; }
        // Los colores de selección de Windows no se leen sobre el tema de Nova.
        foreach (var key in new[] { SystemColors.HighlightBrushKey, SystemColors.InactiveSelectionHighlightBrushKey }) Folders.Resources[key] = FindResource("BorderBrushNova");
        foreach (var key in new[] { SystemColors.HighlightTextBrushKey, SystemColors.InactiveSelectionHighlightTextBrushKey }) Folders.Resources[key] = FindResource("TextBrush");
        FillFolders();
        Reload();
        SearchBox.Focus();
    }

    private List<Row> Selected => [.. List.SelectedItems.Cast<Row>()];

    private void Reload()
    {
        var q = SearchBox.Text;
        List.ItemsSource = _mode == LibraryMode.Bookmarks
            ? App.Bookmarks.Search(q, 5000, _folder).Select(b => new Row(b.Id, b.Title, b.Url, b.Folder.Length > 0 && b.Folder != _folder ? $"{b.Folder.Replace("/", " › ")} · {b.Url}" : b.Url)).ToList()
            : App.History.Search(q).Select(h => new Row(h.Id, h.Title, h.Url, $"{h.VisitedUtc.ToLocalTime():g} · {h.Url}")).ToList();
        UpdateButtons();
    }

    internal void Refresh()
    {
        FillFolders();
        Reload();
    }

    private void UpdateButtons()
    {
        var n = List.SelectedItems.Count;
        EditBtn.IsEnabled = DeleteBtn.IsEnabled = n > 0;
        EditBtn.Content = n > 1 ? "Mover a carpeta…" : "Editar…";
    }

    // ───────────── Carpetas ─────────────

    private void FillFolders()
    {
        if (_mode != LibraryMode.Bookmarks) return;
        var folders = App.Bookmarks.Folders();
        if (_folder is { Length: > 0 } && !folders.Contains(_folder)) _folder = null;
        _fillingFolders = true;
        Folders.Items.Clear();
        TreeViewItem Node(string text, string? path)
        {
            var i = new TreeViewItem { Header = text, Tag = path, IsExpanded = true, IsSelected = path == _folder, Padding = new Thickness(4, 3, 4, 3) };
            i.SetResourceReference(ForegroundProperty, "TextBrush");
            return i;
        }
        Folders.Items.Add(Node("Todos", null));
        Folders.Items.Add(Node("Sin carpeta", ""));
        var nodes = new Dictionary<string, TreeViewItem>();
        foreach (var f in folders)
        {
            var cut = f.LastIndexOf('/');
            var node = nodes[f] = Node(f[(cut + 1)..], f);
            (cut < 0 ? Folders.Items : nodes[f[..cut]].Items).Add(node);
        }
        _fillingFolders = false;
    }

    private void Folders_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_fillingFolders || e.NewValue is not TreeViewItem i) return;
        _folder = (string?)i.Tag;
        Reload();
    }

    private void Folders_RightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var d = e.OriginalSource as DependencyObject;
        while (d is not null and not TreeViewItem) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        if (d is not TreeViewItem { Tag: string { Length: > 0 } path } item) return;
        item.IsSelected = true;
        e.Handled = true;
        var menu = new ContextMenu();
        var rename = new MenuItem { Header = "Cambiar nombre o ubicación…" };
        rename.Click += (_, _) =>
        {
            if (Dialogs.Prompt(this, "Carpeta", "Nombre (usa / para meterla en otra)", path) is not { } name || BookmarkService.NormalizeFolder(name) is not { Length: > 0 } to) return;
            App.Bookmarks.RenameFolder(path, to);
            _folder = to;
            Refresh();
        };
        var delete = new MenuItem { Header = "Eliminar carpeta y sus marcadores…" };
        delete.Click += (_, _) =>
        {
            var n = App.Bookmarks.Search(null, int.MaxValue, path).Count;
            if (MessageBox.Show(this, $"Se eliminarán la carpeta «{path}» y {(n == 1 ? "su marcador" : $"sus {n} marcadores")}.\n\n¿Continuar?", "Marcadores", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            App.Bookmarks.DeleteFolder(path);
            Refresh();
        };
        menu.Items.Add(rename);
        menu.Items.Add(delete);
        menu.IsOpen = true;
    }

    // ───────────── Elementos ─────────────

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => Reload();

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void List_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is Row r) _main.OpenInNewTab(r.Url);
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) foreach (var r in Selected.Take(20)) _main.OpenInNewTab(r.Url);
        else if (e.Key == Key.Delete) DeleteSelected();
    }

    private void Delete_Click(object sender, RoutedEventArgs e) => DeleteSelected();

    private void DeleteSelected()
    {
        var rows = Selected;
        if (rows.Count == 0) return;
        if (rows.Count > 1 && MessageBox.Show(this, $"¿Eliminar {rows.Count} elementos?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        foreach (var r in rows)
            if (_mode == LibraryMode.Bookmarks) App.Bookmarks.Remove(r.Url); else App.History.Remove(r.Id);
        Refresh();
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        var rows = Selected;
        if (rows.Count == 0) return;
        if (rows.Count == 1 ? BookmarkDialog.Edit(this, rows[0].Url) : BookmarkDialog.Move(this, [.. rows.Select(r => r.Id)])) Refresh();
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = ImportBtn, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        foreach (var s in BookmarkImporter.Detect(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)))
        {
            var mi = new MenuItem { Header = s.Name };
            mi.Click += (_, _) => Import(s.Path);
            menu.Items.Add(mi);
        }
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        var file = new MenuItem { Header = "Archivo HTML exportado de otro navegador…" };
        file.Click += (_, _) =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Importar marcadores", Filter = "Marcadores|*.html;*.htm;Bookmarks|Todos los archivos|*.*" };
            if (d.ShowDialog(this) == true) Import(d.FileName);
        };
        menu.Items.Add(file);
        menu.IsOpen = true;
    }

    internal void Import(string path)
    {
        try
        {
            var (added, existing, skipped) = App.Bookmarks.Import(BookmarkImporter.ReadFile(path));
            Refresh();
            Hint.Text = $"Importados: {added}" + (existing > 0 ? $" · ya los tenías: {existing}" : "") + (skipped > 0 ? $" · omitidos por no ser páginas web: {skipped}" : "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException) { Hint.Text = "No se pudo importar: " + ex.Message; }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        ClearDataWindow.Open(_main);
        Reload();
    }
}
