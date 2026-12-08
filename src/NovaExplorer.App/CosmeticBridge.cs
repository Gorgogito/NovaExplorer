using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace NovaExplorer.App;

/// <summary>
/// Objeto COM expuesto a las páginas como <c>chrome.webview.hostObjects.sync.nova</c>.
/// Solo devuelve datos de filtrado cosmético; cualquier página puede llamarlo, por eso no confía en sus argumentos
/// para el documento principal (usa la URL que fijó NavigationStarting).
/// </summary>
[ClassInterface(ClassInterfaceType.AutoDual)]
[ComVisible(true)]
public sealed class CosmeticBridge(TabModel tab, CoreWebView2 core)
{
    /// <summary>¿Esta combinación está asignada a una acción del navegador? Solo devuelve un booleano.</summary>
    public bool IsShortcut(string combo) => combo.Length < 40 && MainWindow.IsShortcutCombo(combo);

    /// <summary>JSON <c>{"hide":[...],"generic":bool}</c>, o cadena vacía si no hay que proteger este documento.</summary>
    public string Frame(string url, bool isTop)
    {
        try
        {
            var svc = App.AdBlock;
            var g = tab.Guard;
            if (!svc.Enabled || g.Allowlisted || g.TopUrl.Length == 0 || svc.Engine is null) return "";

            var effectiveUrl = isTop ? g.TopUrl : url;
            if (!effectiveUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return "";
            var res = svc.Cosmetic(effectiveUrl);

            if (isTop)
            {
                g.Exceptions = new HashSet<string>(res.Exceptions);
                // Los scriptlets se ejecutan con ExecuteScriptAsync (CDP): no les afecta la CSP de la página.
                if (!string.IsNullOrWhiteSpace(res.Script) && !g.ScriptletsRan)
                {
                    g.ScriptletsRan = true;
                    _ = core.ExecuteScriptAsync("try{" + res.Script + "\n}catch(e){}");
                }
            }
            Diag.Log($"frame top={isTop} {effectiveUrl} hide={res.Hide.Length} script={res.Script.Length} generic={!res.GenericHide}");
            return JsonSerializer.Serialize(new { hide = res.Hide, generic = isTop && !res.GenericHide });
        }
        catch (Exception ex)
        {
            Diag.Log("frame error: " + ex.Message);
            return "";
        }
    }
}
