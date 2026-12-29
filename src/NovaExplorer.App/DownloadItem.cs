using System.ComponentModel;
using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace NovaExplorer.App;

/// <summary>Una descarga en el panel. La operación solo informa mientras exista el WebView2 que la inició.</summary>
public sealed class DownloadItem : INotifyPropertyChanged
{
    private readonly CoreWebView2DownloadOperation _op;
    private DateTime _sampleTime = DateTime.UtcNow;
    private long _sampleBytes;
    private double _speed;
    private bool _detached;

    public DownloadItem(CoreWebView2DownloadOperation op, WebView2 view)
    {
        _op = op;
        View = view;
        Refresh();
        op.BytesReceivedChanged += (_, _) => { if (Sample()) Refresh(); };
        op.StateChanged += (_, _) => Refresh();
    }

    /// <summary>Vista que inició la descarga; null cuando ya se destruyó.</summary>
    public WebView2? View { get; private set; }

    public string FilePath { get; private set; } = "";
    public string FileName => Path.GetFileName(FilePath);
    public long Received { get; private set; }
    public long? Total { get; private set; }
    public bool Running { get; private set; }
    public bool Paused { get; private set; }
    public bool Completed { get; private set; }
    public bool Resumable { get; private set; }
    public string Status { get; private set; } = "";

    /// <summary>En curso o pausada por el usuario: destruir su vista la haría perderse.</summary>
    public bool Live => Running || Paused;
    public double Percent => Completed ? 100 : Total is > 0 ? Math.Min(100, Received * 100.0 / Total.Value) : 0;
    public bool Indeterminate => Running && Total is null;

    public Visibility ProgressVisibility => Show(Live);
    public Visibility PauseVisibility => Show(Running);
    public Visibility ResumeVisibility => Show(Resumable);
    public Visibility CancelVisibility => Show(Live);
    public Visibility OpenVisibility => Show(Completed);
    public Visibility RemoveVisibility => Show(!Live);

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Pause() { if (!_detached) _op.Pause(); }
    public void Resume() { if (!_detached) _op.Resume(); }
    public void Cancel() { if (!_detached) _op.Cancel(); }

    /// <summary>La vista se destruye: se conserva el último estado conocido, ya sin poder reanudar.</summary>
    public void Detach()
    {
        _detached = true;
        View = null;
        Resumable = false;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    /// <summary>El motor se cayó con la descarga a medias.</summary>
    public void Fail()
    {
        if (Live) Status = "Interrumpida · el motor web se cerró";
        Running = Paused = false;
        Detach();
    }

    /// <summary>Recalcula la velocidad; devuelve false si es pronto para repintar.</summary>
    private bool Sample()
    {
        var now = DateTime.UtcNow;
        var secs = (now - _sampleTime).TotalSeconds;
        if (secs < 0.5) return false;
        var bytes = (long)_op.BytesReceived;
        var current = Math.Max(0, bytes - _sampleBytes) / secs;
        _speed = _speed <= 0 ? current : _speed * 0.7 + current * 0.3;
        _sampleTime = now;
        _sampleBytes = bytes;
        return true;
    }

    private void Refresh()
    {
        if (_detached) return;
        FilePath = _op.ResultFilePath;
        Received = (long)_op.BytesReceived;
        Total = _op.TotalBytesToReceive is { } t && t > 0 ? (long)t : null;
        var reason = _op.InterruptReason;
        Running = _op.State == CoreWebView2DownloadState.InProgress;
        Completed = _op.State == CoreWebView2DownloadState.Completed;
        Paused = !Running && !Completed && reason == CoreWebView2DownloadInterruptReason.UserPaused;
        Resumable = !Running && !Completed && _op.CanResume;
        if (!Running) { _speed = 0; _sampleTime = DateTime.UtcNow; _sampleBytes = Received; }
        Status = Describe(reason);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    private string Describe(CoreWebView2DownloadInterruptReason reason)
    {
        if (Completed) return $"Completada · {Size(Received)}";
        var progress = Total is { } total ? $"{Size(Received)} de {Size(total)}" : Size(Received);
        if (Paused) return "En pausa · " + progress;
        if (!Running) return reason == CoreWebView2DownloadInterruptReason.UserCanceled ? "Cancelada" : "Interrumpida · " + progress;
        if (_speed <= 0) return progress;
        var text = $"{progress} · {Size((long)_speed)}/s";
        return Total is { } all ? $"{text} · quedan {Remaining((all - Received) / _speed)}" : text;
    }

    private static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.00} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        _ => $"{bytes / 1024.0:0} KB",
    };

    private static string Remaining(double seconds) => seconds switch
    {
        < 60 => $"{Math.Max(1, seconds):0} s",
        < 3600 => $"{seconds / 60:0} min",
        < 360000 => $"{(int)(seconds / 3600)} h {(int)(seconds % 3600 / 60)} min",
        _ => "mucho tiempo",
    };

    private static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
}
