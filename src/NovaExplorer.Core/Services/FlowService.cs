using System.Text.Json;
using NovaExplorer.Core.Data;

namespace NovaExplorer.Core.Services;

public sealed record FlowItem(string Id, string Url, string Title, string From, DateTime SentUtc);

/// <summary>
/// «Flow»: enviar una pestaña a tus otros dispositivos. Usa la misma carpeta y contraseña que la sincronización; cada dispositivo
/// escribe solo su archivo cifrado (<c>flow-&lt;id&gt;.nflow</c>) con lo que ha enviado y lee los de los demás.
/// </summary>
public sealed class FlowService(SettingsService settings, SyncService sync)
{
    public const string FileExtension = ".nflow";
    private const int MaxItems = 50;
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(14);

    public string DeviceName
    {
        get => settings.Get("device_name") is { Length: > 0 } n ? n : Environment.MachineName;
        set => settings.Set("device_name", value);
    }

    private string OwnFile(string folder) => Path.Combine(folder, $"flow-{sync.DeviceId}{FileExtension}");

    private static List<FlowItem> Read(string file, string pass)
    {
        var plain = SyncCrypto.Decrypt(File.ReadAllBytes(file), pass);
        return JsonSerializer.Deserialize<List<FlowItem>>(plain) ?? [];
    }

    public void Send(string folder, string pass, string url, string title)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
            throw new ArgumentException("Solo se pueden enviar páginas http o https.");
        var own = OwnFile(folder);
        var items = new List<FlowItem>();
        if (File.Exists(own)) try { items = Read(own, pass); } catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException) { throw new SyncPasswordException("La contraseña no coincide con la de los archivos existentes."); }
        items.RemoveAll(i => DateTime.UtcNow - i.SentUtc > MaxAge);
        items.Add(new FlowItem(Guid.NewGuid().ToString("N"), url, string.IsNullOrWhiteSpace(title) ? url : title, DeviceName, DateTime.UtcNow));
        if (items.Count > MaxItems) items = items[^MaxItems..];
        var tmp = own + ".tmp";
        File.WriteAllBytes(tmp, SyncCrypto.Encrypt(JsonSerializer.SerializeToUtf8Bytes(items), pass));
        File.Move(tmp, own, overwrite: true);
    }

    /// <summary>Pestañas enviadas por otros dispositivos que aún no se han abierto ni descartado (las más recientes primero).</summary>
    public List<FlowItem> Inbox(string folder, string pass)
    {
        var seen = Seen();
        var own = OwnFile(folder);
        var list = new List<FlowItem>();
        foreach (var f in Directory.EnumerateFiles(folder, "flow-*" + FileExtension))
        {
            if (string.Equals(f, own, StringComparison.OrdinalIgnoreCase)) continue;
            try { list.AddRange(Read(f, pass)); }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException or IOException) { }
        }
        return list.Where(i => !seen.Contains(i.Id) && DateTime.UtcNow - i.SentUtc <= MaxAge).OrderByDescending(i => i.SentUtc).ToList();
    }

    private HashSet<string> Seen()
    {
        try { return JsonSerializer.Deserialize<List<string>>(settings.Get("flow_seen") ?? "[]")?.ToHashSet() ?? []; }
        catch (JsonException) { return []; }
    }

    public void Dismiss(IEnumerable<string> ids)
    {
        var all = Seen().Concat(ids).Distinct().TakeLast(500).ToList();
        settings.Set("flow_seen", JsonSerializer.Serialize(all));
    }
}
