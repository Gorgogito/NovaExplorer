using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace NovaExplorer.App;

/// <summary>
/// La barra de tareas de Windows 11 muestra el icono a 24 px (por la escala), pero WPF entrega el de 32 y al reducirlo
/// queda borroso. Se entrega directamente la imagen del .ico con el tamaño exacto.
/// </summary>
internal static class TaskbarIcon
{
    public static void Attach(Window w)
    {
        IntPtr icon = 0;
        void Set(double scale)
        {
            // 32512 = identificador del icono de la aplicación dentro del ejecutable (ApplicationIcon).
            var px = (int)Math.Round(24 * scale);
            var next = LoadImage(GetModuleHandle(null), 32512, 1 /* IMAGE_ICON */, px, px, 0);
            if (next == 0) return;
            SendMessage(new WindowInteropHelper(w).Handle, 0x80 /* WM_SETICON */, 1 /* ICON_BIG */, next);
            if (icon != 0) DestroyIcon(icon);
            icon = next;
        }
        w.Loaded += (_, _) => Set(VisualTreeHelper.GetDpi(w).DpiScaleX);
        w.DpiChanged += (_, e) => w.Dispatcher.BeginInvoke(() => { if (w.IsLoaded) Set(e.NewDpi.DpiScaleX); });
        w.Closed += (_, _) => { if (icon != 0) DestroyIcon(icon); icon = 0; };
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll", EntryPoint = "LoadImageW")] private static extern IntPtr LoadImage(IntPtr module, IntPtr id, uint type, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
}
