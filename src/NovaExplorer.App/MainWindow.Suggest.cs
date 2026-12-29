using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NovaExplorer.Core.Services;

namespace NovaExplorer.App;

/// <summary>Fila del desplegable de la barra de direcciones. Sin <see cref="Item"/>: ir a lo escrito o buscarlo.</summary>
public sealed record SuggestionRow(string Glyph, string Title, string Detail, Suggestion? Item);

// Sugerencias de la barra de direcciones. La primera fila es siempre lo escrito, así que Intro hace lo mismo que sin desplegable.
public partial class MainWindow
{
    private bool _settingAddress;
    private int _suggestVersion;

    /// <summary>Cambia el texto desde el programa, sin que parezca que el usuario escribe.</summary>
    private void SetAddress(string text)
    {
        _settingAddress = true;
        AddressBar.Text = text;
        _settingAddress = false;
        CloseSuggestions();
    }

    private void CloseSuggestions()
    {
        _suggestVersion++;   // descarta la búsqueda que pudiera estar en marcha
        SuggestPopup.IsOpen = false;
    }

    private async void AddressBar_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_settingAddress || !AddressBar.IsKeyboardFocused) return;
        await SuggestAsync(AddressBar.Text);
    }

    private async Task SuggestAsync(string text)
    {
        var version = ++_suggestVersion;
        var query = text.Trim();
        if (query.Length == 0) { CloseSuggestions(); return; }
        await Task.Delay(60);   // mientras se teclea seguido no se consulta la base
        if (version != _suggestVersion) return;
        var tabs = _tabs.Where(t => t != _current && !t.IsNewTab && t.Url.Length > 0).Select(t => new Suggestion(SuggestionKind.Tab, t.Title, t.Url, t)).ToList();
        List<Suggestion> found;
        try { found = await Task.Run(() => App.Suggestions.Find(query, tabs)); }
        catch (Microsoft.Data.Sqlite.SqliteException ex) { Diag.Error("sugerencias", ex); return; }
        if (version != _suggestVersion || _closed) return;

        var template = App.Settings.SearchTemplate;
        var isSearch = UrlResolver.IsSearch(query);
        var rows = new List<SuggestionRow> { isSearch ? new("\uE721", query, $"Buscar con {SearchEngines.NameOf(template)}", null) : new("\uE774", query, "Ir a esta dirección", null) };
        rows.AddRange(found.Select(s => s.Kind switch
        {
            SuggestionKind.Tab => new SuggestionRow("\uE8A7", s.Title, "Cambiar a la pestaña · " + SuggestionService.Short(s.Url), s),
            SuggestionKind.Bookmark => new SuggestionRow("\uE735", s.Title, SuggestionService.Short(s.Url), s),
            _ => new SuggestionRow("\uE81C", s.Title, SuggestionService.Short(s.Url), s),
        }));
        SuggestList.ItemsSource = rows;
        SuggestList.SelectedIndex = 0;
        SuggestPopup.IsOpen = true;
    }

    /// <summary>Teclas del desplegable. El foco sigue en la barra para poder continuar escribiendo.</summary>
    private void AddressBar_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!SuggestPopup.IsOpen) return;
        var n = SuggestList.Items.Count;
        switch (e.Key)
        {
            case Key.Down: SuggestList.SelectedIndex = (SuggestList.SelectedIndex + 1) % n; break;
            case Key.Up: SuggestList.SelectedIndex = (SuggestList.SelectedIndex + n - 1) % n; break;
            case Key.Enter when SuggestList.SelectedItem is SuggestionRow { Item: not null } row: AcceptSuggestion(row); break;
            case Key.Escape: CloseSuggestions(); break;   // la siguiente pulsación restaura la dirección
            default: return;
        }
        SuggestList.ScrollIntoView(SuggestList.SelectedItem);
        e.Handled = true;
    }

    private void SuggestList_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && ((e.OriginalSource as FrameworkElement)?.DataContext ?? (e.OriginalSource as FrameworkContentElement)?.DataContext) is SuggestionRow row) AcceptSuggestion(row);
    }

    private void AcceptSuggestion(SuggestionRow row)
    {
        CloseSuggestions();
        if (row.Item is not { } s) Navigate(row.Title);
        else if (s.Tab is TabModel t && _tabs.Contains(t))
        {
            SetAddress(_current is { IsNewTab: false } c ? c.Url : "");   // la pestaña que se deja recupera su dirección
            GoToTab(t);
        }
        else Navigate(s.Url);
    }

    private void AddressBar_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => CloseSuggestions();
}
