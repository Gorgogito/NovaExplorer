using System.IO;

namespace NovaExplorer.App;

/// <summary>Registro de diagnóstico opcional: solo escribe si existe la variable de entorno NOVA_DIAG.</summary>
internal static class Diag
{
    private static readonly string? Path_ = Environment.GetEnvironmentVariable("NOVA_DIAG") is { Length: > 0 } p ? p : null;

    public static void Log(string message)
    {
        if (Path_ is null) return;
        try { File.AppendAllText(Path_, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}"); } catch (IOException) { }
    }
}
