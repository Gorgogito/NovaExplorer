using System.Reflection;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace NovaExplorer.App;

/// <summary>
/// El control WebView2 de WPF, ante un <c>window.close()</c> de la página, cierra la VENTANA que lo contiene, es decir,
/// todo el navegador. Aquí se retira ese manejador interno para poder cerrar solo la pestaña.
/// No hay una opción pública: se localiza por reflexión (verificado con WebView2 1.0.4370.26).
/// </summary>
internal static class WebViewClose
{
    // El manejador vive en un objeto interno del control (campo m_webview2Base).
    private static readonly FieldInfo? Inner = typeof(WebView2).GetField("m_webview2Base", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo? Handler = Inner?.FieldType.GetMethod("CoreWebView2_WindowCloseRequested", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>Llamar una vez inicializado el control. Si una versión futura cambiara los nombres, devuelve false.</summary>
    public static bool Detach(WebView2 view)
    {
        if (Handler is null || Inner?.GetValue(view) is not { } target) { Diag.Error("window.close: no se encontró el manejador del control WebView2"); return false; }
        var d = (EventHandler<object>)Handler.CreateDelegate(typeof(EventHandler<object>), target);
        view.CoreWebView2.WindowCloseRequested -= d;
        return true;
    }
}
