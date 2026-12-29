using System.Windows;

namespace NovaExplorer.App;

// Pantalla completa pedida por la página (vídeos, juegos, presentaciones): WebView2 solo llena su propio control, así que
// la ventana oculta sus barras y ocupa el monitor mientras la pestaña actual tenga un elemento a pantalla completa.
public partial class MainWindow
{
    private sealed record WindowedState(WindowState State, WindowStyle Style, ResizeMode Resize, Visibility Rail, Visibility Panel);

    private WindowedState? _windowed;

    private void UpdateFullScreen()
    {
        if (_closed) return;
        var wanted = _current?.Core?.ContainsFullScreenElement == true;
        if (wanted == _windowed is not null) return;
        if (wanted)
        {
            _windowed = new(WindowState, WindowStyle, ResizeMode, Rail.Visibility, PanelBorder.Visibility);
            TabBar.Visibility = ToolBar.Visibility = Rail.Visibility = PanelBorder.Visibility = Visibility.Collapsed;
            ProgressRow.Height = new GridLength(0);
            // Una ventana ya maximizada no taparía la barra de tareas: hay que volver a maximizarla sin marco.
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            var w = _windowed!;
            _windowed = null;
            WindowState = WindowState.Normal;
            WindowStyle = w.Style;
            ResizeMode = w.Resize;
            WindowState = w.State;
            TabBar.Visibility = ToolBar.Visibility = Visibility.Visible;
            Rail.Visibility = w.Rail;
            PanelBorder.Visibility = w.Panel;
            ProgressRow.Height = new GridLength(2);
        }
    }

    private static void LeaveFullScreen(TabModel? tab)
    {
        if (tab?.Core is { ContainsFullScreenElement: true } core) _ = core.ExecuteScriptAsync("document.exitFullscreen()");
    }
}
