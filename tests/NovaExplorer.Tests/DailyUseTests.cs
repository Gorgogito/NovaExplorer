using NovaExplorer.Core.Data;
using NovaExplorer.Core.Services;

namespace NovaExplorer.Tests;

public class SuggestionTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "novasug-" + Guid.NewGuid().ToString("N") + ".db");
    private readonly NovaDatabase _db;
    private readonly SuggestionService _s;
    private readonly HistoryService _h;
    public SuggestionTests() { _db = new(_path); _s = new(_db); _h = new(_db); }
    public void Dispose() { foreach (var f in new[] { "", "-wal", "-shm" }) try { File.Delete(_path + f); } catch { } }

    [Fact]
    public void SiteStart_AndFrequency_RankFirst()
    {
        _h.Add("Artículo sobre github", "https://blog.test/github");
        _h.Add("Inicio", "https://github.com/");
        for (var i = 0; i < 5; i++) _h.Add("Mis repos", "https://github.com/repos");
        var r = _s.Find("git", []);
        Assert.Equal(["https://github.com/repos", "https://github.com/", "https://blog.test/github"], r.Select(x => x.Url));
    }

    [Fact]
    public void SamePage_AppearsOnce_AsTabThenBookmark()
    {
        _h.Add("Nova", "https://nova.test/"); _h.Add("Nova", "https://nova.test/");
        new BookmarkService(_db).Add("Nova", "https://nova.test/");
        Assert.Equal(SuggestionKind.Bookmark, _s.Find("nova", []).Single().Kind);
        Assert.Equal(SuggestionKind.Tab, _s.Find("nova", [new(SuggestionKind.Tab, "Nova", "https://www.nova.test")]).Single().Kind);
    }

    [Fact]
    public void AllWordsRequired_WildcardsAreLiteral_AndLimit()
    {
        for (var i = 0; i < 20; i++) _h.Add($"Receta de pan {i}", $"https://pan.test/{i}");
        Assert.Equal(7, _s.Find("pan receta", []).Count);
        Assert.Empty(_s.Find("pan coche", []));
        Assert.Empty(_s.Find("%", []));
        Assert.Empty(_s.Find("  ", []));
    }
}

public class TabDropTests
{
    // P = fijada; a/b = grupos; - = suelta
    private static (int, string) Drop(string tabs, int from, int slot)
    {
        var (i, g) = TabDrop.Resolve([.. tabs.Select(c => (c == 'P', c is 'a' or 'b' ? (long?)c : null))], from, slot);
        return (i, g is { } v ? ((char)v).ToString() : "");
    }

    [Theory]
    [InlineData("---", 0, 3, 2, "")]     // al final
    [InlineData("---", 2, 0, 0, "")]     // al principio
    [InlineData("---", 1, 1, 1, "")]     // en su sitio, por ambos lados
    [InlineData("---", 1, 2, 1, "")]
    [InlineData("-aa", 0, 2, 1, "a")]    // entre dos del grupo: entra
    [InlineData("aa-", 0, 3, 2, "")]     // lejos de su grupo: sale
    [InlineData("aa-", 0, 2, 1, "a")]    // junto a su grupo: se queda
    [InlineData("aabb-", 4, 2, 2, "")]   // entre dos grupos distintos: suelta
    [InlineData("PP--", 3, 0, 2, "")]    // una normal no entra entre las fijadas
    [InlineData("PP--", 0, 4, 1, "")]    // una fijada no sale de las fijadas
    public void Resolve(string tabs, int from, int slot, int index, string group) => Assert.Equal((index, group), Drop(tabs, from, slot));
}

public class SettingsHelpersTests
{
    [Theory]
    [InlineData("https://x.test/?q=%s", "https://x.test/?q={0}")]
    [InlineData(" https://x.test/{0} ", "https://x.test/{0}")]
    [InlineData("https://x.test/", null)]
    [InlineData("javascript:alert({0})", null)]
    [InlineData("", null)]
    public void SearchTemplate_IsValidated(string input, string? expected) => Assert.Equal(expected, SearchEngines.Normalize(input));

    [Theory]
    [InlineData("gatos", true)]
    [InlineData("a.b c", true)]
    [InlineData("example.com", false)]
    [InlineData("localhost:3000", false)]
    [InlineData("about:blank", false)]
    public void IsSearch(string input, bool expected) => Assert.Equal(expected, UrlResolver.IsSearch(input));

    [Fact]
    public void Search_WithBracesInTemplate_DoesNotFail() =>
        Assert.Equal("https://x.test/?f={1}&q=a%20b", UrlResolver.Resolve("a b", "https://x.test/?f={1}&q={0}"));

    [Fact]
    public void Placement_RoundTrips_AndRejectsGarbage()
    {
        var p = new WindowPlacement(-1200.5, 10, 900, 700, true);
        Assert.Equal(p, WindowPlacement.Parse(p.ToString()));
        foreach (var bad in new[] { null, "", "1;2;3", "a;b;c;d;0", "0;0;-5;10;0", "NaN;0;5;5;0" }) Assert.Null(WindowPlacement.Parse(bad));
    }

    [Fact]
    public void Placement_OnDisconnectedMonitor_IsNotReachable()
    {
        Assert.True(new WindowPlacement(-1200, 10, 900, 700, false).IsReachable(-1920, 0, 3840, 1080));
        Assert.False(new WindowPlacement(-1200, 10, 900, 700, false).IsReachable(0, 0, 1920, 1080));
        Assert.False(new WindowPlacement(10, 2000, 900, 700, false).IsReachable(0, 0, 1920, 1080));
    }
}
