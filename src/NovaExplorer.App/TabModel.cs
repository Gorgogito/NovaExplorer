using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace NovaExplorer.App;

public sealed class TabModel : INotifyPropertyChanged
{
    private string _title = "Nueva pestaña";
    private string _url = "";
    private ImageSource? _favicon;
    private bool _isLoading;
    private int _blockedCount;
    private long? _groupId;
    private Brush _groupBrush = Brushes.Transparent;
    private bool _pinned;
    private bool _suspended;

    /// <summary>WebView2 de la pestaña; null mientras está descartada (sin consumir memoria) hasta que se selecciona.</summary>
    public WebView2? View { get; set; }
    public CoreWebView2? Core => View?.CoreWebView2;
    public bool IsDiscarded => View is null;
    public Task? Creation { get; set; }
    /// <summary>Pestaña que abrió esta como ventana emergente (window.open o enlace), si la hubo.</summary>
    public TabModel? Opener { get; set; }
    /// <summary>La página conserva su conexión (window.opener) con la que la abrió: ninguna de las dos se suspende ni descarta.</summary>
    public bool LinkedToOpener { get; set; }
    /// <summary>Se cayó su proceso mientras estaba a la vista: muestra el aviso hasta que se recargue.</summary>
    public bool Crashed { get; set; }
    /// <summary>El usuario está eligiendo un elemento que ocultar en esta pestaña.</summary>
    public bool Picking { get; set; }
    public BlockedLog Blocked { get; } = new();
    public bool IsNewTab { get; set; }
    public TabGuard Guard { get; set; } = new();
    public long WorkspaceId { get; set; }
    public DateTime LastActive { get; set; } = DateTime.UtcNow;

    public int BlockedCount { get => _blockedCount; set => Set(ref _blockedCount, value); }
    public string Title { get => _title; set => Set(ref _title, value); }
    public string Url { get => _url; set => Set(ref _url, value); }
    public ImageSource? Favicon { get => _favicon; set => Set(ref _favicon, value); }
    public bool IsLoading { get => _isLoading; set => Set(ref _isLoading, value); }
    public bool Pinned { get => _pinned; set => Set(ref _pinned, value); }
    public bool IsSuspended { get => _suspended; set => Set(ref _suspended, value); }
    public long? GroupId { get => _groupId; set => Set(ref _groupId, value); }
    public Brush GroupBrush { get => _groupBrush; set => Set(ref _groupBrush, value); }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>Grupo de pestañas ("isla"): se muestra como una etiqueta de color que se puede plegar.</summary>
public sealed class GroupModel : INotifyPropertyChanged
{
    private string _name = "";
    private bool _collapsed;
    private Brush _brush = Brushes.Gray;
    private string _color = "#7C6CFF";
    private int _count;

    public long Id { get; init; }
    public long WorkspaceId { get; init; }
    public string Name { get => _name; set => Set(ref _name, value); }
    public bool Collapsed { get => _collapsed; set => Set(ref _collapsed, value); }
    public int Count { get => _count; set { Set(ref _count, value); OnChanged(nameof(Label)); } }
    public string Color
    {
        get => _color;
        set
        {
            if (!Set(ref _color, value)) return;
            Brush = (Brush)new BrushConverter().ConvertFromString(value)!;
        }
    }
    public Brush Brush { get => _brush; private set => Set(ref _brush, value); }
    public string Label => $"{Name} · {Count}";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnChanged(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnChanged(name!);
        if (name == nameof(Name)) OnChanged(nameof(Label));
        return true;
    }
}
