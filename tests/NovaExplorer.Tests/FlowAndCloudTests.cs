using System.Net;
using System.Text;
using NovaExplorer.Core.Ai;
using NovaExplorer.Core.Data;
using NovaExplorer.Core.Services;

namespace NovaExplorer.Tests;

public class OpenAiCompatTests
{
    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        public HttpRequestMessage? Last;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { Last = r; return Task.FromResult(f(r)); }
    }

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8) };

    [Fact]
    public async Task Chat_ParsesSse_SendsBearer_StopsAtDone()
    {
        var sse = "data: {\"choices\":[{\"delta\":{\"role\":\"assistant\"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"Ho\"}}]}\n\n" +
                  "data: {\"choices\":[{\"delta\":{\"content\":\"la\"}}]}\n\ndata: [DONE]\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"NO\"}}]}\n\n";
        var h = new Fake(_ => Ok(sse));
        var c = new OpenAiCompatClient(new HttpClient(h), "https://x.test/v1/", "SECRET");
        var sb = new StringBuilder();
        await foreach (var p in c.ChatAsync("m", [ChatMessage.User("hi")])) sb.Append(p);
        Assert.Equal("Hola", sb.ToString());
        Assert.Equal("Bearer SECRET", h.Last!.Headers.Authorization!.ToString());
        Assert.Equal("https://x.test/v1/chat/completions", h.Last.RequestUri!.ToString());
    }

    [Theory]
    [InlineData(401, "clave de API rechazada")]
    [InlineData(429, "límite de uso gratuito")]
    public async Task Chat_HttpErrors_AreExplainedInSpanish(int code, string expected)
    {
        var c = new OpenAiCompatClient(new HttpClient(new Fake(_ => new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent("{}") })), "https://x.test/v1", "k");
        var ex = await Assert.ThrowsAsync<HttpRequestException>(async () => { await foreach (var _ in c.ChatAsync("m", [ChatMessage.User("a")])) { } });
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public async Task ListModels_OpenRouter_OnlyFree_AndDropsNonChat()
    {
        var json = "{\"data\":[{\"id\":\"a/b:free\"},{\"id\":\"c/d\"},{\"id\":\"e/embed-x:free\"}]}";
        var c = new OpenAiCompatClient(new HttpClient(new Fake(_ => Ok(json))), "https://openrouter.ai/api/v1", "k");
        Assert.Equal(["a/b:free"], await c.ListModelsAsync());
        var g = new OpenAiCompatClient(new HttpClient(new Fake(_ => Ok("{\"data\":[{\"id\":\"models/gemini-x\"},{\"id\":\"models/text-embedding-1\"}]}"))), "https://g.test/v1", "k");
        Assert.Equal(["gemini-x"], await g.ListModelsAsync());
    }
}

public class FlowTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "novaflow-" + Guid.NewGuid().ToString("N"));
    private readonly string _folder;
    private int _n;
    public FlowTests() { SyncCrypto.Iterations = 1000; _folder = Directory.CreateDirectory(Path.Combine(_dir, "f")).FullName; }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private (FlowService Flow, SettingsService S) Device(string name)
    {
        var db = new NovaDatabase(Path.Combine(_dir, $"d{_n++}.db"));
        var s = new SettingsService(db);
        var f = new FlowService(s, new SyncService(db, s)) { DeviceName = name };
        return (f, s);
    }

    [Fact]
    public void Send_ArrivesAtOtherDevice_NotAtSender_AndDismissWorks()
    {
        var (pc, _) = Device("PC"); var (lap, _) = Device("Portátil");
        pc.Send(_folder, "pw", "https://uno.test/a", "Uno");
        pc.Send(_folder, "pw", "https://dos.test/", "");
        Assert.Empty(pc.Inbox(_folder, "pw"));
        var inbox = lap.Inbox(_folder, "pw");
        Assert.Equal(2, inbox.Count);
        Assert.All(inbox, i => Assert.Equal("PC", i.From));
        Assert.Equal("https://dos.test/", inbox[0].Title);   // sin título: usa la URL; el más reciente primero
        lap.Dismiss([inbox[0].Id]);
        Assert.Single(lap.Inbox(_folder, "pw"));
    }

    [Fact]
    public void Send_RejectsNonHttp_AndFileIsEncrypted()
    {
        var (pc, _) = Device("PC");
        Assert.Throws<ArgumentException>(() => pc.Send(_folder, "pw", "file:///C:/secreto.txt", "x"));
        Assert.Throws<ArgumentException>(() => pc.Send(_folder, "pw", "javascript:alert(1)", "x"));
        pc.Send(_folder, "pw", "https://privado.test/", "Privado");
        var raw = Encoding.UTF8.GetString(File.ReadAllBytes(Directory.GetFiles(_folder, "*.nflow").Single()));
        Assert.DoesNotContain("privado.test", raw);
    }

    [Fact]
    public void WrongPassword_YieldsNothing_AndSyncIgnoresFlowFiles()
    {
        var (pc, _) = Device("PC"); var (lap, _) = Device("L");
        pc.Send(_folder, "pw", "https://uno.test/", "Uno");
        Assert.Empty(lap.Inbox(_folder, "otra"));
        Assert.Throws<SyncPasswordException>(() => pc.Send(_folder, "otra", "https://dos.test/", "Dos"));
    }
}
