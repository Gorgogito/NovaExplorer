using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;

namespace NovaExplorer.Core.AdBlock;

/// <summary>
/// Scriptlets propios, compatibles en nombre y argumentos con los de uBlock Origin (`##+js(nombre, arg1, arg2…)`).
/// uBlock Origin dejó de publicar sus scriptlets en un formato que el motor pueda ensamblar, por lo que se reimplementan
/// aquí. Cada uno es un archivo JavaScript embebido en <c>AdBlock/Scriptlets</c>; la primera línea puede declarar alias
/// (<c>// aliases: a, b</c>) y <c>/*COMMON*/</c> se sustituye por <c>_common.js</c> (ayudas compartidas).
/// </summary>
public static class NovaScriptlets
{
    // El motor entrega los argumentos sin las comillas externas y con " y \ escapados para cadenas con comillas dobles;
    // por eso las plantillas usan "{{n}}". Solo sustituye la PRIMERA aparición de cada {{n}}: las plantillas declaran sus
    // variables al principio y conservan el marcador literal en las comprobaciones de "argumento ausente".
    public sealed record Def(string Name, string[] Aliases, string Body);

    private static readonly Lazy<Def[]> Loaded = new(Load);

    public static IReadOnlyList<Def> All => Loaded.Value;

    private static Def[] Load()
    {
        var asm = typeof(NovaScriptlets).Assembly;
        const string prefix = "NovaExplorer.Core.AdBlock.Scriptlets.";
        string Read(string res)
        {
            using var s = asm.GetManifestResourceStream(res)!;
            using var r = new StreamReader(s, Encoding.UTF8);
            return r.ReadToEnd();
        }

        var common = Read(prefix + "_common.js");
        var list = new List<Def>();
        foreach (var res in asm.GetManifestResourceNames().Where(n => n.StartsWith(prefix) && n.EndsWith(".js")).OrderBy(n => n))
        {
            var file = res[prefix.Length..];
            if (file == "_common.js") continue;
            var body = Read(res);
            var aliases = new List<string>();
            var first = body.Split('\n', 2)[0].Trim();
            if (first.StartsWith("// aliases:"))
                foreach (var a in first["// aliases:".Length..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    aliases.Add(a + ".js");
            list.Add(new Def(file, [.. aliases], body.Replace("/*COMMON*/", common)));
        }
        return [.. list];
    }

    /// <summary>Une los recursos de Brave (JSON) con los scriptlets propios y devuelve el JSON para el motor.</summary>
    public static string Merge(string? braveResourcesJson)
    {
        var arr = new JsonArray();
        if (!string.IsNullOrWhiteSpace(braveResourcesJson) && JsonNode.Parse(braveResourcesJson) is JsonArray existing)
            foreach (var n in existing.ToList()) { existing.Remove(n); arr.Add(n); }

        // Los propios tienen prioridad: se quitan los recursos de Brave con el mismo nombre o alias.
        var taken = All.SelectMany(d => d.Aliases.Append(d.Name)).ToHashSet();
        foreach (var n in arr.ToList())
        {
            var name = n?["name"]?.GetValue<string>();
            var aliases = n?["aliases"] is JsonArray al ? al.Select(a => a?.GetValue<string>()) : [];
            if ((name is not null && taken.Contains(name)) || aliases.Any(a => a is not null && taken.Contains(a))) arr.Remove(n);
        }

        foreach (var d in All)
        {
            arr.Add(new JsonObject
            {
                ["name"] = d.Name,
                ["aliases"] = new JsonArray(d.Aliases.Select(a => (JsonNode)JsonValue.Create(a)!).ToArray()),
                ["kind"] = "template",
                ["content"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(d.Body)),
            });
        }
        return arr.ToJsonString();
    }
}
