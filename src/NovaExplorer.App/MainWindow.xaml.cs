using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using NovaExplorer.Core.Services;

namespace NovaExplorer.App;

public partial class MainWindow : Window
{
    private static MainWindow? _primary;
    private static readonly bool NoSession = Environment.GetEnvironmentVariable("NOVA_NOSESSION") == "1";

    private readonly bool _isPrivate;
    private readonly ObservableCollection<TabModel> _tabs = [];
    private readonly ObservableCollection<GroupModel> _groups = [];
    private readonly ICollectionView _tabView;
    private readonly ICollectionView _groupView;
    private readonly Stack<string> _closedTabs = new();
    private readonly Dictionary<long, TabModel> _lastTabByWorkspace = [];
    private readonly DispatcherTimer _sessionTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _sweepTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private List<Workspace> _workspaces = [];
    private Workspace _ws = null!;
    private TabModel? _current;
    private bool _closed;

    private string PrivateFolder => Path.Combine(Path.GetTempPath(), "NovaExplorer-private-" + Environment.ProcessId + "-" + GetHashCode());

    private static string UserDataFolder =>
        Path.Combine(NovaExplorer.Core.AppPaths.DataDir, "WebView2");

    public MainWindow(bool isPrivate, string? startUrl = null)
    {
        _isPrivate = isPrivate;
        if (!isPrivate && !NoSession && _primary is null) _primary = this;
        InitializeComponent();
        Title = isPrivate ? "NovaExplorer (Privado)" : "NovaExplorer";

        RestorePlacement();
        LocationChanged += (_, _) => CloseSuggestions();
        SizeChanged += (_, _) => CloseSuggestions();
        Closing += (_, _) => SavePlacement();
        InitDownloads();
        _workspaces = App.Workspaces.GetWorkspaces();
        _ws = _workspaces[0];
        _tabView = CollectionViewSource.GetDefaultView(_tabs);
        _tabView.Filter = o => o is TabModel t && IsVisibleInStrip(t);
        TabStrip.ItemsSource = _tabView;
        _groupView = new CollectionViewSource { Source = _groups }.View;
        _groupView.Filter = o => o is GroupModel g && g.WorkspaceId == _ws.Id;
        GroupBar.ItemsSource = _groupView;
        if (isPrivate) Rail.Visibility = Visibility.Collapsed;

        Loaded += async (_, _) => await StartAsync(startUrl);
        PreviewKeyDown += Window_PreviewKeyDown;
        Action onSyncChanged = () => Dispatcher.BeginInvoke(() =>
        {
            RebuildApps();
            RefreshChrome();
            // Otro dispositivo pudo cambiar el tema o el acento.
            if (ThemeManager.CurrentId != App.Settings.ThemeId || (ThemeManager.CurrentAccent ?? "") != (App.Settings.Accent ?? "")) ThemeManager.Apply(App.Settings.ThemeId, App.Settings.Accent);
        });
        Action onTheme = () => Dispatcher.BeginInvoke(() =>
        {
            RefreshNewTabPages();
            // Estos elementos toman los colores al construirse: se rehacen con el tema nuevo.
            if (!_isPrivate) { RebuildRail(); RebuildApps(); }
            UpdateShield();
            UpdateDownloadsButton();
            if (_current is not null) RefreshChrome();
        });
        ThemeManager.Changed += onTheme;
        ThemeManager.StyleTitleBar(this);
        TaskbarIcon.Attach(this);
        if (ReferenceEquals(_primary, this)) { SyncManager.DataChanged += onSyncChanged; SyncManager.StartAuto(); }
        Action onStatus = () => Dispatcher.BeginInvoke(UpdateShield);
        App.AdBlock.StatusChanged += onStatus;
        _sessionTimer.Tick += (_, _) => { _sessionTimer.Stop(); SaveSessionNow(); };
        _sweepTimer.Tick += async (_, _) => await SweepTabsAsync();
        Closed += (_, _) =>
        {
            _closed = true;
            App.AdBlock.StatusChanged -= onStatus;
            ThemeManager.Changed -= onTheme;
            _sweepTimer.Stop();
            _sessionTimer.Stop();
            SaveSessionNow();
            if (ReferenceEquals(_primary, this)) { SyncManager.DataChanged -= onSyncChanged; SyncManager.FinalSync(); _primary = null; }
            foreach (var t in _tabs.ToList()) t.View?.Dispose();
            DisposeSidebar();
            DisposeParkedViews();
            if (_isPrivate)
                _ = Task.Delay(1500).ContinueWith(_ => { try { Directory.Delete(PrivateFolder, true); } catch { } });
        };
    }

    private async Task StartAsync(string? startUrl)
    {
        RebuildRail();
        RebuildApps();
        TabModel? active = null;
        if (!_isPrivate && !NoSession) active = RestoreSession();
        if (startUrl is not null || active is null) await AddTabAsync(startUrl);
        else TabStrip.SelectedItem = active;
        _sweepTimer.Start();
#if DEBUG
        StartTestHook();
#endif
    }

    public bool IsPrivate => _isPrivate;

    /// <summary>Trae la ventana al frente y abre la dirección en una pestaña nueva (null = solo mostrarla).</summary>
    public void OpenExternal(string? url)
    {
        if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
        Activate();
        if (url is not null) _ = AddTabAsync(url);
    }

    // ───────────────────────── Pestañas ─────────────────────────

    private bool IsVisibleInStrip(TabModel t)
    {
        if (t.WorkspaceId != _ws.Id) return false;
        if (t.GroupId is { } gid && t != _current && _groups.FirstOrDefault(g => g.Id == gid) is { Collapsed: true }) return false;
        return true;
    }

    private async Task<TabModel> AddTabAsync(string? url, bool select = true, long? workspaceId = null, long? groupId = null)
    {
        var tab = new TabModel { IsNewTab = url is null, Url = url ?? "", WorkspaceId = workspaceId ?? _ws.Id };
        if (url is not null) { tab.Title = url; tab.Favicon = FaviconStore.TryGet(url); }
        InsertTab(tab, groupId);
        if (select) TabStrip.SelectedItem = tab;
        await EnsureViewAsync(tab);
        if (select && url is null) AddressBar.Focus();
        MarkSessionDirty();
        return tab;
    }

    /// <summary>Coloca la pestaña junto a la actual (o al final) y en su grupo.</summary>
    private void InsertTab(TabModel tab, long? groupId)
    {
        var at = _tabs.Count;
        if (_current is { } c && c.WorkspaceId == tab.WorkspaceId && !c.Pinned && _tabs.IndexOf(c) >= 0)
        {
            at = _tabs.IndexOf(c) + 1;
            while (at < _tabs.Count && groupId is not null && _tabs[at].GroupId == groupId) at++;
        }
        _tabs.Insert(at, tab);
        if (groupId is { } gid && _groups.Any(g => g.Id == gid)) SetGroup(tab, gid);
        _tabView.Refresh();
    }

    /// <summary>
    /// Abre una ventana emergente como pestaña CONECTADA con la página que la pidió: window.open devuelve una ventana real,
    /// window.opener y postMessage funcionan y window.close la cierra (lo necesitan inicios de sesión y pagos).
    /// </summary>
    private async Task AddPopupAsync(CoreWebView2 openerCore, TabModel? opener, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        var deferral = e.GetDeferral();
        var created = new TaskCompletionSource();
        TabModel? tab = null;
        try
        {
            var features = e.WindowFeatures;
            var isDialog = features.HasSize || features.HasPosition;
            tab = new TabModel { Url = e.Uri, Title = e.Uri, Favicon = FaviconStore.TryGet(e.Uri), WorkspaceId = opener?.WorkspaceId ?? _ws.Id, Opener = opener, LinkedToOpener = true, Creation = created.Task };
            var view = new WebView2
            {
                Visibility = Visibility.Collapsed,
                DefaultBackgroundColor = System.Drawing.ColorTranslator.FromHtml(ThemeManager.Current.Bg),
            };
            tab.View = view;
            tab.Guard = new TabGuard { KeepOriginal = isDialog };
            ContentHost.Children.Add(view);
            var groupId = opener?.GroupId;
            InsertTab(tab, groupId);
            TabStrip.SelectedItem = tab;

            // La ventana nueva tiene que usar el mismo entorno (y perfil) que quien la abre.
            var env = openerCore.Environment;
            var options = env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = _isPrivate;
            await view.EnsureCoreWebView2Async(env, options);
            if (!_tabs.Contains(tab)) { ContentHost.Children.Remove(view); view.Dispose(); return; }
            await WireTabAsync(tab);
            e.NewWindow = view.CoreWebView2;
            MarkSessionDirty();
        }
        catch (Exception ex)
        {
            Diag.Error("popup", ex);
            // Si no se pudo conectar, al menos se abre la dirección.
            if (tab is not null) CloseTab(tab);
            _ = AddTabAsync(e.Uri, workspaceId: opener?.WorkspaceId);
        }
        finally
        {
            created.TrySetResult();
            deferral.Complete();
        }
    }

    private Task EnsureViewAsync(TabModel tab) => tab.Creation ??= CreateViewAsync(tab);

    private async Task CreateViewAsync(TabModel tab)
    {
        var view = new WebView2
        {
            Visibility = tab == _current ? Visibility.Visible : Visibility.Collapsed,
            CreationProperties = new CoreWebView2CreationProperties
            {
                UserDataFolder = _isPrivate ? PrivateFolder : UserDataFolder,
                IsInPrivateModeEnabled = _isPrivate,
            },
            DefaultBackgroundColor = System.Drawing.ColorTranslator.FromHtml(ThemeManager.Current.Bg),
        };
        tab.View = view;
        tab.Guard = new TabGuard();
        tab.BlockedCount = 0;
        ContentHost.Children.Add(view);

        await view.EnsureCoreWebView2Async();
        if (!_tabs.Contains(tab)) { ContentHost.Children.Remove(view); view.Dispose(); return; }
        await WireTabAsync(tab);

        if (tab.IsNewTab || string.IsNullOrEmpty(tab.Url)) ShowNewTab(tab);
        else view.CoreWebView2.Navigate(tab.Url);
    }

    private async Task WireTabAsync(TabModel tab)
    {
        var core = tab.View!.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.IsStatusBarEnabled = true;
        core.Settings.IsZoomControlEnabled = true;
        var keyScript = core.AddScriptToExecuteOnDocumentCreatedAsync(KeyForwardScript());
        tab.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TabModel.BlockedCount) && tab == _current) UpdateShield(); };

        core.DocumentTitleChanged += (_, _) =>
        {
            tab.Title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? core.Source : core.DocumentTitle;
            if (tab == _current) Title = $"{tab.Title} - NovaExplorer{(_isPrivate ? " (Privado)" : "")}";
            MarkSessionDirty();
        };
        core.SourceChanged += (_, _) =>
        {
            if (tab.IsNewTab) return;
            tab.Url = core.Source;
            if (tab == _current) RefreshChrome();
            MarkSessionDirty();
        };
        core.NavigationStarting += (_, e) =>
        {
            if (e.Uri.StartsWith("http", StringComparison.OrdinalIgnoreCase)) tab.IsNewTab = false;
            if (e.IsUserInitiated || e.Uri.StartsWith("http", StringComparison.OrdinalIgnoreCase)) tab.IsLoading = true;
            if (tab == _current) Progress.Visibility = Visibility.Visible;
        };
        core.NavigationCompleted += (_, e) =>
        {
            tab.IsLoading = false;
            if (tab == _current) { Progress.Visibility = Visibility.Hidden; RefreshChrome(); }
            if (e.IsSuccess && !_isPrivate && !tab.IsNewTab && core.Source.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                App.History.Add(core.DocumentTitle, core.Source);
        };
        core.FaviconChanged += async (_, _) =>
        {
            try
            {
                using var s = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                if (s is null) { tab.Favicon = null; return; }
                // El flujo de WebView2 no permite inmovilizar la imagen (y sin eso fallaba): se copia primero a memoria.
                using var ms = new MemoryStream();
                await s.CopyToAsync(ms);
                if (FaviconStore.Decode(ms.ToArray()) is not { } bmp) { tab.Favicon = null; return; }
                tab.Favicon = bmp;
                if (!_isPrivate) FaviconStore.Save(core.Source, bmp);
            }
            catch (Exception ex) { Diag.Error("favicon", ex); tab.Favicon = null; }
        };
        core.NewWindowRequested += (_, e) => _ = AddPopupAsync(core, tab, e);
        var view = tab.View;
        core.ProcessFailed += (_, e) => OnTabProcessFailed(tab, view, e);
        core.ContainsFullScreenElementChanged += (_, _) => { if (tab == _current) UpdateFullScreen(); };
        TrackDownloads(tab.View);
        WebViewClose.Detach(tab.View);
        // window.close() (los inicios de sesión se cierran solos al terminar). Se difiere: no se puede destruir la vista dentro de su evento.
        core.WindowCloseRequested += (_, _) => Dispatcher.BeginInvoke(() => { if (_tabs.Contains(tab)) CloseTab(tab); });
        core.NavigationCompleted += async (_, _) =>
        {
            if (!tab.LinkedToOpener) return;
            // Los enlaces target=_blank no suelen conservar window.opener: esos sí pueden suspenderse.
            try { tab.LinkedToOpener = await core.ExecuteScriptAsync("!!window.opener") == "true"; } catch { }
        };
        core.WebMessageReceived += (_, e) => OnWebMessage(tab, e.WebMessageAsJson);

        // Los scripts de documento solo aplican a navegaciones posteriores: se espera su registro antes de navegar.
        await Task.WhenAll(keyScript, AdBlockIntegration.AttachAsync(tab));
    }

    private void ShowNewTab(TabModel tab)
    {
        tab.IsNewTab = true;
        tab.Url = "";
        tab.Title = "Nueva pestaña";
        tab.Favicon = null;
        if (tab.Core is null) return;
        var dials = App.SpeedDial.GetAll();
        tab.Core.NavigateToString(NewTabPage.Build(dials, ThemeManager.Current, ThemeManager.WallpaperDataUri(App.Settings.Wallpaper), App.Token));
        if (tab == _current) RefreshChrome();
        if (!_isPrivate) _ = LoadDialIconsAsync(dials.Select(d => d.Url).ToList());
    }

    private async Task LoadDialIconsAsync(List<string> urls)
    {
        if (await FaviconStore.FetchMissingAsync(urls)) RefreshNewTabPages();
    }

    private void CloseTab(TabModel tab)
    {
        if (!string.IsNullOrEmpty(tab.Url) && !_isPrivate) _closedTabs.Push(tab.Url);
        var visible = _tabView.Cast<TabModel>().ToList();
        var idx = visible.IndexOf(tab);
        var wasCurrent = _current == tab;
        var groupId = tab.GroupId;
        _tabs.Remove(tab);
        if (tab.View is { } v) { tab.View = null; ReleaseView(v); }
        _lastTabByWorkspace.Remove(tab.WorkspaceId, out _);
        if (groupId is not null) PruneGroup(groupId.Value);
        _tabView.Refresh();
        if (_tabs.Count == 0)
        {
            Close();
            // El usuario puede cancelar el cierre para no perder una descarga: la ventana no se queda sin pestañas.
            if (!_closed) _ = AddTabAsync(null);
            return;
        }
        if (wasCurrent && tab.Opener is { } back && _tabs.Contains(back) && back.WorkspaceId == tab.WorkspaceId)
        {
            TabStrip.SelectedItem = back;   // al cerrar una emergente se vuelve a la página que la abrió
        }
        else if (wasCurrent)
        {
            var left = _tabView.Cast<TabModel>().ToList();
            if (left.Count == 0) _ = AddTabAsync(null, workspaceId: _ws.Id);
            else TabStrip.SelectedItem = left[Math.Min(Math.Max(idx, 0), left.Count - 1)];
        }
        MarkSessionDirty();
    }

    private void TabStrip_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (FindScroll(TabStrip) is not { } viewer) return;
        viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    private static ScrollViewer? FindScroll(DependencyObject d)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
            if (c is ScrollViewer sv) return sv;
            if (FindScroll(c) is { } r) return r;
        }
        return null;
    }

    private void TabStrip_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Si el filtro oculta la selección, ListBox la pone a null: se ignora.
        if (TabStrip.SelectedItem is not TabModel t) return;
        var previous = _current;
        _current = t;
        Dispatcher.BeginInvoke(() => (TabStrip.ItemContainerGenerator.ContainerFromItem(t) as FrameworkElement)?.BringIntoView(), DispatcherPriority.Loaded);
        t.LastActive = DateTime.UtcNow;
        if (previous is not null) previous.LastActive = DateTime.UtcNow;
        if (previous != t) LeaveFullScreen(previous);
        t.Crashed = false;   // volver a una pestaña caída la recarga
        CrashPanel.Visibility = Visibility.Collapsed;
        _lastTabByWorkspace[t.WorkspaceId] = t;
        if (t.IsSuspended) { t.Core?.Resume(); t.IsSuspended = false; }
        foreach (var o in _tabs)
            if (o.View is { } v) v.Visibility = o == t ? Visibility.Visible : Visibility.Collapsed;
        if (t.View is null) _ = EnsureViewAsync(t);
        UpdateFullScreen();
        SetAddress(t.IsNewTab ? "" : t.Url);
        RefreshChrome();
        Title = $"{t.Title} - NovaExplorer{(_isPrivate ? " (Privado)" : "")}";
        // Una pestaña nueva deja el foco en la barra de direcciones; una con página lo lleva al contenido.
        Dispatcher.BeginInvoke(() => { if (t.IsNewTab) AddressBar.Focus(); else t.View?.Focus(); }, DispatcherPriority.Input);
        MarkSessionDirty();
    }

    private void TabStrip_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        if ((e.OriginalSource as DependencyObject) is { } d && FindTabFor(d) is { } tab)
        {
            CloseTab(tab);
            e.Handled = true;
        }
    }

    private void TabStrip_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as DependencyObject) is { } d && FindTabFor(d) is { } tab)
        {
            ShowTabMenu(tab);
            e.Handled = true;
        }
    }

    private TabModel? FindTabFor(DependencyObject d)
    {
        while (d is not null && d is not ListBoxItem) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        return (d as ListBoxItem)?.DataContext as TabModel;
    }

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is TabModel tab) CloseTab(tab);
        e.Handled = true;
    }

    private async void NewTab_Click(object sender, RoutedEventArgs e) => await AddTabAsync(null);


    // ───────────────────────── Barra de herramientas ─────────────────────────

    private void RefreshChrome()
    {
        if (_current?.Core is not { } core) return;
        BackBtn.IsEnabled = core.CanGoBack;
        FwdBtn.IsEnabled = core.CanGoForward;
        if (!AddressBar.IsKeyboardFocused) SetAddress(_current.IsNewTab ? "" : _current.Url);
        var marked = !_current.IsNewTab && App.Bookmarks.Exists(_current.Url);
        StarBtn.Content = marked ? "" : "";
        StarBtn.Foreground = marked ? (System.Windows.Media.Brush)FindResource("AccentBrush") : (System.Windows.Media.Brush)FindResource("TextBrush");
        StarBtn.ToolTip = marked ? "Quitar marcador (Ctrl+D) · clic derecho: editar" : "Añadir marcador (Ctrl+D)";
        StarBtn.IsEnabled = !_current.IsNewTab;
        UpdateShield();
        ReloadBtn.Content = _current.IsLoading ? "" : "";
    }

    private void Back_Click(object sender, RoutedEventArgs e) => _current?.Core?.GoBack();
    private void Forward_Click(object sender, RoutedEventArgs e) => _current?.Core?.GoForward();

    private void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (_current is { Crashed: true } crashed) { Recover(crashed); return; }
        if (_current?.Core is not { } core) return;
        if (_current.IsLoading) core.Stop();
        else if (_current.IsNewTab) ShowNewTab(_current);
        else core.Reload();
    }

    private void AddressBar_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { SetAddress(_current?.Url ?? ""); _current?.View?.Focus(); e.Handled = true; return; }
        if (e.Key != Key.Enter) return;
        Navigate(AddressBar.Text);
        e.Handled = true;
    }

    private void Navigate(string? input)
    {
        CloseSuggestions();
        var url = UrlResolver.Resolve(input, App.Settings.SearchTemplate);
        if (url is not null && _current is { Crashed: true } crashed)
        {
            crashed.IsNewTab = false;
            crashed.Url = url;
            Recover(crashed);
            return;
        }
        if (url is null || _current?.Core is not { } core) return;
        _current.IsNewTab = false;
        core.Navigate(url);
        _current.View?.Focus();
    }

    private void AddressBar_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => AddressBar.SelectAll();

    private void AddressBar_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (AddressBar.IsKeyboardFocused) return;
        AddressBar.Focus();
        e.Handled = true;
    }

    private void Star_Click(object sender, RoutedEventArgs e) => ToggleBookmark();

    private void ToggleBookmark()
    {
        if (_current is null || _current.IsNewTab || string.IsNullOrEmpty(_current.Url)) return;
        App.Bookmarks.Toggle(_current.Title, _current.Url);
        RefreshChrome();
    }

    private void Menu_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = MenuBtn, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        MenuItem Item(string header, Action action, string? gesture = null)
        {
            var mi = new MenuItem { Header = header, InputGestureText = gesture };
            mi.Click += (_, _) => action();
            return mi;
        }
        menu.Items.Add(Item("Nueva pestaña", () => _ = AddTabAsync(null), "Ctrl+T"));
        menu.Items.Add(Item("Nueva ventana privada", OpenPrivateWindow, "Ctrl+Shift+N"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Marcadores", () => OpenLibrary(LibraryMode.Bookmarks), "Ctrl+Shift+B"));
        menu.Items.Add(Item("Historial", () => OpenLibrary(LibraryMode.History), "Ctrl+H"));
        menu.Items.Add(Item("Descargas", ToggleDownloads, ShortcutMap.Display(App.Shortcuts.Get("downloads"))));
        if (!_isPrivate) menu.Items.Add(Item("Borrar datos de navegación…", () => ClearDataWindow.Open(this), ShortcutMap.Display(App.Shortcuts.Get("cleardata"))));
        menu.Items.Add(Item("Añadir a Speed Dial", AddToSpeedDial));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Temas y fondos…", () => Dialogs.Themes(this)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Buscar en pestañas", OpenTabSearch, ShortcutMap.Display(App.Shortcuts.Get("tabsearch"))));
        if (!_isPrivate)
        {
            menu.Items.Add(Item("Añadir esta página a la barra lateral", AddCurrentToSidebar));
            var (live, susp, disc) = TabStats();
            var saver = new MenuItem { Header = "Ahorro de recursos (suspender pestañas inactivas)", IsCheckable = true, IsChecked = App.Settings.ResourceSaver, ToolTip = $"Activas: {live} · suspendidas: {susp} · descartadas: {disc}" };
            saver.Click += (_, _) => App.Settings.ResourceSaver = saver.IsChecked;
            menu.Items.Add(saver);
        }
        if (!_isPrivate)
        {
            menu.Items.Add(Item("Sincronización…", () => Dialogs.Sync(this)));
            var inbox = SyncManager.Inbox;
            var rec = new MenuItem { Header = inbox.Count > 0 ? $"Recibidos de otros dispositivos ({inbox.Count})" : "Recibidos de otros dispositivos", IsEnabled = SyncManager.Configured };
            foreach (var it in inbox.Take(15))
            {
                var item = it;
                var t = item.Title.Length > 48 ? item.Title[..48] + "…" : item.Title;
                rec.Items.Add(Item($"{t}  ·  {item.From}", () => { App.Flow.Dismiss([item.Id]); _ = AddTabAsync(item.Url); _ = SyncManager.RefreshInboxAsync(); }));
            }
            if (inbox.Count > 0)
            {
                rec.Items.Add(new Separator());
                rec.Items.Add(Item("Descartar todos", () => { App.Flow.Dismiss(inbox.Select(i => i.Id)); _ = SyncManager.RefreshInboxAsync(); }));
            }
            else rec.Items.Add(new MenuItem { Header = "No hay pestañas nuevas", IsEnabled = false });
            menu.Items.Add(rec);
        }
        menu.Items.Add(Item("Ajustes…", () => SettingsWindow.Open(this)));
        menu.Items.Add(Item("Atajos de teclado…", () => Dialogs.Shortcuts(this)));
        menu.Items.Add(Item("Herramientas de desarrollo", () => _current?.Core?.OpenDevToolsWindow(), "F12"));
        var log = Item("Abrir registro de errores", () => System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{Diag.Errors.FilePath}\""));
        log.IsEnabled = File.Exists(Diag.Errors.FilePath);
        menu.Items.Add(log);
        menu.IsOpen = true;
    }

    private void AddToSpeedDial()
    {
        if (_current is null || _current.IsNewTab || string.IsNullOrEmpty(_current.Url)) return;
        App.SpeedDial.Add(_current.Title, _current.Url);
        foreach (var t in _tabs.Where(t => t.IsNewTab)) ShowNewTab(t);
    }

    private void RefreshNewTabPages()
    {
        foreach (var t in _tabs.Where(t => t.IsNewTab && t.Core is not null)) ShowNewTab(t);
    }

    private void OpenPrivateWindow() => new MainWindow(isPrivate: true).Show();

    internal void OpenInNewTab(string url) => _ = AddTabAsync(url);

    private void Star_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_current is { IsNewTab: false } t && App.Bookmarks.Exists(t.Url) && BookmarkDialog.Edit(this, t.Url)) RefreshChrome();
    }

    private void OpenLibrary(LibraryMode mode)
    {
        var w = new LibraryWindow(mode, this);
        w.Closed += (_, _) => RefreshChrome();   // la estrella puede haber cambiado
        w.Show();
    }


    // ───────────── Escudo / bloqueador ─────────────

    private string? CurrentHost =>
        _current is { IsNewTab: false } t && Uri.TryCreate(t.Url, UriKind.Absolute, out var u) && u.Scheme.StartsWith("http") ? u.Host : null;

    private void UpdateShield()
    {
        var svc = App.AdBlock;
        var siteOff = _current?.Guard.Allowlisted ?? false;
        var active = svc.Enabled && !siteOff;
        ShieldBtn.Foreground = (System.Windows.Media.Brush)FindResource(active ? "AccentBrush" : "SubTextBrush");
        var n = _current?.BlockedCount ?? 0;
        ShieldCount.Text = active && n > 0 ? n.ToString() : "";
        ShieldBtn.ToolTip = !svc.Enabled ? "Bloqueador desactivado"
            : siteOff ? "Protección desactivada en este sitio"
            : $"{svc.StatusText} · {n} bloqueados en esta página";
    }

    private void Shield_Click(object sender, RoutedEventArgs e)
    {
        var svc = App.AdBlock;
        var menu = new ContextMenu { PlacementTarget = ShieldBtn, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };

        MenuItem Info(string text) => new() { Header = text, IsEnabled = false };
        MenuItem Toggle(string header, bool isChecked, Action<bool> apply)
        {
            var mi = new MenuItem { Header = header, IsCheckable = true, IsChecked = isChecked, StaysOpenOnClick = false };
            mi.Click += (_, _) => apply(mi.IsChecked);
            return mi;
        }

        menu.Items.Add(Info($"{svc.StatusText}"));
        menu.Items.Add(Info($"Bloqueados en esta página: {_current?.BlockedCount ?? 0}"));
        menu.Items.Add(Info($"Bloqueados en total (sesión): {svc.TotalBlocked:N0}"));
        menu.Items.Add(new Separator());

        var host = CurrentHost;
        var siteItem = Toggle(host is null ? "Proteger este sitio" : $"Proteger {host}", host is not null && !svc.IsAllowlisted(host), on =>
        {
            if (host is null) return;
            svc.SetAllowlisted(host, !on);
            _current?.Core?.Reload();
        });
        siteItem.IsEnabled = host is not null && svc.Enabled;
        menu.Items.Add(siteItem);

        menu.Items.Add(Toggle("Bloqueador de anuncios y rastreadores", svc.Enabled, on =>
        {
            svc.Enabled = on;
            _current?.Core?.Reload();
        }));
        menu.Items.Add(Toggle("Mejorar conexiones a HTTPS", App.Settings.HttpsUpgrade, on => App.Settings.HttpsUpgrade = on));
        menu.Items.Add(Toggle("Quitar rastreadores de las direcciones", App.Settings.StripTracking, on => App.Settings.StripTracking = on));
        menu.Items.Add(new Separator());

        AddShieldTools(menu, host);
        var update = new MenuItem { Header = "Actualizar listas ahora" };
        update.Click += async (_, _) =>
        {
            ShieldBtn.ToolTip = "Actualizando listas…";
            var changed = await svc.UpdateListsAsync(force: true);
            ShieldBtn.ToolTip = changed ? "Listas actualizadas" : "Listas al día (o sin conexión)";
            UpdateShield();
        };
        menu.Items.Add(update);
        menu.IsOpen = true;
    }

    // ───────────────────────── Mensajes y atajos ─────────────────────────

    private void OnWebMessage(TabModel tab, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var trusted = root.TryGetProperty("t", out var t) && t.GetString() == App.Token;
            Diag.Log($"msg type={root.GetProperty("type").GetString()} trusted={trusted}");
            switch (root.GetProperty("type").GetString())
            {
                case "key" when trusted: HandleShortcut(root.GetProperty("combo").GetString()!); break;
                case "cosmetic" when trusted: AdBlockIntegration.HandleCosmeticMessage(tab, root); break;
                case "search" when trusted && tab.IsNewTab: Navigate(root.GetProperty("q").GetString()); break;
                case "remove" when trusted && tab.IsNewTab: App.SpeedDial.Remove(root.GetProperty("url").GetString()!); break;
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { }
    }
}
