using System.Windows;
using NovaExplorer.Core.AdBlock;
using NovaExplorer.Core.Data;
using NovaExplorer.Core.Services;

namespace NovaExplorer.App;

public partial class App : Application
{
    public static NovaDatabase Db { get; private set; } = null!;
    public static SettingsService Settings { get; private set; } = null!;
    public static BookmarkService Bookmarks { get; private set; } = null!;
    public static HistoryService History { get; private set; } = null!;
    public static SpeedDialService SpeedDial { get; private set; } = null!;
    public static WorkspaceService Workspaces { get; private set; } = null!;
    public static ShortcutMap Shortcuts { get; private set; } = null!;
    public static AdBlockService AdBlock { get; private set; } = null!;
    public static SyncService Sync { get; private set; } = null!;
    public static FlowService Flow { get; private set; } = null!;

    /// <summary>Secreto de sesión: las páginas web no pueden fabricar mensajes hacia el navegador.</summary>
    public static string Token { get; } = Guid.NewGuid().ToString("N");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Db = new NovaDatabase();
        Settings = new SettingsService(Db);
        Bookmarks = new BookmarkService(Db);
        History = new HistoryService(Db);
        SpeedDial = new SpeedDialService(Db, Settings);
        Workspaces = new WorkspaceService(Db);
        Shortcuts = new ShortcutMap(Settings);
        Sync = new SyncService(Db, Settings);
        Flow = new FlowService(Settings, Sync);
        AdBlock = new AdBlockService(Db, Settings);
        _ = AdBlock.InitializeAsync();
        ThemeManager.Apply(Settings.DarkTheme, Settings.Accent);

        // NovaExplorer.exe <url|búsqueda>: abre esa dirección en la primera pestaña.
        var start = UrlResolver.Resolve(e.Args.FirstOrDefault(), Settings.SearchTemplate);
        new MainWindow(isPrivate: false, start).Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AdBlock?.Dispose();
        base.OnExit(e);
    }
}
