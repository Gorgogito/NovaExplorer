using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using NovaExplorer.Core.Services;

namespace NovaExplorer.App;

// Atajos de teclado configurables. Los de la página llegan por JS (con el token de sesión); los de WPF por PreviewKeyDown.
public partial class MainWindow
{
    private const string KeyForwardTemplate = """
        (function(){
          var wv=window.chrome&&window.chrome.webview;
          if(!wv) return;
          // Copia tomada antes que los scripts de la página: si esta sustituye postMessage no puede leer el token.
          var snap=__SNAP__, post=wv.postMessage.bind(wv);
          function has(c){
            try{ return !!wv.hostObjects.sync.nova.IsShortcut(c); }
            catch(x){ return snap.indexOf(c)>=0; }
          }
          window.addEventListener('keydown',function(e){
            if(!e.isTrusted) return;   // pulsación simulada por la página
            if(!(e.ctrlKey||e.altKey||/^F\d+$/.test(e.key))) return;
            var k=e.key===' '?'space':e.key.toLowerCase();
            if(k==='control'||k==='alt'||k==='shift'||k==='meta') return;
            var c=(e.ctrlKey?'ctrl+':'')+(e.altKey?'alt+':'')+(e.shiftKey?'shift+':'')+k;
            if(!has(c)) return;
            e.preventDefault(); e.stopPropagation();
            post({type:'key',t:'__T__',combo:c});
          },true);
        })();
        """;

    private static string KeyForwardScript() =>
        KeyForwardTemplate
            .Replace("__SNAP__", JsonSerializer.Serialize(ShortcutMap.Actions.Keys.Select(a => App.Shortcuts.Get(a)).ToArray()))
            .Replace("__T__", App.Token);

    public static bool IsShortcutCombo(string combo) =>
        App.Shortcuts.Resolve(combo) is not null || (combo.StartsWith("ctrl+") && combo.Length == 6 && combo[^1] is >= '1' and <= '9');

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Mientras se captura una combinación en el editor de atajos no se interpreta nada.
        if (Keyboard.FocusedElement is FrameworkElement { Tag: "capture" }) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape && _windowed is not null) { LeaveFullScreen(_current); e.Handled = true; return; }
        var combo = ComboFor(key, Keyboard.Modifiers);
        if (combo is not null && HandleShortcut(combo)) e.Handled = true;
    }

    public static string? ComboFor(Key key, ModifierKeys mods)
    {
        string name = key switch
        {
            Key.Tab => "tab",
            Key.Space => "space",
            Key.Delete => "delete",
            Key.F5 => "f5",
            Key.F12 => "f12",
            Key.Left => "arrowleft",
            Key.Right => "arrowright",
            Key.Up => "arrowup",
            Key.Down => "arrowdown",
            >= Key.A and <= Key.Z => key.ToString().ToLowerInvariant(),
            >= Key.D0 and <= Key.D9 => ((int)key - (int)Key.D0).ToString(),
            _ => "",
        };
        if (name == "") return null;
        var c = "";
        if (mods.HasFlag(ModifierKeys.Control)) c += "ctrl+";
        if (mods.HasFlag(ModifierKeys.Alt)) c += "alt+";
        if (mods.HasFlag(ModifierKeys.Shift)) c += "shift+";
        return c + name;
    }

    private bool HandleShortcut(string combo)
    {
        if (combo == "alt+d") combo = App.Shortcuts.Get("address");   // alias clásico
        switch (App.Shortcuts.Resolve(combo))
        {
            case "newtab": _ = AddTabAsync(null); return true;
            case "closetab": if (_current is not null) CloseTab(_current); return true;
            case "address": AddressBar.Focus(); AddressBar.SelectAll(); return true;
            case "nexttab": CycleTab(+1); return true;
            case "prevtab": CycleTab(-1); return true;
            case "private": OpenPrivateWindow(); return true;
            case "bookmark": ToggleBookmark(); return true;
            case "history": OpenLibrary(LibraryMode.History); return true;
            case "cleardata": ClearDataWindow.Open(this); return true;
            case "downloads": ToggleDownloads(); return true;
            case "bookmarks": OpenLibrary(LibraryMode.Bookmarks); return true;
            case "reopen": if (_closedTabs.Count > 0) _ = AddTabAsync(_closedTabs.Pop()); return true;
            case "reload": Reload_Click(this, new RoutedEventArgs()); return true;
            case "back": Back_Click(this, new RoutedEventArgs()); return true;
            case "forward": Forward_Click(this, new RoutedEventArgs()); return true;
            case "devtools": _current?.Core?.OpenDevToolsWindow(); return true;
            case "tabsearch": OpenTabSearch(); return true;
            case "sidebar": TogglePanel(null); return true;
            case "nextws": if (!_isPrivate) CycleWorkspace(+1); return true;
            case "prevws": if (!_isPrivate) CycleWorkspace(-1); return true;
            case "newgroup": if (!_isPrivate && _current is not null) NewGroupFor(_current); return true;
        }
        if (combo.StartsWith("ctrl+") && combo.Length == 6 && combo[^1] is >= '1' and <= '9')
        {
            var list = _tabView.Cast<TabModel>().ToList();
            if (list.Count == 0) return true;
            var n = combo[^1] - '0';
            TabStrip.SelectedItem = n == 9 ? list[^1] : list[Math.Min(n - 1, list.Count - 1)];
            return true;
        }
        return false;
    }

    private void CycleTab(int delta)
    {
        var list = _tabView.Cast<TabModel>().ToList();
        if (list.Count < 2) return;
        var i = list.IndexOf(_current!);
        TabStrip.SelectedItem = list[(i + delta + list.Count) % list.Count];
    }

    private void OpenTabSearch()
    {
        var entries = _tabs.Select(t => new TabEntry(t, _workspaces.FirstOrDefault(w => w.Id == t.WorkspaceId)?.Name ?? "")).ToList();
        Dialogs.TabSearch(this, entries, GoToTab);
    }

    /// <summary>Selecciona la pestaña, cambiando de workspace y desplegando su grupo si hace falta.</summary>
    private void GoToTab(TabModel t)
    {
        if (t.WorkspaceId != _ws.Id) { _ws = _workspaces.First(w => w.Id == t.WorkspaceId); RebuildRail(); _groupView.Refresh(); }
        if (_groups.FirstOrDefault(g => g.Id == t.GroupId) is { Collapsed: true } g) { g.Collapsed = false; SaveGroup(g); }
        _tabView.Refresh();
        TabStrip.SelectedItem = t;
    }
}

public sealed record TabEntry(TabModel Tab, string Workspace)
{
    public override string ToString() => $"{Tab.Title} ({Workspace})";
}
