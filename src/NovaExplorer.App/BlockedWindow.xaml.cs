using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using NovaExplorer.Core.AdBlock;

namespace NovaExplorer.App;

/// <summary>Qué se ha bloqueado en la página de una pestaña, en vivo, con la opción de permitir un dominio solo en ese sitio.</summary>
public partial class BlockedWindow : Window
{
    private readonly TabModel _tab;

    public BlockedWindow(Window owner, TabModel tab)
    {
        _tab = tab;
        InitializeComponent();
        Owner = owner;
        ThemeManager.StyleTitleBar(this);
        List.ItemsSource = tab.Blocked.Entries;
        void ShowEmpty() => Empty.Visibility = tab.Blocked.Entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NotifyCollectionChangedEventHandler changed = (_, _) => ShowEmpty();
        tab.Blocked.Entries.CollectionChanged += changed;
        Closed += (_, _) => tab.Blocked.Entries.CollectionChanged -= changed;
        ShowEmpty();
    }

    private async void Allow_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is not BlockedEntry entry) return;
        await AllowAsync(entry);
    }

    internal async Task AllowAsync(BlockedEntry entry)
    {
        if (!Uri.TryCreate(_tab.Url, UriKind.Absolute, out var page) || CustomRules.Allow(entry.Host, page.Host) is not { } rule)
        {
            Status.Text = "No se puede crear una regla para este dominio.";
            return;
        }
        Status.Text = "Aplicando…";
        await App.AdBlock.AddCustomRuleAsync(rule);
        Status.Text = $"{entry.Host} se permite en {CustomRules.Site(page.Host)}. Para deshacerlo: escudo → «Quitar mis reglas de este sitio». Algunas reglas estrictas de las listas pueden seguir bloqueándolo.";
        _tab.Core?.Reload();
    }
}
