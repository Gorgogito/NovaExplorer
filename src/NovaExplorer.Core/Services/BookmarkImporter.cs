using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NovaExplorer.Core.Services;

public sealed record ImportedBookmark(string Title, string Url, string Folder, DateTime? CreatedUtc);

/// <summary>Un perfil de otro navegador con marcadores que se pueden importar.</summary>
public sealed record BookmarkSource(string Name, string Path);

/// <summary>Lee marcadores de navegadores Chromium (Chrome, Edge, Opera…) y archivos HTML exportados por cualquier navegador.</summary>
public static partial class BookmarkImporter
{
    /// <summary>Perfiles con marcadores en este equipo. Solo mira si el archivo existe; no lo abre.</summary>
    public static List<BookmarkSource> Detect(string localAppData, string roamingAppData)
    {
        var found = new List<BookmarkSource>();
        foreach (var (name, dir) in new[]
        {
            ("Google Chrome", Path.Combine(localAppData, "Google", "Chrome", "User Data")),
            ("Microsoft Edge", Path.Combine(localAppData, "Microsoft", "Edge", "User Data")),
            ("Brave", Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data")),
            ("Vivaldi", Path.Combine(localAppData, "Vivaldi", "User Data")),
            ("Opera", Path.Combine(roamingAppData, "Opera Software", "Opera Stable")),
            ("Opera GX", Path.Combine(roamingAppData, "Opera Software", "Opera GX Stable")),
        })
        {
            if (!Directory.Exists(dir)) continue;
            // Opera guarda los marcadores en la propia carpeta (o en Default, según la versión); los demás, uno por perfil.
            var profiles = new[] { dir, Path.Combine(dir, "Default") }.Concat(Directory.EnumerateDirectories(dir, "Profile *").Order())
                .Select(p => Path.Combine(p, "Bookmarks")).Where(File.Exists).ToList();
            found.AddRange(profiles.Select((p, i) => new BookmarkSource(profiles.Count == 1 ? name : $"{name} ({(i == 0 ? "principal" : Path.GetFileName(Path.GetDirectoryName(p)))})", p)));
        }
        return found;
    }

    /// <summary>Lee un archivo de marcadores, aunque el otro navegador esté abierto. Lanza <see cref="FormatException"/> si no lo reconoce.</summary>
    public static List<ImportedBookmark> ReadFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    public static List<ImportedBookmark> Parse(string text)
    {
        var head = text.AsSpan().TrimStart();
        if (head.StartsWith("{")) return ParseChromium(text);
        if (text.Contains("<DL", StringComparison.OrdinalIgnoreCase) && text.Contains("<A ", StringComparison.OrdinalIgnoreCase)) return ParseHtml(text);
        throw new FormatException("El archivo no parece contener marcadores.");
    }

    private static List<ImportedBookmark> ParseChromium(string json)
    {
        var list = new List<ImportedBookmark>();
        void Node(JsonElement n, string folder)
        {
            if (n.ValueKind != JsonValueKind.Object) return;
            var name = n.TryGetProperty("name", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            if (n.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String) { list.Add(new(name, u.GetString()!, folder, Date(n))); return; }
            if (n.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
                foreach (var c in children.EnumerateArray())
                    Node(c, IsFolder(c) ? BookmarkService.Combine(folder, NameOf(c)) : folder);
        }
        static bool IsFolder(JsonElement n) => n.ValueKind == JsonValueKind.Object && n.TryGetProperty("children", out _);
        static string NameOf(JsonElement n) => n.TryGetProperty("name", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 512 });
            if (!doc.RootElement.TryGetProperty("roots", out var roots) || roots.ValueKind != JsonValueKind.Object) throw new FormatException("El archivo no parece contener marcadores.");
            void Root(JsonProperty r)
            {
                if (r.Value.ValueKind != JsonValueKind.Object) return;
                // «Otros marcadores» queda sin carpeta. La papelera de Opera no se importa. Sus demás raíces van dentro de custom_root.
                if (r.Name == "trash") return;
                if (r.Name == "custom_root") foreach (var x in r.Value.EnumerateObject()) Root(x);
                else Node(r.Value, r.Name is "other" or "synced" or "unsorted" or "userRoot" ? "" : BookmarkService.Combine("", NameOf(r.Value)));
            }
            foreach (var r in roots.EnumerateObject()) Root(r);
        }
        catch (JsonException) { throw new FormatException("El archivo de marcadores está dañado."); }
        return list;
    }

    /// <summary>Chromium guarda microsegundos desde 1601.</summary>
    private static DateTime? Date(JsonElement n) =>
        n.TryGetProperty("date_added", out var d) && d.ValueKind == JsonValueKind.String && long.TryParse(d.GetString(), out var us) && us is > 0 and < 100_000_000_000_000_000
            ? new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(us * 10) : null;

    [GeneratedRegex("""<H3[^>]*>(?<folder>.*?)</H3>|<A\s(?<attrs>[^>]*)>(?<title>.*?)</A>|<(?<open>DL)\b|</(?<close>DL)>""", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HtmlToken();

    [GeneratedRegex("""\b(?<name>HREF|ADD_DATE)\s*=\s*"(?<value>[^"]*)""" + "\"", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlAttribute();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    /// <summary>Formato «Netscape», el que exportan todos los navegadores: cada H3 da nombre a la lista DL que le sigue.</summary>
    private static List<ImportedBookmark> ParseHtml(string html)
    {
        static string Text(string s) => WebUtility.HtmlDecode(Tag().Replace(s, "")).Trim();
        var list = new List<ImportedBookmark>();
        var stack = new Stack<string>();
        string current = "", pending = "";
        foreach (Match m in HtmlToken().Matches(html))
        {
            if (m.Groups["folder"].Success) pending = Text(m.Groups["folder"].Value);
            else if (m.Groups["open"].Success) { stack.Push(current); current = BookmarkService.Combine(current, pending); pending = ""; }
            else if (m.Groups["close"].Success) { if (stack.Count > 0) current = stack.Pop(); }
            else
            {
                var a = HtmlAttribute().Matches(m.Groups["attrs"].Value).GroupBy(x => x.Groups["name"].Value.ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First().Groups["value"].Value);
                if (!a.TryGetValue("HREF", out var url)) continue;
                DateTime? date = a.TryGetValue("ADD_DATE", out var t) && long.TryParse(t, out var s) && s is > 0 and < 10_000_000_000 ? DateTimeOffset.FromUnixTimeSeconds(s).UtcDateTime : null;
                list.Add(new(Text(m.Groups["title"].Value), WebUtility.HtmlDecode(url), current, date));
            }
        }
        return list;
    }
}
