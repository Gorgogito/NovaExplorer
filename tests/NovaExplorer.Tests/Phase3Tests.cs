using NovaExplorer.Core.Data;
using NovaExplorer.Core.Services;

namespace NovaExplorer.Tests;

public class Phase3Tests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"nova3-{Guid.NewGuid():N}.db");
    private readonly NovaDatabase _db;
    public Phase3Tests() => _db = new NovaDatabase(_path);
    public void Dispose() { foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(_path) + "*")) try { File.Delete(f); } catch { } }

    [Fact]
    public void UpdateWorkspace_ChangesNameGlyphAndColor_AndIgnoresEmptyValues()
    {
        var ws = new WorkspaceService(_db);
        var first = ws.GetWorkspaces()[0];
        ws.UpdateWorkspace(first.Id, "  Casa  ", "🏠", "#FF6B6B");
        var u = ws.GetWorkspaces().Single(w => w.Id == first.Id);
        Assert.Equal(("Casa", "🏠", "#FF6B6B"), (u.Name, u.Glyph, u.Color));
        ws.UpdateWorkspace(first.Id, " ", "x", "#000000");
        ws.UpdateWorkspace(first.Id, "Otro", "", "#000000");
        Assert.Equal(u, ws.GetWorkspaces().Single(w => w.Id == first.Id));
        Assert.Equal(new WorkspaceService(_db).GetWorkspaces().Single(w => w.Id == first.Id), u);   // persiste
    }

    [Fact]
    public void Workspaces_SeededOnce_AndCannotDeleteLast()
    {
        var ws = new WorkspaceService(_db);
        var all = ws.GetWorkspaces();
        Assert.Equal(2, all.Count);
        Assert.Equal(2, new WorkspaceService(_db).GetWorkspaces().Count);
        Assert.True(ws.DeleteWorkspace(all[0].Id));
        Assert.False(ws.DeleteWorkspace(all[1].Id));
        Assert.Single(ws.GetWorkspaces());
    }

    [Fact]
    public void Groups_CrudAndDeleteUngroupsTabs()
    {
        var ws = new WorkspaceService(_db);
        var w = ws.GetWorkspaces()[0];
        var g = ws.AddGroup(w.Id, "Compras");
        ws.UpdateGroup(g with { Name = "Ofertas", Collapsed = true });
        var back = Assert.Single(ws.GetGroups());
        Assert.Equal("Ofertas", back.Name);
        Assert.True(back.Collapsed);

        ws.SaveSession([new SessionTab(w.Id, g.Id, "https://a.test/", "A", false, true)]);
        ws.DeleteGroup(g.Id);
        Assert.Empty(ws.GetGroups());
        Assert.Null(Assert.Single(ws.LoadSession()).GroupId);
    }

    [Fact]
    public void Session_RoundTrip_KeepsOrderAndFlags()
    {
        var ws = new WorkspaceService(_db);
        var id = ws.GetWorkspaces()[0].Id;
        ws.SaveSession([
            new SessionTab(id, null, "https://a.test/", "A", true, false),
            new SessionTab(id, null, "https://b.test/", "B", false, true)]);
        var s = ws.LoadSession();
        Assert.Equal(["https://a.test/", "https://b.test/"], s.Select(t => t.Url));
        Assert.True(s[0].Pinned);
        Assert.True(s[1].Active);
        ws.SaveSession([]);
        Assert.Empty(ws.LoadSession());
    }

    [Fact]
    public void DeleteWorkspace_RemovesItsSessionAndGroups()
    {
        var ws = new WorkspaceService(_db);
        var all = ws.GetWorkspaces();
        ws.AddGroup(all[0].Id, "G");
        ws.SaveSession([new SessionTab(all[0].Id, null, "https://a.test/", "A", false, false), new SessionTab(all[1].Id, null, "https://b.test/", "B", false, false)]);
        ws.DeleteWorkspace(all[0].Id);
        Assert.Empty(ws.GetGroups());
        Assert.Equal("https://b.test/", Assert.Single(ws.LoadSession()).Url);
    }

    [Theory]
    [InlineData("", "x", "y", true)]
    [InlineData("gato", "Mis gatos", "https://a.test", true)]
    [InlineData("gato perro", "Mis gatos", "https://a.test", false)]
    [InlineData("a.test", "Nada", "https://a.test/x", true)]
    [InlineData("ÁRBOL", "el árbol", "u", true)]
    public void TabSearch_Matches(string q, string title, string url, bool expected) =>
        Assert.Equal(expected, TabSearch.Score(q, title, url) > 0);

    [Fact]
    public void TabSearch_RanksTitleStartFirst()
    {
        var items = new[] { ("Todo sobre mapas", "https://x.test"), ("Mapas de España", "https://y.test"), ("Otro", "https://mapas.test") };
        var r = TabSearch.Filter(items, "mapas", i => i.Item1, i => i.Item2).ToList();
        Assert.Equal("Mapas de España", r[0].Item1);
        Assert.Equal(3, r.Count);
    }

    [Fact]
    public void Shortcuts_DefaultsOverridesAndConflicts()
    {
        var s = new SettingsService(_db);
        var m = new ShortcutMap(s);
        Assert.Equal("ctrl+t", m.Get("newtab"));
        Assert.Equal("newtab", m.Resolve("ctrl+t"));
        m.Set("newtab", "Ctrl+Alt+N");
        Assert.Equal("ctrl+alt+n", m.Get("newtab"));
        Assert.Null(m.Resolve("ctrl+t"));
        Assert.Equal("ctrl+alt+n", new ShortcutMap(s).Get("newtab"));   // persistido
        Assert.Equal("closetab", m.Conflict("newtab", "ctrl+w"));
        m.ResetAll();
        Assert.Equal("ctrl+t", m.Get("newtab"));
    }

    [Fact]
    public void Shortcuts_DefaultsAreUnique() =>
        Assert.Equal(ShortcutMap.Actions.Count, ShortcutMap.Actions.Values.Select(a => a.Default).Distinct().Count());
}
