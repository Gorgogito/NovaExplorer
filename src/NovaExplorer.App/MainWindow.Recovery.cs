using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace NovaExplorer.App;

// Recuperación cuando se cae el proceso de una página o el del motor entero. Las pestañas de fondo quedan descartadas (se recargan
// al seleccionarlas); la actual muestra un aviso con el botón «Recargar», para no entrar en un bucle si la página vuelve a caerse.
public partial class MainWindow
{
    private static bool IsFatal(CoreWebView2ProcessFailedEventArgs e)
    {
        Diag.Error($"proceso de WebView2: {e.ProcessFailedKind}, motivo {e.Reason}, código {e.ExitCode}");
        return e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited;
    }

    private void OnTabProcessFailed(TabModel tab, WebView2 view, CoreWebView2ProcessFailedEventArgs e)
    {
        if (!IsFatal(e) || _closed) return;
        var browserGone = e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited;
        if (tab.View == view)
        {
            // Se suelta ya: con el motor caído, cualquier acceso a la vista lanza una excepción.
            tab.View = null;
            tab.Creation = null;
            tab.IsSuspended = tab.IsLoading = tab.LinkedToOpener = false;
            tab.BlockedCount = 0;
            foreach (var t in _tabs.Where(t => t.Opener == tab)) t.LinkedToOpener = false;
            if (tab == _current)
            {
                tab.Crashed = true;
                CrashPanel.Visibility = Visibility.Visible;
                Progress.Visibility = Visibility.Hidden;
                BackBtn.IsEnabled = FwdBtn.IsEnabled = false;
                UpdateFullScreen();
                UpdateShield();
            }
        }
        else if (!browserGone || !_parkedViews.Contains(view)) return;
        // Se difiere: no se puede destruir la vista dentro de su propio evento.
        Dispatcher.BeginInvoke(() => { if (browserGone) DropDeadView(view); else ReleaseView(view); });
    }

    /// <summary>El motor ya no existe: sus descargas se perdieron y la vista no admite más llamadas que Dispose.</summary>
    private void DropDeadView(WebView2 view)
    {
        _parkedViews.Remove(view);
        foreach (var d in _downloads.Where(d => d.View == view).ToList()) d.Fail();
        (view.Parent as System.Windows.Controls.Panel)?.Children.Remove(view);
        try { view.Dispose(); }
        catch (Exception ex) { Diag.Error("vista caída", ex); }
    }

    private void OnAppProcessFailed(SidebarApp app, WebView2 view, CoreWebView2ProcessFailedEventArgs e)
    {
        if (!IsFatal(e) || _closed || !_appViews.TryGetValue(app.Name, out var v) || v != view) return;
        var browserGone = e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited;
        _appViews.Remove(app.Name);
        _appGuards.Remove(app.Name);
        if (_activeApp?.Name == app.Name) TogglePanel(app);   // se cierra el panel; al volver a abrirlo se crea de nuevo
        Dispatcher.BeginInvoke(() => { if (browserGone) DropDeadView(view); else ReleaseView(view); });
    }

    private void Recover(TabModel tab)
    {
        tab.Crashed = false;
        CrashPanel.Visibility = Visibility.Collapsed;
        _ = EnsureViewAsync(tab);
    }

    private void CrashReload_Click(object sender, RoutedEventArgs e) { if (_current is { Crashed: true } t) Recover(t); }
}
