using System.Net;
using NovaExplorer.Core.AdBlock;
using NovaExplorer.Core.Data;
using NovaExplorer.Core.Services;

namespace NovaExplorer.Tests;

public class CustomRulesTests : IDisposable
{
    /// <summary>Sirve cada lista con una regla propia (||id.test^), o falla si está en <see cref="Down"/>.</summary>
    private sealed class Server : HttpMessageHandler
    {
        public readonly HashSet<string> Down = [];
        public readonly List<string> Asked = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var id = FilterListCatalog.Defaults.FirstOrDefault(l => l.Url == r.RequestUri!.ToString())?.Id;
            lock (Asked) Asked.Add(id ?? "recursos");
            if (id is null || Down.Contains(id)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"! {new string('x', 120)}\n||{id}.test^\n") });
        }
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "novarules-" + Guid.NewGuid().ToString("N"));
    private readonly NovaDatabase _db;
    private readonly Server _server = new();
    private readonly AdBlockService _s;
    public CustomRulesTests() { Directory.CreateDirectory(_dir); _db = new(Path.Combine(_dir, "t.db")); _s = New(); }
    public void Dispose() { _s.Dispose(); try { Directory.Delete(_dir, true); } catch { } }

    private AdBlockService New() => new(_db, new SettingsService(_db), _dir, new HttpClient(_server));
    private bool Blocks(string host, string page = "https://pagina.test/") => _s.Check($"https://{host}/a.js", page, "script") is { Blocked: true, IsException: false };
    private HashSet<string> Enabled() => [.. _s.Lists.Where(l => l.Enabled).Select(l => l.Id)];

    [Theory]
    [InlineData("www.Sitio.test", ".anuncio", "sitio.test##.anuncio")]
    [InlineData("sitio.test", "div > p:nth-of-type(2)", "sitio.test##div > p:nth-of-type(2)")]
    [InlineData("sitio.test", "+js(set, a, 1)", null)]
    [InlineData("sitio.test", ".a\n||todo^", null)]
    [InlineData("sitio.test", "", null)]
    [InlineData("si tio", ".a", null)]
    public void HideRule_IsValidated(string host, string selector, string? expected) => Assert.Equal(expected, CustomRules.Hide(host, selector));

    [Fact]
    public async Task ChoosingLists_DownloadsMissing_AppliesNow_AndIsRemembered()
    {
        await _s.UpdateListsAsync(force: true);
        Assert.True(Blocks("easylist.test"));
        Assert.False(Blocks("adguard-es.test"));
        Assert.DoesNotContain("adguard-es", _server.Asked);

        var ids = Enabled(); ids.Remove("easylist"); ids.Add("adguard-es");
        Assert.Empty(await _s.ApplyAsync(ids, ""));
        Assert.False(Blocks("easylist.test"));
        Assert.True(Blocks("adguard-es.test"));

        using var again = New();
        Assert.Equal(ids.Order(), again.Lists.Where(l => l.Enabled).Select(l => l.Id).Order());
    }

    [Fact]
    public async Task FailedDownload_IsReported_AndTheRestStillWorks()
    {
        await _s.UpdateListsAsync(force: true);
        _server.Down.Add("adguard-es");
        var ids = Enabled(); ids.Add("adguard-es");
        Assert.Equal("adguard-es", (await _s.ApplyAsync(ids, "")).Single().Id);
        Assert.True(Blocks("easylist.test"));
    }

    [Fact]
    public async Task WithoutLists_OnlyOwnRulesApply()
    {
        await _s.UpdateListsAsync(force: true);
        await _s.ApplyAsync(new HashSet<string>(), "");
        Assert.False(Blocks("easylist.test"));
        await _s.ApplyAsync(new HashSet<string>(), "||mio.test^");
        Assert.True(Blocks("mio.test"));
    }

    [Fact]
    public async Task AllowingADomain_OnlyAffectsThatSite_AndCanBeUndone()
    {
        await _s.UpdateListsAsync(force: true);
        var rule = CustomRules.Allow("easylist.test", "www.tienda.test")!;
        await _s.AddCustomRuleAsync(rule);
        await _s.AddCustomRuleAsync(rule);
        Assert.False(Blocks("easylist.test", "https://www.tienda.test/"));
        Assert.True(Blocks("easylist.test", "https://otra.test/"));
        Assert.Equal([rule], CustomRules.ForSite(_s.CustomText, "tienda.test"));

        await _s.RemoveCustomRulesAsync(CustomRules.ForSite(_s.CustomText, "www.tienda.test"));
        Assert.True(Blocks("easylist.test", "https://www.tienda.test/"));
    }

    [Fact]
    public async Task HiddenElement_IsReturnedForItsSite_AndKeepsOtherRules()
    {
        await _s.UpdateListsAsync(force: true);
        await _s.ApplyAsync(Enabled(), "! mis notas\notro.test##.x");   // sin salto final
        await _s.AddCustomRuleAsync(CustomRules.Hide("sitio.test", "main > div:nth-of-type(2)")!);
        Assert.Contains("main > div:nth-of-type(2)", _s.Cosmetic("https://www.sitio.test/a").Hide);
        Assert.Contains(".x", _s.Cosmetic("https://otro.test/").Hide);
        await _s.RemoveCustomRulesAsync(CustomRules.ForSite(_s.CustomText, "sitio.test"));
        Assert.Equal("! mis notas\notro.test##.x\n", _s.CustomText);
    }
}
