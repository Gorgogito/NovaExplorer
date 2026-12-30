using System.Windows.Controls;
using NovaExplorer.Core.AdBlock;

namespace NovaExplorer.App;

// Herramientas del bloqueador para la página actual: ocultar elementos, ver lo bloqueado y deshacer las reglas propias del sitio.
public partial class MainWindow
{
    private void AddShieldTools(ContextMenu menu, string? host)
    {
        MenuItem Item(string header, Action action, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled };
            mi.Click += (_, _) => action();
            return mi;
        }
        var active = host is not null && App.AdBlock.Enabled && !App.AdBlock.IsAllowlisted(host);
        menu.Items.Add(Item("Ocultar un elemento de la página…", () => _ = PickElementAsync(), active));
        menu.Items.Add(Item("Ver lo bloqueado en esta página…", () => { if (_current is { } t) new BlockedWindow(this, t).Show(); }, host is not null));
        if (host is not null && CustomRules.ForSite(App.AdBlock.CustomText, host) is { Count: > 0 } rules)
            menu.Items.Add(Item($"Quitar mis reglas de este sitio ({rules.Count})", () => _ = RemoveSiteRulesAsync(rules)));
        menu.Items.Add(Item("Listas y filtros propios…", () => FiltersWindow.Open(this)));
        menu.Items.Add(new Separator());
    }

    private async Task PickElementAsync()
    {
        if (_current is not { Picking: false } tab || tab.Core is not { } core || CurrentHost is not { } host) return;
        tab.Picking = true;
        tab.View!.Focus();
        try
        {
            if (await ElementPicker.PickAsync(core) is not { } selector) return;
            if (CustomRules.Hide(host, selector) is { } rule) await App.AdBlock.AddCustomRuleAsync(rule);
        }
        catch (Exception ex) { Diag.Error("ocultar elemento", ex); }
        finally { tab.Picking = false; }
    }

    private async Task RemoveSiteRulesAsync(IReadOnlyCollection<string> rules)
    {
        var core = _current?.Core;
        try
        {
            await App.AdBlock.RemoveCustomRulesAsync(rules);
            core?.Reload();
        }
        catch (Exception ex) { Diag.Error("quitar reglas", ex); }
    }
}
