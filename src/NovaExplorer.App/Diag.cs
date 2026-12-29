using System.IO;
using NovaExplorer.Core;
using NovaExplorer.Core.Services;

namespace NovaExplorer.App;

/// <summary>Errores (siempre, en <c>logs\errores.log</c>) y diagnóstico detallado (solo con la variable de entorno NOVA_DIAG).</summary>
internal static class Diag
{
    private static readonly string? Path_ = Environment.GetEnvironmentVariable("NOVA_DIAG") is { Length: > 0 } p ? p : null;

    public static ErrorLog Errors { get; } = new(Path.Combine(AppPaths.DataDir, "logs", "errores.log"));

    public static void Error(string where, Exception? ex = null)
    {
        var text = ex is null ? where : $"{where}: {ex}";
        Errors.Write(text);
        Log(text);
    }

    public static void Log(string message)
    {
        if (Path_ is null) return;
        try { File.AppendAllText(Path_, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}"); } catch (IOException) { }
    }
}
