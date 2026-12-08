using System.Windows;
using System.Windows.Input;

namespace NovaExplorer.App;

public enum LibraryMode { Bookmarks, History }

public partial class LibraryWindow : Window
{
    private sealed record Row(long Id, string Title, string Url, string Sub);

    private readonly LibraryMode _mode;
    private readonly Action<string> _open;

    public LibraryWindow(LibraryMode mode, Action<string> open)
    {
        _mode = mode;
        _open = open;
        InitializeComponent();
        Title = mode == LibraryMode.Bookmarks ? "Marcadores" : "Historial";
        ClearBtn.Visibility = mode == LibraryMode.History ? Visibility.Visible : Visibility.Collapsed;
        Reload();
        SearchBox.Focus();
    }

    private void Reload()
    {
        var q = SearchBox.Text;
        List.ItemsSource = _mode == LibraryMode.Bookmarks
            ? App.Bookmarks.Search(q).Select(b => new Row(b.Id, b.Title, b.Url, b.Url)).ToList()
            : App.History.Search(q).Select(h => new Row(h.Id, h.Title, h.Url, $"{h.VisitedUtc.ToLocalTime():g} · {h.Url}")).ToList();
    }

    private void SearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => Reload();

    private void List_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (List.SelectedItem is Row r) _open(r.Url);
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && List.SelectedItem is Row open) { _open(open.Url); return; }
        if (e.Key != Key.Delete || List.SelectedItem is not Row r) return;
        if (_mode == LibraryMode.Bookmarks) App.Bookmarks.Remove(r.Url);
        else App.History.Remove(r.Id);
        Reload();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "¿Borrar todo el historial?", "Historial", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        App.History.Clear();
        Reload();
    }
}
