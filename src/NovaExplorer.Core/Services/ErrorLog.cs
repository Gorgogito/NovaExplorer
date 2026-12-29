using System.Text.RegularExpressions;

namespace NovaExplorer.Core.Services;

/// <summary>
/// Registro de errores en disco, siempre activo. Las direcciones web se omiten (no debe quedar rastro de lo que se visita, tampoco
/// en ventanas privadas) y el archivo se renueva al llegar al tope, conservando el anterior.
/// </summary>
public sealed partial class ErrorLog(string path, long maxBytes = 1 << 20)
{
    private readonly object _lock = new();

    public string FilePath => path;

    [GeneratedRegex("""\b(?:https?|wss?|file|data|blob):[^\s"'<>]+""", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    public void Write(string message)
    {
        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length > maxBytes) File.Move(path, path + ".old", overwrite: true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {Address().Replace(message, "<dirección>")}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
