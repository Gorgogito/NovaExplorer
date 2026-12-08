using NovaExplorer.Core.AdBlock;

namespace NovaExplorer.Tests;

public class ScriptletAliasTests
{
    // Cada nombre y alias que usan las listas (uBO) debe producir un script, y las comillas/barras de los argumentos no lo rompen.
    [Theory]
    [InlineData("nowoif")] [InlineData("no-window-open-if")] [InlineData("nostif")] [InlineData("nosiif")] [InlineData("aeld")]
    [InlineData("rmnt")] [InlineData("rpnt")] [InlineData("trusted-rpnt")] [InlineData("nano-stb")] [InlineData("nano-sib")]
    [InlineData("no-fetch-if")] [InlineData("no-xhr-if")] [InlineData("json-prune-fetch-response")] [InlineData("json-prune-xhr-response")]
    [InlineData("trusted-replace-xhr-response")] [InlineData("trusted-rpfr")] [InlineData("trusted-click-element")] [InlineData("trusted-set-cookie")]
    [InlineData("set-cookie")] [InlineData("remove-cookie")] [InlineData("cookie-remover")] [InlineData("ra")] [InlineData("rc")] [InlineData("aost")]
    [InlineData("noeval-if")] [InlineData("href-sanitizer")] [InlineData("nowebrtc")] [InlineData("trusted-set")]
    [InlineData("trusted-set-local-storage-item")] [InlineData("set-local-storage-item")]
    public void EveryListedScriptletAlias_Resolves(string name)
    {
        using var e = AdBlockEngine.Create($"example.com##+js({name}, it's, \"q\", a\\,b)\n");
        e.SetResources(NovaScriptlets.Merge(null));
        var script = e.Cosmetic("https://example.com/").Script;
        Assert.False(string.IsNullOrWhiteSpace(script), $"{name} no genera script");
    }

    [Fact]
    public void YouTubeStyleArguments_ArriveIntact()
    {
        var rule = "example.com##+js(trusted-rpfr, '\"adPlacements\"', '\"no_ads\"', player?)\n";
        using var e = AdBlockEngine.Create(rule);
        e.SetResources(NovaScriptlets.Merge(null));
        var script = e.Cosmetic("https://example.com/").Script;
        Assert.Contains("pat=\"\\\"adPlacements\\\"\"", script);
        Assert.Contains("pm=\"player?\"", script);
    }

    [Fact]
    public void ArgumentWithApostrophe_DoesNotBreakTemplate()
    {
        using var e = AdBlockEngine.Create("example.com##+js(json-prune, it's.a b)\n");
        e.SetResources(NovaScriptlets.Merge(null));
        Assert.Contains("prune=\"it's.a b\"", e.Cosmetic("https://example.com/").Script);
    }

    [Fact]
    public void Catalog_IsLargeAndHelpersHavePlaceholderFreeCommon()
    {
        Assert.True(NovaScriptlets.All.Count >= 30);
        Assert.All(NovaScriptlets.All, d => Assert.EndsWith(".js", d.Name));
        var common = typeof(NovaScriptlets).Assembly.GetManifestResourceStream("NovaExplorer.Core.AdBlock.Scriptlets._common.js")!;
        using var r = new StreamReader(common);
        Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex(@"\{\{[0-9]+\}\}"), r.ReadToEnd());
    }
}
