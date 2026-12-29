using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NovaExplorer.Core.Services;

namespace NovaExplorer.App;

// Workspaces (espacios de trabajo), grupos de pestañas ("islas"), sesión y suspensión de pestañas.
public partial class MainWindow
{
    private static readonly string[] Glyphs = ["", "", "", "", "", "", "", ""];

    private static Brush Brush(string color) => (Brush)new BrushConverter().ConvertFromString(color)!;

    // ───────────── Workspaces ─────────────

    private void RebuildRail()
    {
        WorkspaceStack.Children.Clear();
        foreach (var ws in _workspaces)
        {
            var selected = ws.Id == _ws.Id;
            var btn = new Button
            {
                Style = (Style)FindResource("ToolButton"),
                Width = 36, Height = 36, Margin = new Thickness(0, 2, 0, 2),
                Content = ws.Glyph,
                FontFamily = Dialogs.GlyphFont(ws.Glyph),
                FontSize = 16,
                Foreground = Brush(ws.Color),
                ToolTip = ws.Name,
                Tag = ws,
            };
            if (EmojiRenderer.IsEmoji(ws.Glyph))
            {
                // Emoji en color (se dibuja una vez y queda en caché); mientras tanto, la versión de una sola tinta.
                var style = App.Settings.EmojiStyle;
                var glyph = ws.Glyph;
                void Show(System.Windows.Media.Imaging.BitmapSource bmp)
                {
                    var img = new System.Windows.Controls.Image { Source = bmp, Width = 22, Height = 22 };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    btn.Content = img;
                }
                if (EmojiRenderer.TryGet(glyph, style) is { } cached) Show(cached);
                else _ = EmojiRenderer.GetAsync([glyph], style).ContinueWith(t =>
                {
                    if (t.Result.TryGetValue(glyph, out var bmp)) Dispatcher.BeginInvoke(() => Show(bmp));
                }, TaskScheduler.Default);
            }
            AutomationProperties.SetAutomationId(btn, "Ws_" + ws.Name);
            AutomationProperties.SetName(btn, ws.Name);
            btn.Click += (_, _) => SwitchWorkspace(ws);
            AcceptTabs(btn, ws);
            btn.MouseRightButtonUp += (_, e) => { ShowWorkspaceMenu(ws, btn); e.Handled = true; };
            var bar = new Border
            {
                Width = 3, Height = 20, CornerRadius = new CornerRadius(0, 2, 2, 0), HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center, Background = Brush(ws.Color),
                Visibility = selected ? Visibility.Visible : Visibility.Hidden,
            };
            var g = new Grid { Background = selected ? (Brush)FindResource("HoverBrush") : System.Windows.Media.Brushes.Transparent, Margin = new Thickness(4, 0, 4, 0) };
            g.Children.Add(btn);
            g.Children.Add(bar);
            WorkspaceStack.Children.Add(new Border { CornerRadius = new CornerRadius(8), Child = g, Background = g.Background });
        }
    }

    private void SwitchWorkspace(Workspace ws)
    {
        _ws = ws;
        RebuildRail();
        _groupView.Refresh();
        _tabView.Refresh();
        var target = _lastTabByWorkspace.TryGetValue(ws.Id, out var last) && _tabs.Contains(last) ? last
            : _tabs.FirstOrDefault(t => t.WorkspaceId == ws.Id);
        if (target is null) _ = AddTabAsync(null, workspaceId: ws.Id);
        else TabStrip.SelectedItem = target;
        MarkSessionDirty();
    }

    private void CycleWorkspace(int delta)
    {
        if (_workspaces.Count < 2) return;
        var i = _workspaces.FindIndex(w => w.Id == _ws.Id);
        SwitchWorkspace(_workspaces[(i + delta + _workspaces.Count) % _workspaces.Count]);
    }

    private void AddWorkspace_Click(object sender, RoutedEventArgs e)
    {
        var n = _workspaces.Count;
        var r = Dialogs.WorkspaceEditor(this, "Nuevo workspace", "", Glyphs[n % Glyphs.Length], WorkspaceService.Palette[n % WorkspaceService.Palette.Length]);
        if (r is not { } v) return;
        var ws = App.Workspaces.AddWorkspace(v.Name, v.Glyph, v.Color);
        _workspaces = App.Workspaces.GetWorkspaces();
        SwitchWorkspace(_workspaces.First(w => w.Id == ws.Id));
    }

    private void EditWorkspace(Workspace ws)
    {
        var r = Dialogs.WorkspaceEditor(this, "Editar workspace", ws.Name, ws.Glyph, ws.Color);
        if (r is not { } v) return;
        App.Workspaces.UpdateWorkspace(ws.Id, v.Name, v.Glyph, v.Color);
        _workspaces = App.Workspaces.GetWorkspaces();
        if (_ws.Id == ws.Id) _ws = _workspaces.First(w => w.Id == ws.Id);
        RebuildRail();
    }

    private void ShowWorkspaceMenu(Workspace ws, FrameworkElement target)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Right };
        var rename = new MenuItem { Header = "Editar nombre, icono y color…" };
        rename.Click += (_, _) => EditWorkspace(ws);
        var del = new MenuItem { Header = "Eliminar (sus pestañas pasan a otro workspace)", IsEnabled = _workspaces.Count > 1 };
        del.Click += (_, _) =>
        {
            var fallback = _workspaces.First(w => w.Id != ws.Id);
            foreach (var t in _tabs.Where(t => t.WorkspaceId == ws.Id).ToList()) { t.WorkspaceId = fallback.Id; t.GroupId = null; t.GroupBrush = System.Windows.Media.Brushes.Transparent; }
            foreach (var g in _groups.Where(g => g.WorkspaceId == ws.Id).ToList()) { _groups.Remove(g); App.Workspaces.DeleteGroup(g.Id); }
            App.Workspaces.DeleteWorkspace(ws.Id);
            _workspaces = App.Workspaces.GetWorkspaces();
            if (_ws.Id == ws.Id) SwitchWorkspace(_workspaces.First(w => w.Id == fallback.Id)); else { RebuildRail(); _tabView.Refresh(); }
            MarkSessionDirty();
        };
        menu.Items.Add(rename);
        menu.Items.Add(del);
        menu.IsOpen = true;
    }

    // ───────────── Menú de pestaña y grupos ─────────────

    private void ShowTabMenu(TabModel tab)
    {
        var menu = new ContextMenu();
        MenuItem Item(string header, Action action, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled };
            mi.Click += (_, _) => action();
            return mi;
        }

        menu.Items.Add(Item(tab.Pinned ? "Desfijar pestaña" : "Fijar pestaña", () => TogglePin(tab)));
        if (HostOf(tab) is { } host)
        {
            var local = IsLocalHost(host);
            var keep = new MenuItem { Header = local ? $"No suspender {host} (red local, siempre activo)" : $"No suspender {host}", IsCheckable = true, IsChecked = local || App.Settings.KeepAwakeHosts.Contains(host), IsEnabled = !local };
            keep.Click += (_, _) =>
            {
                var set = App.Settings.KeepAwakeHosts;
                if (keep.IsChecked) set.Add(host); else set.Remove(host);
                App.Settings.KeepAwakeHosts = set;
            };
            menu.Items.Add(keep);
        }
        if (!_isPrivate)
        {
            var addTo = new MenuItem { Header = "Añadir a un grupo" };
            addTo.Items.Add(Item("Grupo nuevo…", () => NewGroupFor(tab)));
            foreach (var g in _groups.Where(g => g.WorkspaceId == tab.WorkspaceId))
            {
                var gm = g;
                var mi = Item(g.Name, () => { SetGroup(tab, gm.Id); AfterGroupChange(); });
                mi.IsChecked = tab.GroupId == g.Id;
                addTo.Items.Add(mi);
            }
            menu.Items.Add(addTo);
            if (tab.GroupId is not null) menu.Items.Add(Item("Quitar del grupo", () => { RemoveFromGroup(tab); AfterGroupChange(); }));

            var moveTo = new MenuItem { Header = "Mover a otro workspace" };
            foreach (var w in _workspaces.Where(w => w.Id != tab.WorkspaceId))
            {
                var target = w;
                moveTo.Items.Add(Item(w.Name, () => MoveToWorkspace(tab, target)));
            }
            moveTo.IsEnabled = moveTo.Items.Count > 0;
            menu.Items.Add(moveTo);
        }
        menu.Items.Add(new Separator());
        if (!_isPrivate && tab.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            menu.Items.Add(Item("Enviar a mis otros dispositivos", async () =>
            {
                var err = await SyncManager.SendTabAsync(tab.Url, tab.Title);
                MessageBox.Show(this, err ?? "Enviada. Aparecerá en «Recibidos» de tus otros dispositivos en su próxima sincronización (hasta 10 minutos).", "Enviar pestaña", MessageBoxButton.OK, err is null ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }));
        menu.Items.Add(Item("Duplicar", () => _ = AddTabAsync(string.IsNullOrEmpty(tab.Url) ? null : tab.Url, workspaceId: tab.WorkspaceId, groupId: tab.GroupId), true));
        menu.Items.Add(Item("Cerrar las demás", () => { foreach (var t in _tabs.Where(t => t != tab && t.WorkspaceId == tab.WorkspaceId && !t.Pinned).ToList()) CloseTab(t); }));
        menu.Items.Add(Item("Cerrar pestaña", () => CloseTab(tab)));
        menu.IsOpen = true;
    }

    private void TogglePin(TabModel tab)
    {
        tab.Pinned = !tab.Pinned;
        var pinnedCount = _tabs.Count(t => t.Pinned && t != tab);
        var from = _tabs.IndexOf(tab);
        var to = tab.Pinned ? Math.Min(pinnedCount, _tabs.Count - 1) : Math.Min(pinnedCount, _tabs.Count - 1);
        if (from != to) _tabs.Move(from, to);
        _tabView.Refresh();
        MarkSessionDirty();
    }

    private void MoveToWorkspace(TabModel tab, Workspace ws)
    {
        var wasCurrent = tab == _current;
        var oldGroup = tab.GroupId;
        RemoveFromGroup(tab);
        tab.WorkspaceId = ws.Id;
        if (oldGroup is { } og) PruneGroup(og);
        _tabView.Refresh();
        if (wasCurrent)
        {
            var next = _tabView.Cast<TabModel>().FirstOrDefault();
            if (next is null) _ = AddTabAsync(null, workspaceId: _ws.Id); else TabStrip.SelectedItem = next;
        }
        MarkSessionDirty();
    }

    private void NewGroupFor(TabModel tab)
    {
        var name = Dialogs.Prompt(this, "Nuevo grupo", "Nombre del grupo", "");
        if (string.IsNullOrWhiteSpace(name)) return;
        var info = App.Workspaces.AddGroup(tab.WorkspaceId, name);
        _groups.Add(ToModel(info));
        SetGroup(tab, info.Id);
        AfterGroupChange();
    }

    private static GroupModel ToModel(TabGroupInfo i) =>
        new() { Id = i.Id, WorkspaceId = i.WorkspaceId, Name = i.Name, Collapsed = i.Collapsed, Color = i.Color };

    /// <summary>Asigna la pestaña a un grupo y la coloca junto a sus compañeras para que el grupo quede contiguo.</summary>
    private void SetGroup(TabModel tab, long groupId)
    {
        var old = tab.GroupId;
        var g = _groups.First(g => g.Id == groupId);
        tab.GroupId = groupId;
        tab.GroupBrush = g.Brush;
        var from = _tabs.IndexOf(tab);
        var lastMate = _tabs.Select((t, i) => (t, i)).LastOrDefault(x => x.t != tab && x.t.GroupId == groupId);
        if (lastMate.t is not null)
        {
            var to = lastMate.i < from ? lastMate.i + 1 : lastMate.i;
            if (to != from) _tabs.Move(from, to);
        }
        if (old is { } o && o != groupId) PruneGroup(o);
    }

    private void RemoveFromGroup(TabModel tab)
    {
        if (tab.GroupId is not { } gid) return;
        tab.GroupId = null;
        tab.GroupBrush = System.Windows.Media.Brushes.Transparent;
        PruneGroup(gid);
    }

    /// <summary>Quita el grupo si se quedó sin pestañas y recalcula los contadores.</summary>
    private void PruneGroup(long gid)
    {
        if (_groups.FirstOrDefault(g => g.Id == gid) is { } g && !_tabs.Any(t => t.GroupId == gid))
        {
            _groups.Remove(g);
            App.Workspaces.DeleteGroup(gid);
        }
        UpdateGroupCounts();
    }

    private void UpdateGroupCounts()
    {
        foreach (var g in _groups) g.Count = _tabs.Count(t => t.GroupId == g.Id);
    }

    private void AfterGroupChange()
    {
        UpdateGroupCounts();
        _groupView.Refresh();
        _tabView.Refresh();
        MarkSessionDirty();
    }

    private void SaveGroup(GroupModel g) =>
        App.Workspaces.UpdateGroup(new TabGroupInfo(g.Id, g.WorkspaceId, g.Name, g.Color, g.Collapsed));

    private void GroupChip_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not GroupModel g) return;
        g.Collapsed = !g.Collapsed;
        SaveGroup(g);
        _tabView.Refresh();
    }

    private void GroupChip_RightClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not GroupModel g) return;
        var menu = new ContextMenu();
        MenuItem Item(string header, Action action) { var mi = new MenuItem { Header = header }; mi.Click += (_, _) => action(); return mi; }
        menu.Items.Add(Item("Renombrar…", () =>
        {
            var n = Dialogs.Prompt(this, "Renombrar grupo", "Nombre", g.Name);
            if (string.IsNullOrWhiteSpace(n)) return;
            g.Name = n.Trim();
            SaveGroup(g);
        }));
        var colors = new MenuItem { Header = "Color" };
        foreach (var c in WorkspaceService.Palette)
        {
            var color = c;
            var mi = Item("●", () =>
            {
                g.Color = color;
                foreach (var t in _tabs.Where(t => t.GroupId == g.Id)) t.GroupBrush = g.Brush;
                SaveGroup(g);
            });
            mi.Foreground = Brush(c);
            colors.Items.Add(mi);
        }
        menu.Items.Add(colors);
        menu.Items.Add(Item(g.Collapsed ? "Desplegar" : "Plegar", () => { g.Collapsed = !g.Collapsed; SaveGroup(g); _tabView.Refresh(); }));
        menu.Items.Add(Item("Desagrupar", () =>
        {
            foreach (var t in _tabs.Where(t => t.GroupId == g.Id).ToList()) { t.GroupId = null; t.GroupBrush = System.Windows.Media.Brushes.Transparent; }
            PruneGroup(g.Id);
            AfterGroupChange();
        }));
        menu.Items.Add(Item("Cerrar el grupo", () =>
        {
            foreach (var t in _tabs.Where(t => t.GroupId == g.Id).ToList()) CloseTab(t);
        }));
        menu.IsOpen = true;
        e.Handled = true;
    }

    // ───────────── Sesión ─────────────

    private void MarkSessionDirty()
    {
        if (_isPrivate || NoSession || !ReferenceEquals(_primary, this)) return;
        _sessionTimer.Stop();
        _sessionTimer.Start();
    }

    private void SaveSessionNow()
    {
        if (_isPrivate || NoSession || !ReferenceEquals(_primary, this)) return;
        try
        {
            App.Workspaces.SaveSession(_tabs
                .Where(t => !t.IsNewTab && t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                .Select(t => new SessionTab(t.WorkspaceId, t.GroupId, t.Url, t.Title, t.Pinned, t == _current))
                .ToList());
        }
        catch (Exception ex) { Diag.Error("session save", ex); }
    }

    /// <summary>Recrea las pestañas guardadas sin WebView2 (se crean al seleccionarlas: arranque rápido y poca RAM).</summary>
    private TabModel? RestoreSession()
    {
        var saved = App.Workspaces.LoadSession();
        foreach (var g in App.Workspaces.GetGroups()) _groups.Add(ToModel(g));
        TabModel? active = null;
        foreach (var s in saved)
        {
            var wsId = _workspaces.Any(w => w.Id == s.WorkspaceId) ? s.WorkspaceId : _workspaces[0].Id;
            var tab = new TabModel { Url = s.Url, Title = s.Title, WorkspaceId = wsId, Pinned = s.Pinned, Favicon = FaviconStore.TryGet(s.Url) };
            if (s.GroupId is { } gid && _groups.FirstOrDefault(g => g.Id == gid) is { } g && g.WorkspaceId == wsId)
            {
                tab.GroupId = gid;
                tab.GroupBrush = g.Brush;
            }
            _tabs.Add(tab);
            if (s.Active) active = tab;
        }
        foreach (var g in _groups.ToList()) if (!_tabs.Any(t => t.GroupId == g.Id)) { _groups.Remove(g); App.Workspaces.DeleteGroup(g.Id); }
        UpdateGroupCounts();
        if (active is not null && active.WorkspaceId != _ws.Id)
        {
            _ws = _workspaces.First(w => w.Id == active.WorkspaceId);
            RebuildRail();
        }
        _groupView.Refresh();
        _tabView.Refresh();
        return active ?? _tabs.FirstOrDefault(t => t.WorkspaceId == _ws.Id);
    }

    // ───────────── Ahorro de recursos: suspender y descartar pestañas inactivas ─────────────

    private static int? EnvSeconds(string name) => int.TryParse(Environment.GetEnvironmentVariable(name), out var v) ? v : null;

    private async Task SweepTabsAsync()
    {
        if (!App.Settings.ResourceSaver) return;
        var now = DateTime.UtcNow;
        var onBattery = SystemParameters.PowerLineStatus == PowerLineStatus.Offline;
        var suspendAfter = EnvSeconds("NOVA_SUSPEND_SECS") ?? (onBattery ? 60 : 300);
        var discardAfter = EnvSeconds("NOVA_DISCARD_SECS") ?? (onBattery ? 900 : 1800);
        foreach (var t in _tabs.ToList())
        {
            if (t == _current || t.Core is not { } core) continue;
            if (KeepsAwake(t))
            {
                t.LastActive = now;
                if (t.IsSuspended) { core.Resume(); t.IsSuspended = false; }
                continue;
            }
            if (IsConnected(t) || HasLiveDownload(t.View)) { t.LastActive = now; continue; }
            try
            {
                if (core.IsDocumentPlayingAudio) { t.LastActive = now; continue; }
                var idle = (now - t.LastActive).TotalSeconds;
                if (idle >= discardAfter) DiscardTab(t);
                else if (idle >= suspendAfter && !t.IsSuspended && await core.TrySuspendAsync()) t.IsSuspended = true;
            }
            catch (Exception ex) { Diag.Error("sweep", ex); }
        }
    }

    private static string? HostOf(TabModel t) => Uri.TryCreate(t.Url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u.Host : null;

    /// <summary>Red local (localhost, 127.x, 10.x, 192.168.x, 172.16-31.x, *.local): suelen ser aplicaciones con estado (Stable Diffusion, paneles…).</summary>
    private static bool IsLocalHost(string h)
    {
        if (h is "localhost" or "::1" or "[::1]" || h.EndsWith(".local", StringComparison.OrdinalIgnoreCase)) return true;
        if (!System.Net.IPAddress.TryParse(h, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] is 127 or 10 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] is >= 16 and <= 31);
    }

    /// <summary>La pestaña es de la red local o de un sitio marcado por el usuario como «no suspender».</summary>
    private bool KeepsAwake(TabModel t) => HostOf(t) is { } h && (IsLocalHost(h) || App.Settings.KeepAwakeHosts.Contains(h));

    /// <summary>Hay una conexión viva con otra ventana (emergente ↔ quien la abrió): suspender o descartar la rompería.</summary>
    private bool IsConnected(TabModel t) =>
        (t.LinkedToOpener && (t.Opener is null || t.Opener.View is not null)) ||
        _tabs.Any(c => c.Opener == t && c.LinkedToOpener && c.View is not null);

    /// <summary>Libera por completo el WebView2 de la pestaña; se recrea al seleccionarla.</summary>
    private void DiscardTab(TabModel t)
    {
        if (t.View is not { } v || t == _current) return;
        t.View = null;
        ReleaseView(v);
        t.Creation = null;
        t.IsSuspended = false;
        t.IsLoading = false;
        t.BlockedCount = 0;
        Diag.Log("tab discarded: " + t.Url);
    }

    private (int Live, int Suspended, int Discarded) TabStats() =>
        (_tabs.Count(t => t.View is not null && !t.IsSuspended), _tabs.Count(t => t.IsSuspended), _tabs.Count(t => t.View is null));
}
