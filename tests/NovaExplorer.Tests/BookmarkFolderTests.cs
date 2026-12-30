using Microsoft.Data.Sqlite;
using NovaExplorer.Core.Data;
using NovaExplorer.Core.Services;

namespace NovaExplorer.Tests;

public class BookmarkFolderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("novabm-").FullName;
    private int _n;
    public BookmarkFolderTests() => SyncCrypto.Iterations = 1000;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private (NovaDatabase Db, BookmarkService B, SyncService Sync, SettingsService S) Device()
    {
        var db = new NovaDatabase(Path.Combine(_dir, $"d{_n++}.db")); var s = new SettingsService(db);
        return (db, new BookmarkService(db), new SyncService(db, s), s);
    }

    [Fact]
    public void OldDatabase_IsBackedUp_AndMigratedOnce()
    {
        var path = Path.Combine(_dir, "vieja.db");
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "CREATE TABLE history(id INTEGER PRIMARY KEY AUTOINCREMENT,title TEXT NOT NULL,url TEXT NOT NULL,visited_utc TEXT NOT NULL);" +
                              "INSERT INTO history(title,url,visited_utc) VALUES('h','https://h.test/','2026-01-01');" +
                              "CREATE TABLE bookmarks(id INTEGER PRIMARY KEY AUTOINCREMENT,title TEXT NOT NULL,url TEXT NOT NULL UNIQUE,created_utc TEXT NOT NULL);" +
                              "INSERT INTO bookmarks(title,url,created_utc) VALUES('Uno','https://uno.test/','2026-01-01T00:00:00.0000000Z')";
            cmd.ExecuteNonQuery();
        }
        for (var i = 0; i < 2; i++)
        {
            var b = new BookmarkService(new NovaDatabase(path)).Search().Single();
            Assert.Equal(("Uno", ""), (b.Title, b.Folder));
        }
        using var bak = new SqliteConnection($"Data Source={path}.v0.bak;Pooling=False");
        bak.Open();
        using var q = bak.CreateCommand(); q.CommandText = "SELECT COUNT(*) FROM bookmarks";
        Assert.Equal(1L, q.ExecuteScalar());
        q.CommandText = "SELECT COUNT(*) FROM history";
        Assert.Equal(0L, q.ExecuteScalar());
    }

    [Fact]
    public void NewDatabase_NeedsNoBackup()
    {
        Device();
        Assert.Empty(Directory.GetFiles(_dir, "*.bak"));
    }

    [Fact]
    public void Folders_Nest_Rename_AndDelete()
    {
        var b = Device().B;
        b.Add("1", "https://1.test/", " Trabajo / Proyectos/"); b.Add("2", "https://2.test/", "Trabajo"); b.Add("3", "https://3.test/", "Trabajo extra"); b.Add("4", "https://4.test/");
        Assert.Equal(["Trabajo", "Trabajo/Proyectos", "Trabajo extra"], b.Folders());
        Assert.Equal(2, b.Search(folder: "Trabajo").Count);
        Assert.Equal("4", b.Search(folder: "").Single().Title);
        b.RenameFolder("Trabajo", "Oficina");
        Assert.Equal(["Oficina", "Oficina/Proyectos", "Trabajo extra"], b.Folders());
        Assert.Equal(2, b.DeleteFolder("Oficina"));
        Assert.Equal(2, b.Search().Count);
    }

    [Fact]
    public void Update_RejectsUrlOfAnother()
    {
        var b = Device().B;
        b.Add("1", "https://1.test/"); b.Add("2", "https://2.test/");
        var one = b.Get("https://1.test/")!;
        Assert.False(b.Update(one.Id, "x", "https://2.test/", ""));
        Assert.True(b.Update(one.Id, "Nuevo", "https://1.test/a", "C"));
        Assert.Equal(("Nuevo", "C"), (b.Get("https://1.test/a")!.Title, b.Get("https://1.test/a")!.Folder));
    }

    [Fact]
    public void Folders_AreSynced_AndSettleDown()
    {
        var f = Directory.CreateDirectory(Path.Combine(_dir, "s")).FullName;
        var a = Device(); var b = Device();
        a.B.Add("1", "https://1.test/", "Trabajo"); a.B.Add("2", "https://2.test/", "Ocio");
        a.Sync.Run(f, "pw"); b.Sync.Run(f, "pw");
        Assert.Equal("Trabajo", b.B.Get("https://1.test/")!.Folder);
        b.B.Move([b.B.Get("https://1.test/")!.Id], ""); b.B.Remove("https://2.test/");
        b.Sync.Run(f, "pw"); a.Sync.Run(f, "pw"); b.Sync.Run(f, "pw");
        Assert.Equal("", a.B.Get("https://1.test/")!.Folder);
        Assert.Null(a.B.Get("https://2.test/"));
        Assert.False(a.Sync.Run(f, "pw").Wrote);
        Assert.False(b.Sync.Run(f, "pw").Wrote);
    }

    [Fact]
    public void DeviceWithVersion13_DoesNotEraseFolders()
    {
        var f = Directory.CreateDirectory(Path.Combine(_dir, "s")).FullName;
        var a = Device(); var b = Device();
        a.B.Add("1", "https://1.test/", "Trabajo");
        a.Sync.Run(f, "pw"); b.Sync.Run(f, "pw");
        // La 1.3 reescribe su archivo sin saber nada de carpetas.
        var own = b.Sync.OwnFile(f);
        var n = System.Text.Json.Nodes.JsonNode.Parse(SyncCrypto.Decrypt(File.ReadAllBytes(own), "pw"))!.AsObject();
        n.Remove("Folders"); n["Stamps"]!.AsObject().Remove("folders");
        File.WriteAllBytes(own, SyncCrypto.Encrypt(System.Text.Encoding.UTF8.GetBytes(n.ToJsonString()), "pw"));
        a.Sync.Run(f, "pw");
        Assert.Equal("Trabajo", a.B.Get("https://1.test/")!.Folder);
    }

    private const string Chromium = """
        {"checksum":"x","roots":{
          "bookmark_bar":{"name":"Barra de marcadores","type":"folder","children":[
            {"name":"Uno","type":"url","url":"https://uno.test/","date_added":"13350000000000000"},
            {"name":"Cine/TV","type":"folder","children":[{"name":"Dos","type":"url","url":"https://dos.test/"}]}]},
          "other":{"name":"Otros marcadores","type":"folder","children":[
            {"name":"Tres","type":"url","url":"https://tres.test/"},{"name":"Botón","type":"url","url":"javascript:alert(1)"}]},
          "custom_root":{"userRoot":{"name":"x","children":[{"name":"Opera","type":"url","url":"https://opera.test/"}]},
                         "trash":{"name":"Papelera","children":[{"name":"Borrado","type":"url","url":"https://borrado.test/"}]}},
          "sync_transaction_version":"1"},"version":1}
        """;

    [Fact]
    public void Import_FromChromium_KeepsFolders_AndSkipsWhatIsNotAPage()
    {
        var b = Device().B;
        b.Add("Ya estaba", "https://tres.test/", "Mía");
        Assert.Equal((3, 1, 1), b.Import(BookmarkImporter.Parse(Chromium)));
        Assert.Equal("Barra de marcadores/Cine-TV", b.Get("https://dos.test/")!.Folder);
        Assert.Equal(2024, b.Get("https://uno.test/")!.CreatedUtc.Year);
        Assert.Equal(("Ya estaba", "Mía"), (b.Get("https://tres.test/")!.Title, b.Get("https://tres.test/")!.Folder));
        Assert.Null(b.Get("https://borrado.test/"));
    }

    [Fact]
    public void Import_FromHtml_KeepsNesting()
    {
        var r = BookmarkImporter.Parse("""
            <!DOCTYPE NETSCAPE-Bookmark-file-1><TITLE>Bookmarks</TITLE><H1>Menú</H1>
            <DL><p><DT><A HREF="https://a.test/?x=1&amp;y=2" ADD_DATE="1700000000">Uno &amp; <b>dos</b></A>
              <DT><H3 ADD_DATE="1">Carpeta</H3><DL><p><DT><H3>Dentro</H3><DL><p><DT><A HREF="https://b.test/">B</A></DL><p><DT><A HREF="https://c.test/">C</A></DL><p>
              <DT><A HREF="https://d.test/">D</A></DL>
            """);
        Assert.Equal([("Uno & dos", "https://a.test/?x=1&y=2", ""), ("B", "https://b.test/", "Carpeta/Dentro"), ("C", "https://c.test/", "Carpeta"), ("D", "https://d.test/", "")],
            r.Select(x => (x.Title, x.Url, x.Folder)));
        Assert.Equal(2023, r[0].CreatedUtc!.Value.Year);
    }

    [Theory]
    [InlineData("hola")] [InlineData("{}")] [InlineData("{\"roots\":")] [InlineData("")]
    public void Import_UnknownFile_IsRejected(string text) => Assert.Throws<FormatException>(() => BookmarkImporter.Parse(text));

    [Fact]
    public void Detect_FindsProfiles()
    {
        void Touch(params string[] p) { var f = Path.Combine([_dir, .. p]); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, "{}"); }
        Touch("l", "Google", "Chrome", "User Data", "Default", "Bookmarks"); Touch("l", "Google", "Chrome", "User Data", "Profile 2", "Bookmarks");
        Touch("r", "Opera Software", "Opera Stable", "Bookmarks");
        Assert.Equal(["Google Chrome (principal)", "Google Chrome (Profile 2)", "Opera"], BookmarkImporter.Detect(Path.Combine(_dir, "l"), Path.Combine(_dir, "r")).Select(x => x.Name));
    }

    [Fact]
    public void History_ClearsByRange_AndPurgesOld()
    {
        var d = Device(); var h = new HistoryService(d.Db);
        foreach (var days in new[] { 0, 3, 40, 400 })
        {
            using var c = d.Db.Open(); using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO history(title,url,visited_utc) VALUES($t,'https://x.test/',$d)";
            cmd.Parameters.AddWithValue("$t", days.ToString()); cmd.Parameters.AddWithValue("$d", DateTime.UtcNow.AddDays(-days).ToString("o")); cmd.ExecuteNonQuery();
        }
        Assert.Equal(1, h.CountBefore(DateTime.UtcNow.AddDays(-90)));
        Assert.Equal(1, h.Purge(DateTime.UtcNow.AddDays(-90)));
        Assert.Equal(1, h.ClearSince(DateTime.UtcNow.AddDays(-1)));
        Assert.Equal(["3", "40"], h.Search().Select(x => x.Title));
        Assert.Equal(2, h.ClearSince(null));
    }
}
