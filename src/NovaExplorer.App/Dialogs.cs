using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using NovaExplorer.Core.Services;

namespace NovaExplorer.App;

/// <summary>Ventanas auxiliares construidas en código (pedir un texto, buscar pestañas, editar atajos).</summary>
public static class Dialogs
{
    private static Window Base(Window owner, string title, double w, double h)
    {
        var win = new Window
        {
            Owner = owner, Title = title, Width = w, Height = h, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        win.SetResourceReference(Control.BackgroundProperty, "BgBrush");
        return win;
    }

    public static string? Prompt(Window owner, string title, string label, string initial)
    {
        var win = Base(owner, title, 380, 160);
        win.ResizeMode = ResizeMode.NoResize;
        var box = new TextBox { Text = initial, Style = (Style)Application.Current.FindResource("AddressBox"), Height = 32, Margin = new Thickness(0, 6, 0, 12) };
        AutomationProperties.SetAutomationId(box, "PromptBox");
        var ok = new Button { Content = "Aceptar", Padding = new Thickness(16, 5, 16, 5), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancelar", Padding = new Thickness(16, 5, 16, 5), IsCancel = true };
        string? result = null;
        ok.Click += (_, _) => { result = box.Text; win.Close(); };
        var lbl = new TextBlock { Text = label };
        lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } };
        win.Content = new StackPanel { Margin = new Thickness(16), Children = { lbl, box, buttons } };
        win.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        win.ShowDialog();
        return result;
    }

    private const string ItemXaml = """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
          <DockPanel Margin="2,4">
            <Image Source="{Binding Tab.Favicon}" Width="16" Height="16" Margin="0,0,10,0" DockPanel.Dock="Left"/>
            <StackPanel>
              <TextBlock Text="{Binding Tab.Title}" FontSize="13.5" TextTrimming="CharacterEllipsis"/>
              <TextBlock FontSize="11.5" Opacity="0.65" TextTrimming="CharacterEllipsis">
                <Run Text="{Binding Workspace, Mode=OneWay}"/><Run Text=" · "/><Run Text="{Binding Tab.Url, Mode=OneWay}"/>
              </TextBlock>
            </StackPanel>
          </DockPanel>
        </DataTemplate>
        """;

    public static void TabSearch(Window owner, List<TabEntry> all, Action<TabModel> pick)
    {
        var win = Base(owner, "Buscar en pestañas", 560, 420);
        win.WindowStyle = WindowStyle.ToolWindow;
        var box = new TextBox { Style = (Style)Application.Current.FindResource("AddressBox"), Height = 34, Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetAutomationId(box, "TabSearchBox");
        var list = new ListBox { BorderThickness = new Thickness(0), ItemTemplate = (DataTemplate)XamlReader.Parse(ItemXaml) };
        list.SetResourceReference(Control.BackgroundProperty, "SurfaceBrush");
        list.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        AutomationProperties.SetAutomationId(list, "TabSearchList");

        void Refresh() =>
            list.ItemsSource = TabSearch(all, box.Text);
        static List<TabEntry> TabSearch(List<TabEntry> all, string q) =>
            NovaExplorer.Core.Services.TabSearch.Filter(all, q, e => e.Tab.Title, e => e.Tab.Url).ToList();

        void Choose()
        {
            if (list.SelectedItem is not TabEntry e) return;
            win.Close();
            pick(e.Tab);
        }

        box.TextChanged += (_, _) => { Refresh(); if (list.Items.Count > 0) list.SelectedIndex = 0; };
        box.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Down: list.SelectedIndex = Math.Min(list.SelectedIndex + 1, list.Items.Count - 1); e.Handled = true; break;
                case Key.Up: list.SelectedIndex = Math.Max(list.SelectedIndex - 1, 0); e.Handled = true; break;
                case Key.Enter: Choose(); e.Handled = true; break;
                case Key.Escape: win.Close(); e.Handled = true; break;
            }
        };
        list.MouseDoubleClick += (_, _) => Choose();
        var dock = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(box, Dock.Top);
        dock.Children.Add(box);
        dock.Children.Add(list);
        win.Content = dock;
        Refresh();
        list.SelectedIndex = 0;
        win.Loaded += (_, _) => box.Focus();
        win.Show();
    }

    public static void Shortcuts(Window owner)
    {
        var win = Base(owner, "Atajos de teclado", 520, 560);
        var panel = new StackPanel { Margin = new Thickness(14) };
        var status = new TextBlock { Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        status.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
        var boxes = new Dictionary<string, TextBox>();

        foreach (var (action, info) in ShortcutMap.Actions)
        {
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            var name = new TextBlock { Text = info.Label, VerticalAlignment = VerticalAlignment.Center };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var a = action;
            var box = new TextBox { Text = ShortcutMap.Display(App.Shortcuts.Get(a)), IsReadOnly = true, Tag = "capture", Padding = new Thickness(6, 3, 6, 3), Cursor = Cursors.Hand };
            AutomationProperties.SetAutomationId(box, "Shortcut_" + a);
            box.ToolTip = "Haz clic y pulsa la nueva combinación (Supr: restablecer)";
            box.PreviewKeyDown += (_, e) =>
            {
                e.Handled = true;
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key == Key.Delete) { App.Shortcuts.Set(a, ShortcutMap.Actions[a].Default); box.Text = ShortcutMap.Display(App.Shortcuts.Get(a)); status.Text = "Restablecido."; return; }
                var combo = MainWindow.ComboFor(key, Keyboard.Modifiers);
                if (combo is null) return;   // solo modificadores: se espera la tecla
                var hasMod = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) || combo is "f5" or "f12";
                if (!hasMod) { status.Text = "Usa Ctrl o Alt junto con la tecla (o una tecla F)."; return; }
                if (App.Shortcuts.Conflict(a, combo) is { } other)
                {
                    status.Text = $"{ShortcutMap.Display(combo)} ya la usa «{ShortcutMap.Actions[other].Label}». Cámbiala primero.";
                    return;
                }
                App.Shortcuts.Set(a, combo);
                box.Text = ShortcutMap.Display(combo);
                status.Text = "Guardado. Las pestañas ya abiertas lo aplican al instante en la página principal.";
            };
            Grid.SetColumn(box, 1);
            row.Children.Add(name);
            row.Children.Add(box);
            boxes[a] = box;
            panel.Children.Add(row);
        }

        var reset = new Button { Content = "Restablecer todos", Padding = new Thickness(14, 5, 14, 5), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        reset.Click += (_, _) =>
        {
            App.Shortcuts.ResetAll();
            foreach (var (a, b) in boxes) b.Text = ShortcutMap.Display(App.Shortcuts.Get(a));
            status.Text = "Todos los atajos restablecidos.";
        };
        panel.Children.Add(reset);
        panel.Children.Add(status);
        win.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        win.Show();
    }

    public static void Sync(Window owner)
    {
        var win = Base(owner, "Sincronización", 520, 440);
        var panel = new StackPanel { Margin = new Thickness(16) };
        TextBlock Label(string t, double top = 10)
        {
            var l = new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 4) };
            l.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return l;
        }
        var intro = Label("Sincroniza marcadores, accesos rápidos, apps de la barra lateral, sitios permitidos del bloqueador y algunos ajustes entre tus PC usando una carpeta que ya compartas (OneDrive, Dropbox, Syncthing…). Los archivos van cifrados con tu contraseña; no se sincronizan historial, pestañas abiertas ni cookies.", 0);
        panel.Children.Add(intro);

        panel.Children.Add(Label("Carpeta compartida"));
        var folderRow = new DockPanel();
        var browse = new Button { Content = "Examinar…", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0) };
        DockPanel.SetDock(browse, Dock.Right);
        var folder = new TextBox { Text = SyncManager.Folder ?? "", Padding = new Thickness(6, 4, 6, 4) };
        AutomationProperties.SetAutomationId(folder, "Sync_Folder");
        folderRow.Children.Add(browse); folderRow.Children.Add(folder);
        panel.Children.Add(folderRow);
        browse.Click += (_, _) =>
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = "Carpeta de sincronización" };
            if (d.ShowDialog(win) == true) folder.Text = d.FolderName;
        };

        panel.Children.Add(Label("Contraseña de cifrado (la misma en todos tus dispositivos)"));
        var pass = new PasswordBox { Padding = new Thickness(6, 4, 6, 4) };
        AutomationProperties.SetAutomationId(pass, "Sync_Password");
        if (SyncManager.Configured) pass.Password = SyncManager.Password ?? "";
        panel.Children.Add(pass);
        var warn = Label("Si la pierdes no hay forma de recuperar los datos de la carpeta. Una contraseña distinta en otro dispositivo se detecta al sincronizar.", 4);
        warn.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
        warn.FontSize = 12;
        panel.Children.Add(warn);

        var status = new TextBlock { Margin = new Thickness(0, 14, 0, 0), TextWrapping = TextWrapping.Wrap };
        status.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
        AutomationProperties.SetAutomationId(status, "Sync_Status");
        void ShowLast() => status.Text = SyncManager.Configured
            ? (SyncManager.LastSync is { } t ? $"Última sincronización: {t:g}. Se repite cada 10 minutos y al cerrar." : "Activada; aún no se ha sincronizado.")
            : "Desactivada.";
        ShowLast();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        var save = new Button { Content = "Activar y sincronizar", Padding = new Thickness(14, 5, 14, 5) };
        var off = new Button { Content = "Desactivar", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(8, 0, 0, 0) };
        AutomationProperties.SetAutomationId(save, "Sync_Run");
        buttons.Children.Add(save); buttons.Children.Add(off);
        panel.Children.Add(buttons);
        panel.Children.Add(status);

        save.Click += async (_, _) =>
        {
            var f = folder.Text.Trim();
            if (f.Length == 0 || !Directory.Exists(f)) { status.Text = "Elige una carpeta que exista."; return; }
            if (pass.Password.Length < 8) { status.Text = "Usa una contraseña de al menos 8 caracteres."; return; }
            save.IsEnabled = false; status.Text = "Sincronizando…";
            if (f != SyncManager.Folder || pass.Password != SyncManager.Password) SyncManager.Configure(f, pass.Password);
            var (r, err) = await SyncManager.RunAsync();
            save.IsEnabled = true;
            if (err is not null)
            {
                if (err.Contains("contraseña", StringComparison.OrdinalIgnoreCase)) SyncManager.Disable();
                status.Text = err;
                return;
            }
            status.Text = $"Listo. Otros dispositivos leídos: {r!.Remotes}" + (r.Unreadable > 0 ? $" ({r.Unreadable} ilegibles)" : "")
                + $". Nuevos: {r.Added}, quitados: {r.Removed}, modificados: {r.Changed}.";
        };
        off.Click += (_, _) => { SyncManager.Disable(); pass.Password = ""; ShowLast(); };

        win.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        win.Show();
    }

    public static void AriaSettings(Window owner, Action changed)
    {
        var win = Base(owner, "Ajustes de Aria", 520, 520);
        var panel = new StackPanel { Margin = new Thickness(16) };
        TextBlock Label(string t, double top = 10, bool dim = false)
        {
            var l = new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 4) };
            l.SetResourceReference(TextBlock.ForegroundProperty, dim ? "SubTextBrush" : "TextBrush");
            if (dim) l.FontSize = 12;
            return l;
        }
        var local = new RadioButton { Content = "Local con Ollama (recomendado: nada sale de tu equipo)", IsChecked = App.Settings.AriaProvider == "local", Margin = new Thickness(0, 0, 0, 4) };
        var cloud = new RadioButton { Content = "Proveedor gratuito en la nube (opcional)", IsChecked = App.Settings.AriaProvider == "cloud" };
        local.SetResourceReference(Control.ForegroundProperty, "TextBrush"); cloud.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        AutomationProperties.SetAutomationId(cloud, "Aria_Cloud");
        panel.Children.Add(local); panel.Children.Add(cloud);

        var box = new StackPanel { Margin = new Thickness(18, 4, 0, 0) };
        box.Children.Add(Label("Proveedor", 4));
        var preset = new ComboBox { Margin = new Thickness(0, 0, 0, 2) };
        foreach (var p in NovaExplorer.Core.Ai.CloudPresets.All) preset.Items.Add(p.Name);
        preset.Items.Add("Otro (compatible con OpenAI)");
        box.Children.Add(preset);
        var help = Label("", 2, true); box.Children.Add(help);
        box.Children.Add(Label("Dirección de la API", 6));
        var url = new TextBox { Text = App.Settings.CloudUrl, Padding = new Thickness(6, 4, 6, 4) }; box.Children.Add(url);
        box.Children.Add(Label("Clave de API"));
        var key = new PasswordBox { Padding = new Thickness(6, 4, 6, 4), Password = AriaPanel.CloudKey ?? "" }; box.Children.Add(key);
        box.Children.Add(Label("Modelo"));
        var model = new TextBox { Text = App.Settings.CloudModel, Padding = new Thickness(6, 4, 6, 4) }; box.Children.Add(model);
        var consent = new CheckBox { Content = "Entiendo que el texto de las páginas y mis mensajes se envían a ese servicio", IsChecked = App.Settings.CloudConsent, Margin = new Thickness(0, 12, 0, 0) };
        consent.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        AutomationProperties.SetAutomationId(consent, "Aria_Consent");
        box.Children.Add(consent);
        box.Children.Add(Label("La clave se guarda cifrada con tu usuario de Windows y no se sincroniza. Los modelos y límites gratuitos los define el proveedor y pueden cambiar; revisa que tu cuenta no tenga cobro activado.", 6, true));
        panel.Children.Add(box);

        preset.SelectionChanged += (_, _) =>
        {
            var i = preset.SelectedIndex;
            if (i >= 0 && i < NovaExplorer.Core.Ai.CloudPresets.All.Length)
            {
                var p = NovaExplorer.Core.Ai.CloudPresets.All[i];
                url.Text = p.Url; model.Text = p.DefaultModel; help.Text = "Clave en: " + p.KeyHelp;
            }
            else help.Text = "";
        };
        var idx = Array.FindIndex(NovaExplorer.Core.Ai.CloudPresets.All, p => p.Url == App.Settings.CloudUrl);
        preset.SelectedIndex = idx >= 0 ? idx : App.Settings.CloudUrl.Length > 0 ? NovaExplorer.Core.Ai.CloudPresets.All.Length : 0;
        if (idx < 0 && App.Settings.CloudUrl.Length > 0) { url.Text = App.Settings.CloudUrl; model.Text = App.Settings.CloudModel; }
        box.IsEnabled = cloud.IsChecked == true;
        cloud.Checked += (_, _) => box.IsEnabled = true;
        cloud.Unchecked += (_, _) => box.IsEnabled = false;

        var status = Label("", 10, true);
        var save = new Button { Content = "Guardar", Padding = new Thickness(18, 5, 18, 5), Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(save, "Aria_Save");
        save.Click += (_, _) =>
        {
            if (cloud.IsChecked == true)
            {
                if (!Uri.TryCreate(url.Text.Trim(), UriKind.Absolute, out var u) || u.Scheme != "https") { status.Text = "La dirección debe empezar por https://"; return; }
                if (key.Password.Length < 8) { status.Text = "Pega la clave de API del proveedor."; return; }
                if (model.Text.Trim().Length == 0) { status.Text = "Indica un modelo."; return; }
                if (consent.IsChecked != true) { status.Text = "Marca la casilla para confirmar que aceptas enviar texto a ese servicio."; return; }
                App.Settings.CloudUrl = url.Text.Trim(); App.Settings.CloudModel = model.Text.Trim();
                App.Settings.Set("aria_cloud_key", SyncManager.Protect(key.Password));
                App.Settings.CloudConsent = true;
                App.Settings.AriaProvider = "cloud";
            }
            else App.Settings.AriaProvider = "local";
            changed();
            win.Close();
        };
        panel.Children.Add(save); panel.Children.Add(status);
        win.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        win.Show();
    }
}
