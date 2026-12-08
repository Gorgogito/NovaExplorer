using System.Net;
using System.Text;
using NovaExplorer.Core.Ai;

namespace NovaExplorer.Tests;

public class AriaTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            if (r.Content is not null) Bodies.Add(await r.Content.ReadAsStringAsync(ct));
            return f(r);
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode c = HttpStatusCode.OK) =>
        new(c) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task ListModels_ParsesAndSkipsEmbeddings()
    {
        var h = new FakeHandler(_ => Json("""{"models":[{"name":"qwen2.5:3b"},{"name":"nomic-embed-text:latest"},{"name":"llama3.1:latest"}]}"""));
        var models = await new OllamaClient(new HttpClient(h)).ListModelsAsync();
        Assert.Equal(["qwen2.5:3b", "llama3.1:latest"], models);
    }

    [Fact]
    public async Task IsRunning_FalseWhenConnectionFails()
    {
        var h = new FakeHandler(_ => throw new HttpRequestException("refused"));
        Assert.False(await new OllamaClient(new HttpClient(h)).IsRunningAsync());
    }

    [Fact]
    public async Task Chat_StreamsPiecesAndSendsContextLimits()
    {
        var nd = "{\"message\":{\"content\":\"Ho\"},\"done\":false}\n{\"message\":{\"content\":\"la\"},\"done\":false}\n{\"message\":{\"content\":\"\"},\"done\":true}\n";
        var h = new FakeHandler(_ => Json(nd));
        var c = new OllamaClient(new HttpClient(h)) { NumCtx = 2048, KeepAlive = "30s" };
        var sb = new StringBuilder();
        await foreach (var p in c.ChatAsync("m", [ChatMessage.User("hi")])) sb.Append(p);
        Assert.Equal("Hola", sb.ToString());
        Assert.Contains("\"num_ctx\":2048", h.Bodies[0]);
        Assert.Contains("\"keep_alive\":\"30s\"", h.Bodies[0]);
        Assert.Contains("\"model\":\"m\"", h.Bodies[0]);
    }

    [Fact]
    public async Task Chat_ErrorStatus_Throws()
    {
        var h = new FakeHandler(_ => Json("""{"error":"model not found"}""", HttpStatusCode.NotFound));
        await Assert.ThrowsAsync<HttpRequestException>(async () =>
        {
            await foreach (var _ in new OllamaClient(new HttpClient(h)).ChatAsync("x", [ChatMessage.User("a")])) { }
        });
    }

    [Fact]
    public async Task Chat_ErrorInsideStream_Throws()
    {
        var h = new FakeHandler(_ => Json("{\"error\":\"out of memory\"}\n"));
        var ex = await Assert.ThrowsAsync<HttpRequestException>(async () =>
        {
            await foreach (var _ in new OllamaClient(new HttpClient(h)).ChatAsync("x", [ChatMessage.User("a")])) { }
        });
        Assert.Contains("out of memory", ex.Message);
    }

    [Fact]
    public void Chunker_RespectsMaxAndKeepsAllText()
    {
        var text = string.Join("\n", Enumerable.Range(0, 50).Select(i => $"Párrafo {i}. " + new string('x', 80)));
        var chunks = TextChunker.Split(text, 500);
        Assert.All(chunks, c => Assert.True(c.Length <= 500));
        Assert.True(chunks.Count > 5);
        Assert.Equal(50, chunks.Sum(c => c.Split("Párrafo").Length - 1));
    }

    [Fact]
    public void Chunker_SplitsHugeParagraphOnSentences()
    {
        var text = string.Concat(Enumerable.Repeat("Una frase de prueba. ", 100));
        var chunks = TextChunker.Split(text, 300);
        Assert.All(chunks, c => { Assert.True(c.Length <= 300); Assert.EndsWith(".", c); });
    }

    [Fact]
    public void Clean_CollapsesWhitespace() =>
        Assert.Equal("a b\n\nc", TextChunker.Clean("a   \t b\r\n\n\n\n\nc  "));

    private sealed class FakeChat : IChatModel
    {
        public List<IReadOnlyList<ChatMessage>> Calls { get; } = [];
        public async IAsyncEnumerable<string> ChatAsync(string model, IReadOnlyList<ChatMessage> messages, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            Calls.Add(messages);
            await Task.Yield();
            yield return "R" + Calls.Count;
        }
    }

    [Fact]
    public async Task Summarize_ShortText_SingleCall()
    {
        var f = new FakeChat();
        var sb = new StringBuilder();
        await foreach (var p in new AriaService(f).SummarizeAsync("m", "T", "Texto corto.")) sb.Append(p);
        Assert.Single(f.Calls);
        Assert.Equal("R1", sb.ToString());
    }

    [Fact]
    public async Task Summarize_LongText_MapReduce_ReportsProgress()
    {
        var f = new FakeChat();
        var svc = new AriaService(f) { ChunkChars = 400, MaxChars = 100000 };
        var text = string.Join("\n", Enumerable.Range(0, 30).Select(i => "Frase número " + i + " " + new string('y', 60)));
        var msgs = new List<string>();
        var sb = new StringBuilder();
        await foreach (var p in svc.SummarizeAsync("m", "T", text, new Progress<string>(msgs.Add))) sb.Append(p);
        await Task.Delay(50);
        Assert.True(f.Calls.Count > 3);
        var last = f.Calls[^1][1].Content;
        Assert.Contains("R1", last);          // el resumen final recibe los resúmenes parciales
        Assert.Equal("R" + f.Calls.Count, sb.ToString());
        Assert.Contains(msgs, m => m.Contains("parte 1"));
    }

    [Fact]
    public async Task Summarize_CapsMaxChars()
    {
        var f = new FakeChat();
        var svc = new AriaService(f) { ChunkChars = 1000, MaxChars = 3000 };
        await foreach (var _ in svc.SummarizeAsync("m", "T", string.Join("\n", Enumerable.Repeat(new string('z', 90), 200)))) { }
        Assert.True(f.Calls.Count <= 5);   // ≤ 3-4 trozos + final
    }

    [Fact]
    public async Task Chat_AddsPageContextAndTrimsHistory()
    {
        var f = new FakeChat();
        var hist = Enumerable.Range(0, 20).Select(i => ChatMessage.User("m" + i)).ToList();
        await foreach (var _ in new AriaService(f).ChatAsync("m", hist, "Título X", "contenido de la página")) { }
        var call = f.Calls[0];
        Assert.Contains("Título X", call[0].Content);
        Assert.Contains("contenido de la página", call[0].Content);
        Assert.Equal(1 + 8, call.Count);
        Assert.Equal("m19", call[^1].Content);
    }

    [Fact]
    public async Task Chat_WithoutPage_HasNoContextBlock()
    {
        var f = new FakeChat();
        await foreach (var _ in new AriaService(f).ChatAsync("m", [ChatMessage.User("hola")], null, null)) { }
        Assert.DoesNotContain("Página abierta", f.Calls[0][0].Content);
    }
}
