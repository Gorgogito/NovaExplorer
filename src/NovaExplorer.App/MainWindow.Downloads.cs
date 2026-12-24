using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace NovaExplorer.App;

// Descargas: botón siempre visible con el porcentaje y panel propio. El aviso de WebView2 sigue saliendo al empezar
// (gestiona los archivos peligrosos), pero se cierra al perder el foco y no hay forma de volver a él desde la página.
public partial class MainWindow
{
    private readonly ObservableCollection<DownloadItem> _downloads = [];
    /// <summary>Vistas de pestañas ya cerradas que siguen vivas hasta que terminen sus descargas.</summary>
    private readonly HashSet<WebView2> _parkedViews = [];
    private static bool _sessionEnding;
    private DateTime _downloadsClosedAt;

    private void InitDownloads()
    {
        DownloadsList.ItemsSource = _downloads;
        DownloadsPopup.Closed += (_, _) => _downloadsClosedAt = DateTime.UtcNow;
        Application.Current.SessionEnding += (_, _) => _sessionEnding = true;
        Closing += ConfirmCloseWithDownloads;
        UpdateDownloadsButton();
    }

    private void TrackDownloads(WebView2 view) => view.CoreWebView2.DownloadStarting += (_, e) =>
    {
        var item = new DownloadItem(e.DownloadOperation, view);
        item.PropertyChanged += (_, _) =>
        {
            UpdateDownloadsButton();
            // Se difiere: no se puede destruir la vista dentro de su propio evento.
            if (!item.Live && _parkedViews.Contains(view)) Dispatcher.BeginInvoke(() => ReleaseView(view));
        };
        _downloads.Insert(0, item);
        UpdateDownloadsButton();
    };

    private bool HasLiveDownload(WebView2? view) => view is not null && _downloads.Any(d => d.View == view && d.Live);

    /// <summary>Retira la vista. Si aún descarga, la deja oculta y en blanco hasta que termine para no perder el seguimiento.</summary>
    private void ReleaseView(WebView2 view)
    {
        if (HasLiveDownload(view))
        {
            if (!_parkedViews.Add(view)) return;
            view.Visibility = Visibility.Collapsed;
            view.CoreWebView2.IsMuted = true;
            view.CoreWebView2.Navigate("about:blank");
            return;
        }
        _parkedViews.Remove(view);
        foreach (var d in _downloads.Where(d => d.View == view)) d.Detach();
        (view.Parent as System.Windows.Controls.Panel)?.Children.Remove(view);
        view.Dispose();
    }

    private void DisposeParkedViews()
    {
        foreach (var v in _parkedViews) v.Dispose();
        _parkedViews.Clear();
    }

    private void ConfirmCloseWithDownloads(object? sender, CancelEventArgs e)
    {
        var n = _downloads.Count(d => d.Live);
        if (n == 0 || _sessionEnding) return;
        var what = n == 1 ? "Hay una descarga sin terminar" : $"Hay {n} descargas sin terminar";
        e.Cancel = MessageBox.Show(this, $"{what}. Si cierras la ventana se cancelará.\n\n¿Cerrar de todos modos?", "NovaExplorer",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes;
    }

    private void UpdateDownloadsButton()
    {
        var live = _downloads.Where(d => d.Live).ToList();
        DownloadsBtn.Foreground = (Brush)FindResource(live.Count > 0 ? "AccentBrush" : "TextBrush");
        // Porcentaje conjunto; si algún tamaño se desconoce, se muestra cuántas hay.
        DownloadsText.Text = live.Count == 0 ? ""
            : live.All(d => d.Total is not null) ? $"{Math.Floor(live.Sum(d => d.Received) * 100.0 / live.Sum(d => d.Total!.Value))}%"
            : live.Count.ToString();
        DownloadsBtn.ToolTip = live.Count switch
        {
            0 => "Descargas",
            1 => $"{live[0].FileName}\n{live[0].Status}",
            _ => $"{live.Count} descargas en curso",
        };
        DownloadsEmpty.Visibility = _downloads.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DownloadsWarnBtn.Visibility = live.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ToggleDownloads() => DownloadsPopup.IsOpen = !DownloadsPopup.IsOpen;

    private void Downloads_Click(object sender, RoutedEventArgs e)
    {
        // El mismo clic que pulsa el botón ya cerró el panel: no volver a abrirlo.
        if ((DateTime.UtcNow - _downloadsClosedAt).TotalMilliseconds < 250) return;
        ToggleDownloads();
    }

    private void WithDownload(object sender, Action<DownloadItem> action)
    {
        if ((sender as FrameworkElement)?.DataContext is not DownloadItem d) return;
        try { action(d); }
        catch (Exception ex) { Diag.Log("download: " + ex.Message); }
    }

    private void DownloadPause_Click(object sender, RoutedEventArgs e) => WithDownload(sender, d => d.Pause());
    private void DownloadResume_Click(object sender, RoutedEventArgs e) => WithDownload(sender, d => d.Resume());
    private void DownloadCancel_Click(object sender, RoutedEventArgs e) => WithDownload(sender, d => d.Cancel());
    private void DownloadOpen_Click(object sender, RoutedEventArgs e) => WithDownload(sender, d =>
    {
        if (File.Exists(d.FilePath)) Process.Start(new ProcessStartInfo(d.FilePath) { UseShellExecute = true });
    });
    private void DownloadFolder_Click(object sender, RoutedEventArgs e) => WithDownload(sender, d =>
    {
        if (File.Exists(d.FilePath)) Process.Start("explorer.exe", $"/select,\"{d.FilePath}\"");
        else if (Path.GetDirectoryName(d.FilePath) is { } dir && Directory.Exists(dir)) Process.Start("explorer.exe", $"\"{dir}\"");
    });
    private void DownloadRemove_Click(object sender, RoutedEventArgs e) => WithDownload(sender, d =>
    {
        _downloads.Remove(d);
        UpdateDownloadsButton();
    });

    /// <summary>Panel de WebView2: ahí se responde a los avisos de seguridad («Conservar») de una descarga retenida.</summary>
    private void DownloadsWarn_Click(object sender, RoutedEventArgs e)
    {
        DownloadsPopup.IsOpen = false;
        try { _current?.Core?.OpenDefaultDownloadDialog(); }
        catch (Exception ex) { Diag.Log("download dialog: " + ex.Message); }
    }
}
