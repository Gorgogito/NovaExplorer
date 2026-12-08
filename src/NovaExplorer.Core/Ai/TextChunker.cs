using System.Text;
using System.Text.RegularExpressions;

namespace NovaExplorer.Core.Ai;

public static partial class TextChunker
{
    [GeneratedRegex(@"[ \t\u00A0]+")] private static partial Regex Spaces();
    [GeneratedRegex(@"\n{3,}")] private static partial Regex BlankLines();

    /// <summary>Normaliza el texto de una página: espacios y líneas en blanco repetidos.</summary>
    public static string Clean(string text) =>
        BlankLines().Replace(Spaces().Replace(text.Replace("\r", ""), " "), "\n\n").Trim();

    /// <summary>Parte el texto en trozos de como mucho <paramref name="max"/> caracteres, cortando en párrafos o frases.</summary>
    public static List<string> Split(string text, int max)
    {
        var chunks = new List<string>();
        var cur = new StringBuilder();
        void Flush() { if (cur.Length > 0) { chunks.Add(cur.ToString().Trim()); cur.Clear(); } }

        foreach (var para in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var piece in Pieces(para, max))
            {
                if (cur.Length + piece.Length + 1 > max) Flush();
                cur.Append(piece).Append('\n');
            }
        }
        Flush();
        return chunks;
    }

    private static IEnumerable<string> Pieces(string para, int max)
    {
        if (para.Length <= max) { yield return para; yield break; }
        var rest = para;
        while (rest.Length > max)
        {
            var cut = rest.LastIndexOfAny(['.', '!', '?', ';'], max - 1, max / 2);   // preferir frase completa
            if (cut < 0) cut = rest.LastIndexOf(' ', max - 1);
            if (cut <= 0) cut = max - 1;
            yield return rest[..(cut + 1)].Trim();
            rest = rest[(cut + 1)..].TrimStart();
        }
        if (rest.Length > 0) yield return rest;
    }
}
