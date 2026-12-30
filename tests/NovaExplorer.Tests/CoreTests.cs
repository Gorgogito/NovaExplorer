using NovaExplorer.Core.AdBlock;
using NovaExplorer.Core.Data;
using NovaExplorer.Core.Services;

namespace NovaExplorer.Tests;

public class UrlResolverTests
{
    [Fact]
    public void FromCommandLine_ExistingFile_BecomesFileUri()
    {
        var path = Path.Combine(Path.GetTempPath(), "nova prueba " + Guid.NewGuid().ToString("N") + ".html");
        File.WriteAllText(path, "");
        try
        {
            var uri = UrlResolver.FromCommandLine(path)!;
            Assert.StartsWith("file:///", uri);
            Assert.Equal(uri, UrlResolver.Resolve(uri, S));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://example.com/?a=1&b=2")]
    public void FromCommandLine_Other_Unchanged(string? arg) => Assert.Equal(arg, UrlResolver.FromCommandLine(arg));

    private const string S = "https://s.test/?q={0}";

    [Theory]
    [InlineData("https://example.com/a", "https://example.com/a")]
    [InlineData("example.com", "https://example.com")]
    [InlineData("sub.example.com/path?x=1", "https://sub.example.com/path?x=1")]
    [InlineData("localhost:5000", "http://localhost:5000")]
    [InlineData("127.0.0.1:8080", "http://127.0.0.1:8080")]
    [InlineData("192.168.1.1", "http://192.168.1.1")]
    [InlineData("[::1]:8080/x", "http://[::1]:8080/x")]
    [InlineData("nas.local", "http://nas.local")]
    [InlineData("https://localhost:5000", "https://localhost:5000")]
    [InlineData("about:blank", "about:blank")]
    [InlineData("hola mundo", "https://s.test/?q=hola%20mundo")]
    [InlineData("gatos", "https://s.test/?q=gatos")]
    [InlineData("a.b c", "https://s.test/?q=a.b%20c")]
    public void Resolve(string input, string expected) => Assert.Equal(expected, UrlResolver.Resolve(input, S));

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void Resolve_Empty_ReturnsNull(string? input) => Assert.Null(UrlResolver.Resolve(input, S));

    [Fact]
    public void Resolve_JavascriptScheme_IsTreatedAsSearch() =>
        Assert.StartsWith("https://s.test/", UrlResolver.Resolve("javascript:alert(1)", S));
}

public class ServiceTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"nova-{Guid.NewGuid():N}.db");
    private readonly NovaDatabase _db;

    public ServiceTests() => _db = new NovaDatabase(_path);

    public void Dispose()
    {
        foreach (var f in Directory.GetFiles(Path.GetDirectoryName(_path)!, Path.GetFileName(_path) + "*"))
            try { File.Delete(f); } catch { }
    }

    [Fact]
    public void Bookmarks_Toggle_AddsAndRemoves()
    {
        var b = new BookmarkService(_db);
        Assert.True(b.Toggle("Ej", "https://e.com"));
        Assert.True(b.Exists("https://e.com"));
        Assert.Single(b.Search("ej"));
        Assert.False(b.Toggle("Ej", "https://e.com"));
        Assert.Empty(b.Search());
    }

    [Fact]
    public void History_AddSearchClear()
    {
        var h = new HistoryService(_db);
        h.Add("Uno", "https://uno.com");
        h.Add("Dos", "https://dos.com");
        Assert.Equal(2, h.Search().Count);
        Assert.Single(h.Search("dos"));
        h.ClearSince(null);
        Assert.Empty(h.Search());
    }

    [Fact]
    public void Search_TreatsLikeWildcardsLiterallyEnough_NoSqlInjection()
    {
        var b = new BookmarkService(_db);
        b.Add("x", "https://x.com");
        Assert.Empty(b.Search("'; DROP TABLE bookmarks;--"));
        Assert.Single(b.Search());
    }

    [Fact]
    public void SpeedDial_SeedsOnce_AndRespectsRemoval()
    {
        var s = new SettingsService(_db);
        var d = new SpeedDialService(_db, s);
        var all = d.GetAll();
        Assert.NotEmpty(all);
        foreach (var i in all) d.Remove(i.Url);
        var d2 = new SpeedDialService(_db, s);
        Assert.Empty(d2.GetAll());
    }

    [Fact]
    public void Settings_RoundTrip()
    {
        var s = new SettingsService(_db);
        Assert.True(s.DarkTheme);
        s.DarkTheme = false;
        Assert.False(s.DarkTheme);
    }

    [Fact]
    public void ThemeId_DefaultsFromLegacySetting_AndEmojiStyleIsValidated()
    {
        var s = new SettingsService(_db);
        Assert.Equal("nova-dark", s.ThemeId);
        s.DarkTheme = false;
        Assert.Equal("nova-light", s.ThemeId);          // ajuste antiguo claro/oscuro
        s.ThemeId = "ocean";
        Assert.Equal("ocean", s.ThemeId);
        Assert.Equal("windows", s.EmojiStyle);
        s.EmojiStyle = "noto";
        Assert.Equal("noto", s.EmojiStyle);
        s.EmojiStyle = "otra-cosa";
        Assert.Equal("windows", s.EmojiStyle);
        Assert.Equal("", s.Wallpaper);
    }
}

public class UrlCleanerTests
{
    [Theory]
    [InlineData("https://a.com/p?utm_source=x&id=5&fbclid=abc#top", "https://a.com/p?id=5#top")]
    [InlineData("https://a.com/p?utm_source=x&gclid=1", "https://a.com/p")]
    [InlineData("https://a.com/p?id=5&q=hola%20mundo", "https://a.com/p?id=5&q=hola%20mundo")]
    [InlineData("https://a.com/p", "https://a.com/p")]
    [InlineData("https://a.com/p?UTM_Campaign=z&b=2", "https://a.com/p?b=2")]
    [InlineData("about:blank?utm_source=x", "about:blank?utm_source=x")]
    public void StripTracking(string input, string expected) => Assert.Equal(expected, UrlCleaner.StripTracking(input));

    [Theory]
    [InlineData("http://example.com/a?b=1", true, "https://example.com/a?b=1")]
    [InlineData("http://localhost:3000/", false, "http://localhost:3000/")]
    [InlineData("http://192.168.1.10/", false, "http://192.168.1.10/")]
    [InlineData("http://router/", false, "http://router/")]
    [InlineData("http://example.com:8080/", false, "http://example.com:8080/")]
    [InlineData("https://example.com/", false, "https://example.com/")]
    [InlineData("http://printer.local/", false, "http://printer.local/")]
    public void Upgrade(string input, bool upgraded, string expected)
    {
        Assert.Equal(upgraded, UrlCleaner.TryUpgradeToHttps(input, out var r));
        Assert.Equal(expected, r);
    }
}

public class AdBlockEngineTests
{
    private const string Rules = """
        ||ads.example.com^
        ||tracker.net^$third-party
        @@||ads.example.com/ok^
        ||cdn.net/ad.js$redirect=noopjs
        example.org##.banner
        ##.sponsored-box
        ||x.com^$removeparam=ref
        """;

    [Fact]
    public void Check_BlocksAndAllows()
    {
        using var e = AdBlockEngine.Create(Rules);
        Assert.True(e.Check("https://ads.example.com/a.js", "https://site.com/", "script").Blocked);
        Assert.False(e.Check("https://ads.example.com/ok/a.js", "https://site.com/", "script").Blocked);
        Assert.True(e.Check("https://tracker.net/p.gif", "https://site.com/", "image").Blocked);
        Assert.False(e.Check("https://tracker.net/p.gif", "https://tracker.net/", "image").Blocked);
        Assert.False(e.Check("https://good.com/a.js", "https://site.com/", "script").Blocked);
    }

    [Fact]
    public void Check_UnicodeAndGarbageUrls_DoNotThrow()
    {
        using var e = AdBlockEngine.Create(Rules);
        Assert.False(e.Check("https://münchen.de/ä?q=日本", "https://site.com/", "script").Blocked);
        Assert.False(e.Check("not a url", "also not", "script").Blocked);
        Assert.False(e.Check("https://a.com/", "https://b.com/", "tipo-raro").Blocked);
    }

    [Fact]
    public void Cosmetic_ReturnsHostSpecificSelectors()
    {
        using var e = AdBlockEngine.Create(Rules);
        Assert.Contains(".banner", e.Cosmetic("https://example.org/x").Hide);
        Assert.DoesNotContain(".banner", e.Cosmetic("https://other.com/x").Hide);
    }

    [Fact]
    public void GenericSelectors_MatchClassesSeenInPage()
    {
        using var e = AdBlockEngine.Create(Rules);
        var sel = e.GenericSelectors(["sponsored-box", "nada"], [], []);
        Assert.Contains(".sponsored-box", sel);
        Assert.Empty(e.GenericSelectors(["nada"], [], []));
        Assert.Empty(e.GenericSelectors(["sponsored-box"], [], [".sponsored-box"]));
    }

    [Fact]
    public void Serialize_Roundtrip_PreservesBehavior_AndBadCacheIsRejected()
    {
        using var e = AdBlockEngine.Create(Rules);
        var bytes = e.Serialize();
        Assert.NotNull(bytes);
        using var e2 = AdBlockEngine.TryLoad(bytes!);
        Assert.NotNull(e2);
        Assert.True(e2!.Check("https://ads.example.com/a.js", "https://site.com/", "script").Blocked);
        Assert.Null(AdBlockEngine.TryLoad([1, 2, 3, 4]));
        Assert.Null(AdBlockEngine.TryLoad([]));
    }

    [Fact]
    public void Dispose_ThenUse_IsSafe()
    {
        var e = AdBlockEngine.Create(Rules);
        e.Dispose();
        Assert.False(e.Check("https://ads.example.com/a.js", "https://site.com/", "script").Blocked);
        Assert.Equal(CosmeticResources.Empty, e.Cosmetic("https://example.org/"));
    }

    [Fact]
    public void SetResources_InvalidJson_ReturnsMinusOne()
    {
        using var e = AdBlockEngine.Create(Rules);
        Assert.Equal(-1, e.SetResources("esto no es json"));
        Assert.Equal(0, e.SetResources("[]"));
    }
}

public class AdBlockServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nova-ab-" + Guid.NewGuid().ToString("N"));
    private readonly NovaDatabase _db;

    public AdBlockServiceTests() { Directory.CreateDirectory(_dir); _db = new NovaDatabase(Path.Combine(_dir, "t.db")); }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Allowlist_MatchesParentDomains_NotTlds()
    {
        using var s = new AdBlockService(_db, new SettingsService(_db), _dir);
        s.SetAllowlisted("example.com", true);
        Assert.True(s.IsAllowlisted("example.com"));
        Assert.True(s.IsAllowlisted("www.example.com"));
        Assert.True(s.IsAllowlisted("a.b.example.com"));
        Assert.False(s.IsAllowlisted("notexample.com"));
        Assert.False(s.IsAllowlisted("example.org"));
        s.SetAllowlisted("example.com", false);
        Assert.False(s.IsAllowlisted("www.example.com"));
        s.SetAllowlisted("com", true);
        Assert.False(s.IsAllowlisted("other.com"));
    }

    [Fact]
    public void Allowlist_PersistsAcrossInstances()
    {
        using (var s = new AdBlockService(_db, new SettingsService(_db), _dir)) s.SetAllowlisted("keep.me", true);
        using var s2 = new AdBlockService(_db, new SettingsService(_db), _dir);
        Assert.True(s2.IsAllowlisted("keep.me"));
    }

    [Fact]
    public async Task Initialize_UsesLocalListsAndCache_WithoutNetwork()
    {
        // Listas ya descargadas en disco: el servicio no necesita red y debe bloquear.
        foreach (var l in FilterListCatalog.Defaults)
            File.WriteAllText(Path.Combine(_dir, l.Id + ".txt"), "! lista de prueba\n||ads.example.com^\n" + new string('!', 120) + "\n");
        File.WriteAllText(Path.Combine(_dir, "resources.json"), "[" + new string(' ', 120) + "]");
        // Marca todo como reciente para evitar descargas.
        using var s = new AdBlockService(_db, new SettingsService(_db), _dir, new HttpClient(new FailingHandler()));
        await s.InitializeAsync();
        Assert.Equal(AdBlockState.Ready, s.State);
        Assert.True(s.Check("https://ads.example.com/a.js", "https://site.com/", "script").Blocked);
        Assert.Equal(1, s.TotalBlocked);
        Assert.True(File.Exists(Path.Combine(_dir, "engine.bin")));

        s.Enabled = false;
        Assert.False(s.Check("https://ads.example.com/a.js", "https://site.com/", "script").Blocked);
    }

    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("sin red (prueba)");
    }

    [Theory]
    [InlineData("<html>404</html>" + "                                                                                                       ", true, false)]
    [InlineData("corto", true, false)]
    public void LooksValid_RejectsHtmlAndTruncated(string body, bool isList, bool expected) =>
        Assert.Equal(expected, FilterListStore.LooksValid(body, isList));
}

public class NovaScriptletsTests
{
    [Fact]
    public void Merge_KeepsBraveResources_AndAddsOurs()
    {
        var brave = """[{"name":"brave-fix.js","aliases":[],"kind":{"mime":"application/javascript"},"content":"eA=="}]""";
        var json = NovaScriptlets.Merge(brave);
        var arr = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsArray();
        var names = arr.Select(n => n!["name"]!.GetValue<string>()).ToList();
        Assert.Contains("brave-fix.js", names);
        foreach (var n in new[] { "set-constant.js", "abort-on-property-read.js", "abort-on-property-write.js", "abort-current-script.js", "json-prune.js", "json-prune-fetch-response.js", "no-fetch-if.js", "trusted-click-element.js" })
            Assert.Contains(n, names);
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Fact]
    public void Merge_NullOrEmpty_StillProvidesOurScriptlets()
    {
        foreach (var input in new string?[] { null, "", "[]" })
            Assert.True(System.Text.Json.Nodes.JsonNode.Parse(NovaScriptlets.Merge(input))!.AsArray().Count >= 5);
    }

    [Theory]
    [InlineData("example.com##+js(set-constant, novaTest, 42)", "novaTest")]
    [InlineData("example.com##+js(set, novaTest, 42)", "novaTest")]
    [InlineData("example.com##+js(aopr, foo.bar)", "foo.bar")]
    [InlineData("example.com##+js(json-prune, a.b c.d, e)", "a.b c.d")]
    public void Engine_InjectsScriptletWithArguments(string rule, string expectedFragment)
    {
        using var e = AdBlockEngine.Create(rule + "\n");
        Assert.True(e.SetResources(NovaScriptlets.Merge(null)) >= 5);
        var script = e.Cosmetic("https://example.com/page").Script;
        Assert.Contains($"\"{expectedFragment}\"", script);   // la declaración de la plantilla recibió el argumento
        Assert.Empty(e.Cosmetic("https://other.org/").Script);
    }
}
