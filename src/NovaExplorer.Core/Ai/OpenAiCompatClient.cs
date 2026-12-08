using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace NovaExplorer.Core.Ai;

/// <summary>Proveedor de IA en la nube con API compatible con OpenAI (Groq, OpenRouter, Gemini…). Opcional: el texto SÍ sale del equipo.</summary>
public sealed record CloudPreset(string Name, string Url, string DefaultModel, string KeyHelp);

public static class CloudPresets
{
    public static readonly CloudPreset[] All =
    [
        new("Groq", "https://api.groq.com/openai/v1", "llama-3.3-70b-versatile", "console.groq.com → API Keys"),
        new("OpenRouter (modelos :free)", "https://openrouter.ai/api/v1", "meta-llama/llama-3.3-70b-instruct:free", "openrouter.ai → Keys"),
        new("Google Gemini", "https://generativelanguage.googleapis.com/v1beta/openai", "gemini-2.0-flash", "aistudio.google.com → Get API key"),
    ];
}

public sealed class OpenAiCompatClient(HttpClient http, string baseUrl, string apiKey) : IChatModel
{
    private Uri Url(string path) => new(baseUrl.TrimEnd('/') + path);

    private HttpRequestMessage Req(HttpMethod m, string path)
    {
        var r = new HttpRequestMessage(m, Url(path));
        r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        return r;
    }

    /// <summary>Modelos del proveedor. En OpenRouter solo los gratuitos (":free"), para respetar que no haya costes.</summary>
    public async Task<List<string>> ListModelsAsync(CancellationToken ct = default)
    {
        using var req = Req(HttpMethod.Get, "/models");
        using var r = await http.SendAsync(req, ct);
        if (!r.IsSuccessStatusCode) throw new HttpRequestException(await Describe(r, ct));
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        var list = new List<string>();
        if (doc.RootElement.TryGetProperty("data", out var data))
            foreach (var m in data.EnumerateArray())
                if (m.TryGetProperty("id", out var id) && id.GetString() is { } s) list.Add(s.StartsWith("models/") ? s[7..] : s);
        if (baseUrl.Contains("openrouter.ai", StringComparison.OrdinalIgnoreCase)) list = list.Where(x => x.EndsWith(":free")).ToList();
        list.RemoveAll(x => x.Contains("embed", StringComparison.OrdinalIgnoreCase) || x.Contains("whisper", StringComparison.OrdinalIgnoreCase) || x.Contains("tts", StringComparison.OrdinalIgnoreCase));
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    public async IAsyncEnumerable<string> ChatAsync(string model, IReadOnlyList<ChatMessage> messages, [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var req = Req(HttpMethod.Post, "/chat/completions");
        req.Content = JsonContent.Create(new { model, stream = true, messages = messages.Select(m => new { role = m.Role, content = m.Content }) });
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException(await Describe(resp, ct));
        using var reader = new StreamReader(await resp.Content.ReadAsStreamAsync(ct));
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (!line.StartsWith("data:")) continue;
            var payload = line[5..].Trim();
            if (payload.Length == 0) continue;
            if (payload == "[DONE]") yield break;
            string? piece = null;
            using (var doc = JsonDocument.Parse(payload))
            {
                var root = doc.RootElement;
                if (root.TryGetProperty("error", out var e)) throw new HttpRequestException(e.TryGetProperty("message", out var em) ? em.GetString() : e.ToString());
                if (root.TryGetProperty("choices", out var ch) && ch.GetArrayLength() > 0
                    && ch[0].TryGetProperty("delta", out var d) && d.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String)
                    piece = c.GetString();
            }
            if (!string.IsNullOrEmpty(piece)) yield return piece;
        }
    }

    private static async Task<string> Describe(HttpResponseMessage r, CancellationToken ct)
    {
        var body = await r.Content.ReadAsStringAsync(ct);
        var hint = (int)r.StatusCode switch
        {
            401 or 403 => "clave de API rechazada",
            429 => "límite de uso gratuito alcanzado; espera un poco",
            404 => "modelo o dirección no encontrados",
            _ => "error del proveedor",
        };
        return $"{hint} ({(int)r.StatusCode}): {(body.Length <= 200 ? body : body[..200] + "…")}";
    }
}
