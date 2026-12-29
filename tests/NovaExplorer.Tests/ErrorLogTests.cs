using NovaExplorer.Core.Services;

namespace NovaExplorer.Tests;

public class ErrorLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "novalog-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void OmitsAddresses_AndKeepsTheRest()
    {
        var log = new ErrorLog(Path.Combine(_dir, "logs", "e.log"));
        log.Write("falló https://secreto.test/a?b=1 al abrir");
        var text = File.ReadAllText(log.FilePath);
        Assert.DoesNotContain("secreto", text);
        Assert.Contains("falló <dirección> al abrir", text);
    }

    [Fact]
    public void Rotates_WhenFull()
    {
        var log = new ErrorLog(Path.Combine(_dir, "e.log"), maxBytes: 50);
        log.Write(new string('a', 100));
        log.Write("reciente");
        Assert.DoesNotContain("aaa", File.ReadAllText(log.FilePath));
        Assert.Contains("aaa", File.ReadAllText(log.FilePath + ".old"));
    }
}
