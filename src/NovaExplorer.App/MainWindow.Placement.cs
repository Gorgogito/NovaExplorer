using System.Windows;
using NovaExplorer.Core.Services;

namespace NovaExplorer.App;

// La ventana normal recuerda tamaño, posición y si estaba maximizada. Las privadas abren siempre igual y no dejan rastro.
public partial class MainWindow
{
    private void RestorePlacement()
    {
        if (_isPrivate || WindowPlacement.Parse(App.Settings.Get(WindowPlacement.Key)) is not { } p) return;
        Width = Math.Clamp(p.Width, MinWidth, Math.Max(MinWidth, SystemParameters.VirtualScreenWidth));
        Height = Math.Clamp(p.Height, MinHeight, Math.Max(MinHeight, SystemParameters.VirtualScreenHeight));
        if (p.IsReachable(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = p.Left;
            Top = p.Top;
        }
        if (p.Maximized) WindowState = WindowState.Maximized;
    }

    private void SavePlacement()
    {
        if (_isPrivate || RestoreBounds is not { IsEmpty: false } r) return;
        // En pantalla completa cuenta el estado que tenía antes; minimizada, vuelve normal.
        var state = _windowed?.State ?? WindowState;
        App.Settings.Set(WindowPlacement.Key, new WindowPlacement(r.Left, r.Top, r.Width, r.Height, state == WindowState.Maximized).ToString());
    }
}
