using System.Security.Cryptography;
using NovaExplorer.Core.Data;
using NovaExplorer.Core.Services;

namespace NovaExplorer.Tests;

public class SyncCryptoTests
{
    public SyncCryptoTests() => SyncCrypto.Iterations = 1000;

    [Fact]
    public void RoundTrip_AndWrongPassword_AndTamper()
    {
        var data = System.Text.Encoding.UTF8.GetBytes("marcadores áéí ñ");
        var enc = SyncCrypto.Encrypt(data, "clave");
        Assert.Equal(data, SyncCrypto.Decrypt(enc, "clave"));
        Assert.DoesNotContain("marcadores", System.Text.Encoding.UTF8.GetString(enc));
        Assert.ThrowsAny<CryptographicException>(() => SyncCrypto.Decrypt(enc, "otra"));
        var bad = (byte[])enc.Clone(); bad[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => SyncCrypto.Decrypt(bad, "clave"));
        Assert.ThrowsAny<CryptographicException>(() => SyncCrypto.Decrypt([1, 2, 3], "clave"));
    }

    [Fact]
    public void SamePlaintext_ProducesDifferentCiphertext()
    {
        var d = new byte[] { 1, 2, 3 };
        Assert.NotEqual(SyncCrypto.Encrypt(d, "k"), SyncCrypto.Encrypt(d, "k"));
    }
}

public class SyncMergeTests
{
    /// <summary>Marcadores como (clave, valor o null si se borró, marca).</summary>
    private static SyncState S(params (string K, string? V, long T)[] items)
    {
        var s = new SyncState { Stamps = new() { ["bookmarks"] = [] } };
        foreach (var (k, v, t) in items) { if (v is not null) s.Bookmarks[k] = v; s.Stamps["bookmarks"][k] = t; }
        return s;
    }

    private static string Show(SyncState s) => string.Join(",", s.Bookmarks.Select(x => $"{x.Key}={x.Value}"));

    [Fact]
    public void AddsFromBothSides_AreUnited() => Assert.Equal("a=1,b=2", Show(SyncService.Merge(S(("a", "1", 5)), S(("b", "2", 6)))));

    [Theory]
    [InlineData("1", 5, null, 6, "")]          // se borró después
    [InlineData("1", 7, null, 6, "a=1")]       // se volvió a añadir después del borrado
    [InlineData("L", 5, "R", 6, "a=R")]
    [InlineData("L", 7, "R", 6, "a=L")]
    [InlineData("L", 6, "R", 6, "a=R")]        // empate: mismo resultado en todos los equipos
    [InlineData("1", 6, null, 6, "a=1")]
    public void NewestWins_InAnyOrder(string? l, long lt, string? r, long rt, string expected)
    {
        Assert.Equal(expected, Show(SyncService.Merge(S(("a", l, lt)), S(("a", r, rt)))));
        Assert.Equal(expected, Show(SyncService.Merge(S(("a", r, rt)), S(("a", l, lt)))));
    }

    [Fact]
    public void LocalChange_BeatsRemote_EvenWithSlowClock()
    {
        var local = new SyncState(); local.Bookmarks["a"] = "nuevo";
        var remote = S(("a", "viejo", 1000));
        var stamped = SyncService.Stamp(S(("a", "viejo", 1000)), local, remote, clock: 10);
        Assert.Equal("a=nuevo", Show(SyncService.Merge(stamped, remote)));
    }
}

public class SyncServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "novasync-" + Guid.NewGuid().ToString("N"));
    private readonly string _folder;
    private readonly List<string> _dbs = [];

    public SyncServiceTests() { SyncCrypto.Iterations = 1000; _folder = Directory.CreateDirectory(Path.Combine(_dir, "shared")).FullName; }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private (NovaDatabase Db, SettingsService S, BookmarkService B, SyncService Sync) Device()
    {
        var path = Path.Combine(_dir, $"d{_dbs.Count}.db"); _dbs.Add(path);
        var db = new NovaDatabase(path); var s = new SettingsService(db);
        return (db, s, new BookmarkService(db), new SyncService(db, s));
    }

    [Fact]
    public void TwoDevices_ShareBookmarks_AndDeletions()
    {
        var a = Device(); var b = Device();
        a.B.Add("Uno", "https://uno.test/"); a.B.Add("Dos", "https://dos.test/");
        a.S.Set("accent", "#FF8800");
        a.Sync.Run(_folder, "pw");
        b.B.Add("Tres", "https://tres.test/");
        var rb = b.Sync.Run(_folder, "pw");
        Assert.Equal(1, rb.Remotes);
        Assert.Equal(3, b.B.Search().Count);
        Assert.Equal("#FF8800", b.S.Get("accent"));
        a.Sync.Run(_folder, "pw");
        Assert.Equal(3, a.B.Search().Count);

        // A borra una, B la modifica de título en otra; ambos convergen.
        a.B.Remove("https://uno.test/");
        a.Sync.Run(_folder, "pw");
        b.Sync.Run(_folder, "pw");
        Assert.DoesNotContain(b.B.Search(), x => x.Url == "https://uno.test/");
        a.Sync.Run(_folder, "pw");
        Assert.Equal(b.B.Search().Select(x => x.Url).Order(), a.B.Search().Select(x => x.Url).Order());
    }

    // Regresión (1.2.5): el archivo de un equipo apagado deshacía los cambios en la segunda sincronización.
    [Fact]
    public void ChangesSurvive_RepeatedSyncs_WhileOtherDeviceIsOff()
    {
        var a = Device(); var b = Device();
        a.B.Add("Uno", "https://uno.test/"); a.S.Set("theme_id", "viejo");
        a.Sync.Run(_folder, "pw"); b.Sync.Run(_folder, "pw"); a.Sync.Run(_folder, "pw");

        a.B.Remove("https://uno.test/"); a.S.Set("theme_id", "nuevo");
        for (var i = 0; i < 3; i++) a.Sync.Run(_folder, "pw");
        Assert.Empty(a.B.Search());
        Assert.Equal("nuevo", a.S.Get("theme_id"));

        b.Sync.Run(_folder, "pw");
        Assert.Empty(b.B.Search());
        Assert.Equal("nuevo", b.S.Get("theme_id"));
    }

    [Fact]
    public void ReAdded_BeforeReadingTheOthersDeletion_IsKept()
    {
        var a = Device(); var b = Device();
        a.B.Add("Uno", "https://uno.test/");
        a.Sync.Run(_folder, "pw"); b.Sync.Run(_folder, "pw");
        a.B.Remove("https://uno.test/");
        a.Sync.Run(_folder, "pw"); b.Sync.Run(_folder, "pw");
        a.B.Add("Uno", "https://uno.test/");
        a.Sync.Run(_folder, "pw"); b.Sync.Run(_folder, "pw");
        Assert.Single(a.B.Search());
        Assert.Single(b.B.Search());
    }

    [Fact]
    public void NewDevice_TakesSharedSettings_AndKeepsItsOwnBookmarks()
    {
        var a = Device(); var b = Device();
        a.B.Add("Uno", "https://uno.test/"); a.S.Set("theme_id", "compartido");
        a.Sync.Run(_folder, "pw");
        a.B.Remove("https://uno.test/");
        a.Sync.Run(_folder, "pw");
        b.B.Add("Uno", "https://uno.test/"); b.S.Set("theme_id", "propio");   // A lo borró, pero B lo tenía por su cuenta
        b.Sync.Run(_folder, "pw");
        Assert.Equal("compartido", b.S.Get("theme_id"));
        Assert.Single(b.B.Search());
    }

    [Fact]
    public void SameItemsAddedSeparately_Converge_AndStopRewriting()
    {
        var a = Device(); var b = Device();
        a.B.Add("Título A", "https://uno.test/"); b.B.Add("Título B", "https://uno.test/");
        a.S.Set("sidebar_apps", """[{"Name":"X","Url":"https://x.test/","Glyph":""}]""");
        b.S.Set("sidebar_apps", """[{"Name":"Y","Url":"https://y.test/","Glyph":""}]""");
        for (var i = 0; i < 2; i++) { a.Sync.Run(_folder, "pw"); b.Sync.Run(_folder, "pw"); }
        Assert.Equal(a.B.Search().Single().Title, b.B.Search().Single().Title);
        Assert.Equal(a.S.Get("sidebar_apps"), b.S.Get("sidebar_apps"));
        Assert.False(a.Sync.Run(_folder, "pw").Wrote);
        Assert.False(b.Sync.Run(_folder, "pw").Wrote);
    }

    /// <summary>Deja la base y el archivo del equipo como los escribía la 1.2.5 (sin marcas).</summary>
    private void MakeLegacy(SettingsService s, SyncService sync)
    {
        static byte[] Strip(byte[] json)
        {
            var n = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject(); n.Remove("Stamps");
            return System.Text.Encoding.UTF8.GetBytes(n.ToJsonString());
        }
        s.Set("sync_base", System.Text.Encoding.UTF8.GetString(Strip(System.Text.Encoding.UTF8.GetBytes(s.Get("sync_base")!))));
        var f = sync.OwnFile(_folder);
        File.WriteAllBytes(f, SyncCrypto.Encrypt(Strip(SyncCrypto.Decrypt(File.ReadAllBytes(f), "pw")), "pw"));
    }

    [Fact]
    public void Upgrade_FromFilesWithoutStamps_KeepsDataAndNewChanges()
    {
        var a = Device(); var b = Device();
        a.B.Add("Uno", "https://uno.test/"); a.B.Add("Dos", "https://dos.test/");
        a.Sync.Run(_folder, "pw"); b.Sync.Run(_folder, "pw");
        MakeLegacy(a.S, a.Sync); MakeLegacy(b.S, b.Sync);
        a.B.Remove("https://uno.test/");
        a.Sync.Run(_folder, "pw"); a.Sync.Run(_folder, "pw");
        Assert.Equal("https://dos.test/", a.B.Search().Single().Url);
        b.Sync.Run(_folder, "pw");
        Assert.Equal("https://dos.test/", b.B.Search().Single().Url);
    }

    [Fact]
    public void ReceivedAllowListAndShortcuts_ApplyWithoutRestart()
    {
        var a = Device(); var b = Device();
        using var ad = new NovaExplorer.Core.AdBlock.AdBlockService(a.Db, a.S, Path.Combine(_dir, "ada"));
        using var bd = new NovaExplorer.Core.AdBlock.AdBlockService(b.Db, b.S, Path.Combine(_dir, "adb"));
        var keys = new ShortcutMap(b.S);
        ad.SetAllowlisted("ok.test", true);
        new ShortcutMap(a.S).Set("newtab", "ctrl+q");
        a.Sync.Run(_folder, "pw"); b.Sync.Run(_folder, "pw");
        bd.LoadAllowlist(); keys.Reload();
        Assert.True(bd.IsAllowlisted("ok.test"));
        Assert.Equal("ctrl+q", keys.Get("newtab"));
    }

    [Fact]
    public void WrongPassword_IsReported_AndLocalDataUntouched()
    {
        var a = Device(); var b = Device();
        a.B.Add("Uno", "https://uno.test/");
        a.Sync.Run(_folder, "pw");
        b.B.Add("Mio", "https://mio.test/");
        Assert.Throws<SyncPasswordException>(() => b.Sync.Run(_folder, "mal"));
        Assert.Single(b.B.Search());
    }

    [Fact]
    public void UnchangedState_DoesNotRewriteFile()
    {
        var a = Device();
        a.B.Add("Uno", "https://uno.test/");
        Assert.True(a.Sync.Run(_folder, "pw").Wrote);
        Assert.False(a.Sync.Run(_folder, "pw").Wrote);
        a.B.Add("Dos", "https://dos.test/");
        Assert.True(a.Sync.Run(_folder, "pw").Wrote);
    }

    [Fact]
    public void SidebarApps_AllowList_SpeedDial_AreSynced()
    {
        var a = Device(); var b = Device();
        a.S.Set("sidebar_apps", """[{"Name":"X","Url":"https://x.test/","Glyph":"G"},{"Name":"Y","Url":"https://y.test/","Glyph":""}]""");
        new SpeedDialService(a.Db, a.S).Add("Sitio", "https://sitio.test/");
        using (var c = a.Db.Open()) { using var cmd = c.CreateCommand(); cmd.CommandText = "INSERT INTO adblock_allow(host) VALUES('ok.test')"; cmd.ExecuteNonQuery(); }
        a.Sync.Run(_folder, "pw");
        b.Sync.Run(_folder, "pw");
        Assert.Contains("https://y.test/", b.S.Get("sidebar_apps"));
        Assert.Contains(new SpeedDialService(b.Db, b.S).GetAll(), x => x.Url == "https://sitio.test/");
        using var c2 = b.Db.Open(); using var q = c2.CreateCommand(); q.CommandText = "SELECT COUNT(*) FROM adblock_allow WHERE host='ok.test'";
        Assert.Equal(1L, q.ExecuteScalar());
    }

    [Fact]
    public void PrivateData_IsNeverWritten()
    {
        var a = Device();
        a.B.Add("Uno", "https://uno.test/");
        new HistoryService(a.Db).Add("Secreto", "https://historial-privado.test/");
        a.S.Set("ollama_url", "http://192.168.1.5:11434");
        a.Sync.Run(_folder, "pw");
        var file = Directory.GetFiles(_folder, "*.nsync").Single();
        var plain = System.Text.Encoding.UTF8.GetString(SyncCrypto.Decrypt(File.ReadAllBytes(file), "pw"));
        Assert.DoesNotContain("historial-privado", plain);
        Assert.DoesNotContain("192.168", plain);
    }
}
