using System.Text;

namespace NovaExplorer.Core.Ai;

/// <summary>Tareas de Aria sobre un modelo local: resumir, traducir, explicar y charlar sobre una página.</summary>
public sealed class AriaService(IChatModel chat)
{
    public const string SystemPrompt =
        "Eres Aria, la asistente del navegador NovaExplorer. Responde siempre en español, de forma clara y breve. " +
        "Si se te da el contenido de una página, básate solo en él y di si la respuesta no está ahí.";

    /// <summary>Máximo de caracteres de página que se envían de una vez (un modelo pequeño con 4096 de contexto).</summary>
    public int ChunkChars { get; set; } = 6000;

    /// <summary>Tope de texto que se procesa; el resto se ignora para no tardar minutos.</summary>
    public int MaxChars { get; set; } = 36000;

    public static string Clip(string text, int max) => text.Length <= max ? text : text[..max] + "\n[…texto recortado]";

    /// <summary>Resumen en streaming. Si el texto no cabe, resume por partes y luego resume los resúmenes.</summary>
    public async IAsyncEnumerable<string> SummarizeAsync(string model, string title, string pageText,
        IProgress<string>? progress = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var text = TextChunker.Clean(pageText);
        if (text.Length > MaxChars) text = text[..MaxChars];
        var chunks = TextChunker.Split(text, ChunkChars);
        string material;
        if (chunks.Count <= 1)
        {
            material = text;
        }
        else
        {
            var partial = new List<string>();
            for (var i = 0; i < chunks.Count; i++)
            {
                progress?.Report($"Leyendo la página: parte {i + 1} de {chunks.Count}…");
                var sb = new StringBuilder();
                await foreach (var piece in chat.ChatAsync(model,
                    [ChatMessage.System(SystemPrompt), ChatMessage.User($"Resume en 3 a 5 frases esta parte de la página «{title}»:\n\n{chunks[i]}")], ct))
                    sb.Append(piece);
                partial.Add(sb.ToString().Trim());
            }
            material = string.Join("\n\n", partial);
            progress?.Report("Redactando el resumen final…");
        }

        var prompt = $"Resume la página «{title}» con un párrafo corto y después 3 a 6 puntos clave en viñetas.\n\n{material}";
        await foreach (var piece in chat.ChatAsync(model, [ChatMessage.System(SystemPrompt), ChatMessage.User(prompt)], ct))
            yield return piece;
    }

    public IAsyncEnumerable<string> TranslateAsync(string model, string text, string language, CancellationToken ct = default) =>
        chat.ChatAsync(model, [ChatMessage.System(SystemPrompt),
            ChatMessage.User($"Traduce al {language} el siguiente texto. Devuelve solo la traducción:\n\n{Clip(text, ChunkChars)}")], ct);

    public IAsyncEnumerable<string> ExplainAsync(string model, string text, CancellationToken ct = default) =>
        chat.ChatAsync(model, [ChatMessage.System(SystemPrompt),
            ChatMessage.User($"Explica con palabras sencillas el siguiente texto:\n\n{Clip(text, ChunkChars)}")], ct);

    /// <summary>Conversación; si hay página como contexto se añade (recortada) al mensaje de sistema.</summary>
    public IAsyncEnumerable<string> ChatAsync(string model, IReadOnlyList<ChatMessage> history, string? pageTitle, string? pageText, CancellationToken ct = default)
    {
        var msgs = new List<ChatMessage>();
        var sys = SystemPrompt;
        if (!string.IsNullOrWhiteSpace(pageText))
            sys += $"\n\nPágina abierta: «{pageTitle}»\n\"\"\"\n{Clip(TextChunker.Clean(pageText), ChunkChars)}\n\"\"\"";
        msgs.Add(ChatMessage.System(sys));
        // Se conservan solo los últimos turnos para no desbordar el contexto del modelo.
        msgs.AddRange(history.Count > 8 ? history.Skip(history.Count - 8) : history);
        return chat.ChatAsync(model, msgs, ct);
    }
}
