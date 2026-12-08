using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace NovaExplorer.Core.Ai;

public sealed record ChatMessage(string Role, string Content)
{
    public static ChatMessage System(string t) => new("system", t);
    public static ChatMessage User(string t) => new("user", t);
    public static ChatMessage Assistant(string t) => new("assistant", t);
}

/// <summary>Modelo de chat que devuelve la respuesta por fragmentos.</summary>
public interface IChatModel
{
    IAsyncEnumerable<string> ChatAsync(string model, IReadOnlyList<ChatMessage> messages, CancellationToken ct = default);
}

/// <summary>Cliente mínimo de la API local de Ollama (http://localhost:11434). Nada sale del equipo.</summary>
public sealed class OllamaClient(HttpClient http, string baseUrl = OllamaClient.DefaultUrl) : IChatModel
{
    public const string DefaultUrl = "http://localhost:11434";

    /// <summary>Contexto pequeño: limita la memoria que usa el modelo (importante con 4 GB de VRAM).</summary>
    public int NumCtx { get; set; } = 4096;

    /// <summary>Tiempo que Ollama mantiene el modelo cargado tras responder.</summary>
    public string KeepAlive { get; set; } = "2m";

    private Uri Url(string path) => new(baseUrl.TrimEnd('/') + path);

    public async Task<bool> IsRunningAsync(CancellationToken ct = default)
    {
        try
        {
            using var r = await http.GetAsync(Url("/api/version"), ct);
            return r.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return false; }
    }

    /// <summary>Modelos instalados. Se excluyen los de solo-embeddings.</summary>
    public async Task<List<string>> ListModelsAsync(CancellationToken ct = default)
    {
        using var r = await http.GetAsync(Url("/api/tags"), ct);
        r.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        var list = new List<string>();
        if (doc.RootElement.TryGetProperty("models", out var models))
            foreach (var m in models.EnumerateArray())
                if (m.TryGetProperty("name", out var n) && n.GetString() is { } name && !name.Contains("embed", StringComparison.OrdinalIgnoreCase))
                    list.Add(name);
        return list;
    }

    public async IAsyncEnumerable<string> ChatAsync(string model, IReadOnlyList<ChatMessage> messages,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var body = new
        {
            model,
            stream = true,
            keep_alive = KeepAlive,
            options = new { num_ctx = NumCtx },
            messages = messages.Select(m => new { role = m.Role, content = m.Content }),
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, Url("/api/chat")) { Content = JsonContent.Create(body) };
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"Ollama respondió {(int)resp.StatusCode}: {Truncate(err, 200)}");
        }
        using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.Length == 0) continue;
            string? piece = null;
            bool done = false;
            using (var doc = JsonDocument.Parse(line))
            {
                var root = doc.RootElement;
                if (root.TryGetProperty("error", out var e)) throw new HttpRequestException(e.GetString());
                if (root.TryGetProperty("message", out var m) && m.TryGetProperty("content", out var c)) piece = c.GetString();
                if (root.TryGetProperty("done", out var d)) done = d.GetBoolean();
            }
            if (!string.IsNullOrEmpty(piece)) yield return piece;
            if (done) yield break;
        }
    }

    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n] + "…";
}
