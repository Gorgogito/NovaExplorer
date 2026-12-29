using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace NovaExplorer.App;

public sealed record SidebarApp(string Name, string Url, string Glyph);

// Barra lateral con apps web. Cada app es un WebView2 propio con un perfil aislado del de navegación (cookies separadas).
public partial class MainWindow
{
    private static readonly SidebarApp[] DefaultApps =
    [
        new("WhatsApp", "https://web.whatsapp.com/", ""),
        new("Telegram", "https://web.telegram.org/k/", ""),
        new("Spotify", "https://open.spotify.com/", ""),
    ];

    private static readonly SidebarApp AriaApp = new("Aria", "aria:", "\uE99A");
    private AriaPanel? _aria;
    private readonly Dictionary<string, WebView2> _appViews = [];
    private SidebarApp? _activeApp;

    private static string SidebarFolder =>
        Path.Combine(NovaExplorer.Core.AppPaths.DataDir, "WebView2-sidebar");

    private static List<SidebarApp> LoadApps()
    {
        try
        {
            var json = App.Settings.Get("sidebar_apps");
            if (json is not null && JsonSerializer.Deserialize<List<SidebarApp>>(json) is { } l) return l;
        }
        catch (JsonException) { }
        return [.. DefaultApps];
    }

    private static void SaveApps(List<SidebarApp> apps) => App.Settings.Set("sidebar_apps", JsonSerializer.Serialize(apps));

    // Estado del bloqueador de cada app web de la barra lateral (no aparece en la barra de pestañas).
    private readonly Dictionary<string, TabModel> _appGuards = [];
    private readonly Dictionary<string, Button> _appButtons = [];

    private string AppTooltip(SidebarApp a)
    {
        if (a.Url == "aria:") return a.Name;
        var n = _appGuards.TryGetValue(a.Name, out var g) ? g.BlockedCount : 0;
        var protectedApp = !App.AdBlock.IsAllowlisted(HostOf(a.Url));
        return !App.AdBlock.Enabled || !protectedApp ? $"{a.Name} · sin bloqueo" : n > 0 ? $"{a.Name} · {n} bloqueados" : a.Name;
    }

    private static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url;

    private void RebuildApps()
    {
        AppStack.Children.Clear();
        _appButtons.Clear();
        if (_isPrivate) return;
        foreach (var app in new[] { AriaApp }.Concat(LoadApps()))
        {
            var a = app;
            var btn = new Button
            {
                Style = (Style)FindResource("ToolButton"), Width = 36, Height = 36, Margin = new Thickness(0, 2, 0, 2),
                Content = a.Glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16,
                ToolTip = AppTooltip(a),
                Foreground = _activeApp?.Name == a.Name ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("TextBrush"),
            };
            _appButtons[a.Name] = btn;
            AutomationProperties.SetAutomationId(btn, "App_" + a.Name);
            AutomationProperties.SetName(btn, a.Name);
            btn.Click += (_, _) => TogglePanel(a);
            if (a.Url != "aria:") btn.MouseRightButtonUp += (_, e) =>
            {
                var menu = new ContextMenu();
                var host = HostOf(a.Url);
                var prot = new MenuItem { Header = "Bloquear anuncios y rastreadores en esta app", IsCheckable = true, IsChecked = !App.AdBlock.IsAllowlisted(host), IsEnabled = App.AdBlock.Enabled };
                prot.Click += (_, _) =>
                {
                    App.AdBlock.SetAllowlisted(host, !prot.IsChecked);
                    if (_appViews.TryGetValue(a.Name, out var v)) v.CoreWebView2?.Reload();
                    if (_appButtons.TryGetValue(a.Name, out var b)) b.ToolTip = AppTooltip(a);
                };
                menu.Items.Add(prot);
                menu.Items.Add(new Separator());
                var rm = new MenuItem { Header = "Quitar de la barra lateral" };
                rm.Click += (_, _) =>
                {
                    var apps = LoadApps();
                    apps.RemoveAll(x => x.Name == a.Name);
                    SaveApps(apps);
                    if (_activeApp?.Name == a.Name) TogglePanel(null);
                    if (_appViews.Remove(a.Name, out var v)) ReleaseView(v);
                    RebuildApps();
                };
                menu.Items.Add(rm);
                menu.IsOpen = true;
                e.Handled = true;
            };
            AppStack.Children.Add(btn);
        }
    }

    /// <summary>Abre el panel con la app (o lo cierra si ya estaba abierta). Con null: cierra, o abre la primera app.</summary>
    private async void TogglePanel(SidebarApp? app)
    {
        if (_isPrivate) return;
        if (app is null) app = _activeApp is not null ? null : AriaApp;
        if (app is null || _activeApp?.Name == app.Name)
        {
            _activeApp = null;
            PanelBorder.Visibility = Visibility.Collapsed;
            RebuildApps();
            return;
        }
        _activeApp = app;
        PanelBorder.Visibility = Visibility.Visible;
        RebuildApps();
        foreach (var (name, v) in _appViews) v.Visibility = name == app.Name ? Visibility.Visible : Visibility.Collapsed;
        if (app.Url == "aria:")
        {
            if (_aria is null)
            {
                _aria = new AriaPanel(GetPageTextAsync, GetSelectionAsync);
                PanelHost.Children.Add(_aria);
            }
            _aria.Visibility = Visibility.Visible;
            _aria.Focus_Input();
            return;
        }
        if (_aria is not null) _aria.Visibility = Visibility.Collapsed;
        if (_appViews.ContainsKey(app.Name)) return;

        var view = new WebView2
        {
            CreationProperties = new CoreWebView2CreationProperties { UserDataFolder = SidebarFolder },
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x1B, 0x1C, 0x20),
        };
        _appViews[app.Name] = view;
        PanelHost.Children.Add(view);
        var guard = new TabModel { View = view };
        _appGuards[app.Name] = guard;
        var appRef = app;
        guard.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TabModel.BlockedCount) && _appButtons.TryGetValue(appRef.Name, out var b)) b.ToolTip = AppTooltip(appRef);
        };
        try
        {
            await view.EnsureCoreWebView2Async();
            var core = view.CoreWebView2;
            // Un window.close() en una app lateral solo oculta su panel (nunca cierra el navegador).
            WebViewClose.Detach(view);
            core.ProcessFailed += (_, e) => OnAppProcessFailed(appRef, view, e);
            TrackDownloads(view);
            // Las emergentes con tamaño propio (inicios de sesión) quedan conectadas y en el perfil de la app; los enlaces, pestaña normal.
            core.NewWindowRequested += (_, e) =>
            {
                if (e.WindowFeatures.HasSize || e.WindowFeatures.HasPosition) _ = AddPopupAsync(core, null, e);
                else { e.Handled = true; _ = AddTabAsync(e.Uri); }
            };
            // El mismo bloqueador que las pestañas (red, cosméticos, scriptlets, limpieza de URL). Debe estar listo antes de navegar.
            await AdBlockIntegration.AttachAsync(guard);
            core.WebMessageReceived += (_, e) => OnSidebarMessage(guard, e.WebMessageAsJson);
            core.Navigate(app.Url);
        }
        catch (Exception ex) { Diag.Error("sidebar", ex); }
    }

    /// <summary>Mensajes de las apps laterales: solo se aceptan los de filtrado cosmético y con el token de sesión.</summary>
    private static void OnSidebarMessage(TabModel guard, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var trusted = root.TryGetProperty("t", out var t) && t.GetString() == App.Token;
            if (trusted && root.GetProperty("type").GetString() == "cosmetic") AdBlockIntegration.HandleCosmeticMessage(guard, root);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { }
    }

    internal void OpenAriaSettings() => Dialogs.AriaSettings(this, () => _aria?.Reload());

    private void AddCurrentToSidebar()
    {
        if (_current is null || _current.IsNewTab || !Uri.TryCreate(_current.Url, UriKind.Absolute, out var u)) return;
        var apps = LoadApps();
        var name = u.Host.StartsWith("www.") ? u.Host[4..] : u.Host;
        if (apps.Any(a => a.Name == name)) return;
        apps.Add(new SidebarApp(name, u.GetLeftPart(UriPartial.Path), ""));
        SaveApps(apps);
        RebuildApps();
    }

    /// <summary>Texto visible de la pestaña actual (solo páginas http/https) para Aria. El texto va únicamente al modelo local.</summary>
    private async Task<(string Title, string Text)?> GetPageTextAsync()
    {
        if (_current is not { IsNewTab: false } t || t.Core is not { } core || !t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            var json = await core.ExecuteScriptAsync("(document.body?document.body.innerText:'').slice(0,200000)");
            var text = JsonSerializer.Deserialize<string>(json) ?? "";
            return string.IsNullOrWhiteSpace(text) ? null : (t.Title, text);
        }
        catch (Exception ex) { Diag.Error("aria page", ex); return null; }
    }

    private async Task<string> GetSelectionAsync()
    {
        if (_current?.Core is not { } core) return "";
        try { return JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync("String(window.getSelection())")) ?? ""; }
        catch { return ""; }
    }

    private void DisposeSidebar()
    {
        foreach (var v in _appViews.Values) v.Dispose();
        _appViews.Clear();
    }
}
