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
    private static Dictionary<string, string> M(params (string, string)[] kv) => kv.ToDictionary(x => x.Item1, x => x.Item2);

    [Fact]
    public void AddsFromBothSides_AreUnited()
    {
        var r = SyncService.Merge(M(), M(("a", "1")), M(("b", "2")));
        Assert.Equal(["a", "b"], r.Keys);
    }

    [Fact]
    public void DeleteOnOneSide_Propagates()
    {
        var b = M(("a", "1"), ("b", "2"));
        Assert.Equal(["b"], SyncService.Merge(b, M(("b", "2")), b).Keys);     // borrado local
        Assert.Equal(["b"], SyncService.Merge(b, b, M(("b", "2"))).Keys);     // borrado remoto
    }

    [Fact]
    public void DeleteVsModify_ModifyWins()
    {
        var b = M(("a", "1"));
        Assert.Equal("2", SyncService.Merge(b, M(("a", "2")), M())["a"]);
        Assert.Equal("2", SyncService.Merge(b, M(), M(("a", "2")))["a"]);
    }

    [Fact]
    public void BothModified_RemoteWins_AndOneSideModified_Applies()
    {
        var b = M(("a", "1"));
        Assert.Equal("R", SyncService.Merge(b, M(("a", "L")), M(("a", "R")))["a"]);
        Assert.Equal("L", SyncService.Merge(b, M(("a", "L")), b)["a"]);
        Assert.Equal("R", SyncService.Merge(b, b, M(("a", "R")))["a"]);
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
