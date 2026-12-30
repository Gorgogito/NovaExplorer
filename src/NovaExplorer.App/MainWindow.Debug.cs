#if DEBUG
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace NovaExplorer.App;

// Solo en compilaciones Debug: permite a las pruebas automáticas dar órdenes sin teclado simulado.
// Se activa con NOVA_TEST_CMDS=<archivo de órdenes>; el estado se escribe en <archivo>.state.json.
public partial class MainWindow
{
    private int _cmdLines;
    private static bool _hookTaken;

    private void StartTestHook()
    {
        var path = Environment.GetEnvironmentVariable("NOVA_TEST_CMDS");
        if (string.IsNullOrEmpty(path) || _hookTaken) return;
        _hookTaken = true;   // solo la primera ventana lee las órdenes
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        t.Tick += async (_, _) =>
        {
            if (!File.Exists(path)) return;
            string[] lines;
            try { lines = File.ReadAllLines(path); } catch (IOException) { return; }
            while (_cmdLines < lines.Length)
            {
                var line = lines[_cmdLines++].Trim();
                if (line.Length > 0) await RunTestCommand(line, path + ".state.json");
            }
        };
        t.Start();
    }

    private async Task RunTestCommand(string line, string statePath)
    {
        var p = line.Split(' ', 3);
        string? result = null;
        TabModel? Tab(int i) => i >= 0 && i < _tabs.Count ? _tabs[i] : null;
        try
        {
            switch (p[0])
            {
                case "key": HandleShortcut(p[1]); break;
                case "ws": SwitchWorkspace(_workspaces.First(w => w.Name == p[1])); break;
                case "open": await AddTabAsync(p.Length > 1 ? p[1] : null); break;
                case "select": TabStrip.SelectedItem = Tab(int.Parse(p[1])); break;
                case "close": CloseTab(Tab(int.Parse(p[1]))!); break;
                case "pin": TogglePin(Tab(int.Parse(p[1]))!); break;
                case "newgroup":
                {
                    var tab = Tab(int.Parse(p[1]))!;
                    var info = App.Workspaces.AddGroup(tab.WorkspaceId, p[2]);
                    _groups.Add(ToModel(info));
                    SetGroup(tab, info.Id);
                    AfterGroupChange();
                    break;
                }
                case "addgroup":
                {
                    var g = _groups.First(g => g.Name == p[2]);
                    SetGroup(Tab(int.Parse(p[1]))!, g.Id);
                    AfterGroupChange();
                    break;
                }
                case "ungroup": RemoveFromGroup(Tab(int.Parse(p[1]))!); AfterGroupChange(); break;
                case "collapse":
                {
                    var g = _groups.First(g => g.Name == p[1]);
                    g.Collapsed = !g.Collapsed;
                    SaveGroup(g);
                    _tabView.Refresh();
                    break;
                }
                case "move": MoveToWorkspace(Tab(int.Parse(p[1]))!, _workspaces.First(w => w.Name == p[2])); break;
                case "dl": { var d = _downloads[int.Parse(p[2])]; if (p[1] == "pause") d.Pause(); else if (p[1] == "resume") d.Resume(); else d.Cancel(); break; }
                case "sweep": await SweepTabsAsync(); break;
                case "panel": TogglePanel(p[1] == "Aria" ? AriaApp : LoadApps().First(a => a.Name == p[1])); break;
                case "savesession": SaveSessionNow(); break;
                case "state": break;
                case "appjs": { var pp = line.Split(' ', 3); result = await _appViews[pp[1]].CoreWebView2.ExecuteScriptAsync(line[(pp[0].Length + pp[1].Length + 2)..]); break; }
                case "shortcuts": Dialogs.Shortcuts(this); break;
                case "syncdlg": Dialogs.Sync(this); break;
                case "wsnew": AddWorkspace_Click(this, new RoutedEventArgs()); break;
                case "wall": App.Settings.Wallpaper = p.Length > 1 ? ThemeManager.ImportWallpaper(line[5..]) : ""; ThemeManager.Apply(App.Settings.ThemeId, App.Settings.Accent); break;
                case "themes": Dialogs.Themes(this); break;
                case "theme": App.Settings.ThemeId = p[1]; ThemeManager.Apply(p[1], App.Settings.Accent); break;
                case "wsedit": EditWorkspace(_workspaces.First(w => w.Name == p[1])); break;
                case "js": result = await _current!.Core!.ExecuteScriptAsync(line[3..]); break;
                case "cdp": result = await _current!.Core!.CallDevToolsProtocolMethodAsync(p[1], p.Length > 2 ? p[2] : "{}"); break;
                case "suggest": await SuggestAsync(line[7..]); break;
                case "accept": AcceptSuggestion((SuggestionRow)SuggestList.Items[int.Parse(p[1])]!); break;
                case "drop": DropTab(Tab(int.Parse(p[1]))!, int.Parse(p[2])); break;
                case "library": { var w = new LibraryWindow(p[1] == "history" ? LibraryMode.History : LibraryMode.Bookmarks, this); w.Show(); if (p.Length > 2) w.Import(p[2]); break; }
                case "clear": { var v = p[2].Split(','); result = await ClearDataAsync(p[1] == "all" ? null : TimeSpan.FromHours(int.Parse(p[1])), v.Contains("history"), v.Contains("cache"), v.Contains("cookies")) ?? "ok"; break; }
                case "pick": _ = PickElementAsync(); break;
                case "allow": { var w = new BlockedWindow(this, _current!); w.Show(); await w.AllowAsync(_current!.Blocked.Entries.First(x => x.Host == p[1])); break; }
                case "unrule": await RemoveSiteRulesAsync(NovaExplorer.Core.AdBlock.CustomRules.ForSite(App.AdBlock.CustomText, CurrentHost!)); break;
                case "filters": { var w = FiltersWindow.Open(this); if (p.Length > 1) await w.SaveAsync(); break; }
                case "settings": SettingsWindow.Open(this); break;
                case "size": { var v = p[2].Split(','); Left = int.Parse(p[1]); Top = int.Parse(v[0]); Width = int.Parse(v[1]); Height = int.Parse(v[2]); break; }
                case "png":   // dibuja la interfaz (no el contenido web) en un archivo
                {
                    var el = (FrameworkElement)(p[1] == "suggest" ? SuggestPopup.Child : p[1] == "main" ? Content : OwnedWindows.Cast<Window>().Last(w => w.GetType().Name == p[1]).Content);
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)el.ActualWidth, (int)el.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    var v = new System.Windows.Media.DrawingVisual();
                    using (var dc = v.RenderOpen())
                    {
                        var r = new Rect(0, 0, el.ActualWidth, el.ActualHeight);
                        dc.DrawRectangle((System.Windows.Media.Brush)FindResource("BgBrush"), null, r);
                        dc.DrawRectangle(new System.Windows.Media.VisualBrush(el) { Stretch = System.Windows.Media.Stretch.None }, null, r);
                    }
                    bmp.Render(v);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using var f = File.Create(p[2]);
                    enc.Save(f);
                    break;
                }
                case "exit": Close(); return;
                case "go": Navigate(line[3..]); break;
                case "reload": Reload_Click(this, new RoutedEventArgs()); break;
                case "rename-ws": App.Workspaces.RenameWorkspace(_ws.Id, p[1]); break;
            }
        }
        catch (Exception ex) { File.WriteAllText(statePath + ".err", line + "\n" + ex); return; }
        await Task.Delay(300);
        var state = new
        {
            cmd = line, result,
            workspace = _ws.Name,
            workspaces = _workspaces.Select(w => w.Name),
            current = _current is null ? -1 : _tabs.IndexOf(_current),
            strip = _tabView.Cast<TabModel>().Select(t => _tabs.IndexOf(t)),
            tabs = _tabs.Select((t, i) => new
            {
                i, t.Title, t.Url, ws = _workspaces.FirstOrDefault(w => w.Id == t.WorkspaceId)?.Name, group = _groups.FirstOrDefault(g => g.Id == t.GroupId)?.Name,
                t.Pinned, t.IsSuspended, discarded = t.View is null,
            }),
            groups = _groups.Select(g => new { g.Name, g.Count, g.Collapsed, ws = _workspaces.FirstOrDefault(w => w.Id == g.WorkspaceId)?.Name }),
            appBlocked = _appGuards.ToDictionary(k => k.Key, v => v.Value.BlockedCount),
            downloads = _downloads.Select(d => new { d.FileName, d.Status, d.Percent, d.Live, d.Resumable, attached = d.View is not null }),
            downloadsText = DownloadsText.Text, downloadsOpen = DownloadsPopup.IsOpen, parked = _parkedViews.Count,
            suggestions = SuggestPopup.IsOpen ? SuggestList.Items.Cast<SuggestionRow>().Select(r => $"{r.Item?.Kind.ToString() ?? "-"}|{r.Title}|{r.Detail}") : null, address = AddressBar.Text, pos = new { Left, Top },
            bookmarks = App.Bookmarks.Search().Select(b => $"{b.Folder}|{b.Title}"),
            rules = App.AdBlock.CustomText, blocked = _current?.Blocked.Entries.Select(b => $"{b.Host}|{b.Type}|{b.Count}"), picking = _current?.Picking,
            fullScreen = _windowed is not null, bounds = new { ActualWidth, ActualHeight }, windowState = WindowState.ToString(), tabBar = TabBar.IsVisible, crashed = _current?.Crashed,
            history = App.History.Search().Select(h => h.Url),
            panel = PanelBorder.Visibility == Visibility.Visible ? _activeApp?.Name : null,
            stats = new { live = TabStats().Live, suspended = TabStats().Suspended, discarded = TabStats().Discarded },
        };
        File.WriteAllText(statePath, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
    }
}
#endif
