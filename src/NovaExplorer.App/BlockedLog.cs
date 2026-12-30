using System.Collections.ObjectModel;
using System.ComponentModel;

namespace NovaExplorer.App;

/// <summary>Peticiones bloqueadas a un dominio, de un tipo, en la página actual de una pestaña.</summary>
public sealed class BlockedEntry(string host, string type) : INotifyPropertyChanged
{
    public string Host { get; } = host;
    public string Type { get; } = type;
    public int Count { get; private set; }
    public string LastUrl { get; private set; } = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Hit(string url)
    {
        Count++;
        LastUrl = url;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}

/// <summary>Lo bloqueado en la página actual. Solo en memoria: se vacía al navegar y nunca se guarda.</summary>
public sealed class BlockedLog
{
    private const int MaxEntries = 300;
    private readonly Dictionary<(string, string), BlockedEntry> _index = [];

    public ObservableCollection<BlockedEntry> Entries { get; } = [];

    public void Add(string url, string type)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return;
        var key = (u.Host, type switch
        {
            "script" => "Script", "image" => "Imagen", "stylesheet" => "Estilo", "font" => "Fuente", "media" => "Audio o vídeo",
            "subdocument" => "Marco", "xhr" => "Datos", "websocket" => "Conexión", "ping" => "Aviso", _ => "Otro",
        });
        if (!_index.TryGetValue(key, out var entry))
        {
            if (_index.Count >= MaxEntries) return;
            Entries.Add(_index[key] = entry = new(key.Item1, key.Item2));
        }
        entry.Hit(url);
    }

    public void Clear() { _index.Clear(); Entries.Clear(); }
}
