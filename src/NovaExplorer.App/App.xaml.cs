using System.Windows;
using System.Windows.Threading;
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
    public static SuggestionService Suggestions { get; private set; } = null!;
    public static FlowService Flow { get; private set; } = null!;

    /// <summary>Secreto de sesión: las páginas web no pueden fabricar mensajes hacia el navegador.</summary>
    public static string Token { get; } = Guid.NewGuid().ToString("N");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        LogUnhandledErrors();
        var arg = UrlResolver.FromCommandLine(e.Args.FirstOrDefault());
        switch (SingleInstance.Start(arg))
        {
            case SingleInstance.Role.Unresponsive:
                MessageBox.Show("NovaExplorer ya está abierto, pero no responde.", "NovaExplorer", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown();
                return;
            case SingleInstance.Role.Delivered:
                Shutdown();
                return;
        }

        Db = new NovaDatabase();
        Settings = new SettingsService(Db);
        Bookmarks = new BookmarkService(Db);
        History = new HistoryService(Db);
        Suggestions = new SuggestionService(Db);
        if (Settings.HistoryDays is > 0 and var days) _ = Task.Run(() => History.Purge(DateTime.UtcNow.AddDays(-days)));
        SpeedDial = new SpeedDialService(Db, Settings);
        Workspaces = new WorkspaceService(Db);
        Shortcuts = new ShortcutMap(Settings);
        Sync = new SyncService(Db, Settings);
        Flow = new FlowService(Settings, Sync);
        AdBlock = new AdBlockService(Db, Settings);
        _ = AdBlock.InitializeAsync();
        ThemeManager.Apply(Settings.ThemeId, Settings.Accent);

        // NovaExplorer.exe <url|búsqueda>: abre esa dirección en la primera pestaña.
        var start = UrlResolver.Resolve(arg, Settings.SearchTemplate);
        new MainWindow(isPrivate: false, start).Show();
        // Prioridad Background: la ventana ya restauró la sesión cuando se atiende el primer enlace.
        _ = Task.Run(() => SingleInstance.ListenAsync(a => Dispatcher.InvokeAsync(() => OpenExternal(a), DispatcherPriority.Background).Task));
    }

    /// <summary>Deja constancia de los errores no previstos. Con la ventana ya abierta, uno en la interfaz no cierra el navegador.</summary>
    private void LogUnhandledErrors()
    {
        var warned = false;
        DispatcherUnhandledException += (_, e) =>
        {
            Diag.Error("no controlado (interfaz)", e.Exception);
            if (!Windows.OfType<MainWindow>().Any(w => w.IsLoaded)) return;   // no llegó a arrancar: que termine
            e.Handled = true;
            if (warned) return;
            warned = true;
            MessageBox.Show("Algo ha fallado, pero puedes seguir navegando. Si notas algo raro, reinicia NovaExplorer.\n\nDetalles: menú ⋯ → «Abrir registro de errores».",
                "NovaExplorer", MessageBoxButton.OK, MessageBoxImage.Warning);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Diag.Error("no controlado", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Diag.Error("tarea", e.Exception); e.SetObserved(); };
    }

    /// <summary>Enlace llegado de otro programa: nunca se abre en una ventana privada.</summary>
    private void OpenExternal(string arg)
    {
        if (Dispatcher.HasShutdownStarted) throw new InvalidOperationException("La aplicación se está cerrando.");
        var url = UrlResolver.Resolve(arg, Settings.SearchTemplate);
        if (Windows.OfType<MainWindow>().FirstOrDefault(w => !w.IsPrivate) is { } window) window.OpenExternal(url);
        else new MainWindow(isPrivate: false, url).Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AdBlock?.Dispose();
        base.OnExit(e);
    }
}
