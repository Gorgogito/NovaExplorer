namespace NovaExplorer.Core;

/// <summary>Carpeta de datos del usuario. La variable de entorno <c>NOVA_DATA_DIR</c> la redirige (pruebas aisladas, uso portátil).</summary>
public static class AppPaths
{
    public static string DataDir { get; } =
        Environment.GetEnvironmentVariable("NOVA_DATA_DIR") is { Length: > 0 } d
            ? d
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NovaExplorer");
}
