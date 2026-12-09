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
        ThemeManager.StyleTitleBar(win);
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

    /// <summary>Temas (como en Opera): claro/oscuro/automático, paleta de colores, color de acento e imagen de fondo.</summary>
    public static void Themes(Window owner)
    {
        var win = Base(owner, "Temas y fondos", 560, 600);
        win.ResizeMode = ResizeMode.NoResize;
        win.SizeToContent = SizeToContent.Height;
        System.Windows.Media.Brush Br(string c) => (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(c)!;
        TextBlock Head(string t, double top)
        {
            var l = new TextBlock { Text = t, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, top, 0, 8) };
            l.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return l;
        }
        TextBlock Note(string t)
        {
            var l = new TextBlock { Text = t, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            l.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
            return l;
        }
        var cards = new List<(Border Bd, string Id)>();
        void Paint()
        {
            foreach (var (bd, id) in cards) bd.BorderBrush = id == App.Settings.ThemeId ? (System.Windows.Media.Brush)Application.Current.FindResource("AccentBrush") : Br("#00000000");
        }
        void Choose(string id)
        {
            App.Settings.ThemeId = id;
            ThemeManager.Apply(id, App.Settings.Accent);
            Paint();
        }
        Button Card(string id, string name, FrameworkElement preview)
        {
            var label = new TextBlock { Text = name, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var bd = new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(10), Padding = new Thickness(4), Child = new StackPanel { Children = { preview, label } } };
            cards.Add((bd, id));
            var b = new Button { Margin = new Thickness(3), Cursor = Cursors.Hand, Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0), Content = bd };
            b.Template = (ControlTemplate)XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><ContentPresenter/></ControlTemplate>");
            AutomationProperties.SetAutomationId(b, "Theme_" + id);
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => Choose(id);
            return b;
        }
        FrameworkElement Mini(Theme t)
        {
            // Vista en miniatura: barra de pestañas, página y un botón con el color de acento.
            var g = new Grid { Width = 96, Height = 62 };
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) });
            g.RowDefinitions.Add(new RowDefinition());
            var top = new Border { Background = Br(t.Surface) };
            top.Child = new Border { Background = Br(t.TabActive), Width = 30, Height = 8, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(6, 0, 0, 0) };
            var page = new Border { Background = Br(t.Bg) };
            page.Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = {
                new Border { Background = Br(t.Surface), Height = 8, Width = 56, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 0, 5) },
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = {
                    new Border { Background = Br(t.Accent), Width = 14, Height = 10, CornerRadius = new CornerRadius(3), Margin = new Thickness(2) },
                    new Border { Background = Br(t.TabActive), Width = 14, Height = 10, CornerRadius = new CornerRadius(3), Margin = new Thickness(2) },
                    new Border { Background = Br(t.TabActive), Width = 14, Height = 10, CornerRadius = new CornerRadius(3), Margin = new Thickness(2) } } } } };
            Grid.SetRow(page, 1);
            g.Children.Add(top); g.Children.Add(page);
            return new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = g };
        }
        void Section(IEnumerable<Theme> list, WrapPanel into)
        {
            foreach (var t in list) into.Children.Add(Card(t.Id, t.Name, Mini(t)));
        }

        // «Automático» muestra mitad oscuro y mitad claro.
        var auto = new Grid { Width = 96, Height = 62 };
        auto.ColumnDefinitions.Add(new ColumnDefinition()); auto.ColumnDefinitions.Add(new ColumnDefinition());
        var half1 = new Border { Background = Br(ThemeManager.Find("nova-dark").Bg) };
        var half2 = new Border { Background = Br(ThemeManager.Find("nova-light").Bg) };
        Grid.SetColumn(half2, 1);
        auto.Children.Add(half1); auto.Children.Add(half2);
        var autoCard = Card(ThemeManager.SystemId, "Automático", new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = auto });

        var darkP = new WrapPanel(); var lightP = new WrapPanel();
        darkP.Children.Add(autoCard);
        Section(ThemeManager.All.Where(t => t.Dark), darkP);
        Section(ThemeManager.All.Where(t => !t.Dark), lightP);

        // Color de acento.
        var accentRow = new WrapPanel();
        Button Dot(string? color, string tip)
        {
            var inner = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(2),
                Background = color is null ? (System.Windows.Media.Brush)Application.Current.FindResource("SurfaceBrush") : Br(color) };
            if (color is null) inner.Child = new TextBlock { Text = "∅", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 13, Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("TextBrush") };
            var b = new Button { Margin = new Thickness(2, 0, 4, 0), Cursor = Cursors.Hand, ToolTip = tip, Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0), Content = inner };
            b.Template = (ControlTemplate)XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><ContentPresenter/></ControlTemplate>");
            AutomationProperties.SetName(b, tip);
            b.Click += (_, _) => { App.Settings.Accent = color; ThemeManager.Apply(App.Settings.ThemeId, color); };
            return b;
        }
        accentRow.Children.Add(Dot(null, "Color del tema"));
        foreach (var c in WorkspaceService.Palette) accentRow.Children.Add(Dot(c, c));

        // Imagen de fondo de la página de nueva pestaña.
        var wallStatus = new TextBlock { FontSize = 12, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        wallStatus.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
        void WallText() => wallStatus.Text = string.IsNullOrEmpty(App.Settings.Wallpaper) ? "Sin imagen de fondo" : "Imagen de fondo activa";
        WallText();
        var pick = new Button { Content = "Elegir imagen…", Padding = new Thickness(14, 5, 14, 5) };
        AutomationProperties.SetAutomationId(pick, "Theme_PickWallpaper");
        var clear = new Button { Content = "Quitar", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(8, 0, 0, 0) };
        var wallErr = new TextBlock { Foreground = System.Windows.Media.Brushes.IndianRed, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
        pick.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Imagen de fondo", Filter = "Imágenes|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif|Todos los archivos|*.*" };
            if (dlg.ShowDialog(win) != true) return;
            try { App.Settings.Wallpaper = ThemeManager.ImportWallpaper(dlg.FileName); wallErr.Text = ""; WallText(); ThemeManager.Apply(App.Settings.ThemeId, App.Settings.Accent); }
            catch (Exception ex) { wallErr.Text = "No se pudo usar esa imagen: " + ex.Message; }
        };
        clear.Click += (_, _) =>
        {
            App.Settings.Wallpaper = "";
            try { System.IO.File.Delete(System.IO.Path.Combine(NovaExplorer.Core.AppPaths.DataDir, "wallpaper.jpg")); } catch { }
            WallText(); ThemeManager.Apply(App.Settings.ThemeId, App.Settings.Accent);
        };
        var wallRow = new StackPanel { Orientation = Orientation.Horizontal, Children = { pick, clear, wallStatus } };

        var close = new Button { Content = "Cerrar", Padding = new Thickness(18, 5, 18, 5), IsCancel = true, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var panel = new StackPanel { Margin = new Thickness(16), Children = {
            Head("Oscuros", 0), darkP, Head("Claros", 12), lightP,
            Head("Color de acento", 12), accentRow,
            Head("Imagen de fondo", 14), wallRow, wallErr,
            Note("«Automático» sigue el modo claro u oscuro de Windows. La imagen se muestra en la página de nueva pestaña."),
            close } };
        Paint();
        win.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        win.MaxHeight = 760;
        win.ShowDialog();
    }

    /// <summary>Iconos que se pueden elegir para un workspace: glifos de Segoe Fluent Icons (zona privada Unicode) y emojis.</summary>
    public static readonly string[] WorkspaceIcons =
    [
        "\uE80F", "\uE821", "\uE774", "\uE719", "\uE7FC", "\uE706", "\uE715", "\uE716", "\uE734", "\uE735", "\uE7C3", "\uE8A5",
        "\uE838", "\uE767", "\uE722", "\uE8F1", "\uE8D6", "\uE943", "\uE890", "\uE9D9", "\uE7B8", "\uE8EF", "\uE713", "\uE8B7",
        "\uE945", "\uE787", "\uE8C8", "\uE7EE", "\uEA8A", "\uE8F9", "\uE72D", "\uE81D",
        "🏠", "💼", "🎮", "🛒", "📚", "🎵", "🎬", "✈️", "💡", "❤️", "🔥", "🎓", "🧪", "💻", "📷", "🍳", "🏋️", "💰", "🌍", "🚀", "🎨", "🧠", "☕", "🐱",
        "😀", "😎", "🤓", "🥳", "😴", "🤖", "👻", "👽", "💀", "🦄", "🐶", "🦊", "🐼", "🐧", "🦋", "🐢", "🌸", "🌻", "🌲", "🌈", "⭐", "🌙", "☀️", "⚡",
        "🍕", "🍔", "🍣", "🍩", "🍎", "🍺", "🎂", "🎁", "🏆", "⚽", "🏀", "🎯", "🎲", "🎸", "🎧", "🎤", "📱", "⌚", "📺", "🔧", "🔒", "🔑", "📌", "📅",
        "🏢", "🏫", "🏥", "🚗", "🚲", "🚂", "⛵", "🗺️", "🧭", "📈", "📝", "✅", "💬", "📧", "🛠️", "🧩",
    ];

    /// <summary>La fuente adecuada para un icono de workspace: Fluent para glifos, Segoe UI Emoji para emojis.</summary>
    public static System.Windows.Media.FontFamily GlyphFont(string glyph) =>
        glyph.Length > 0 && glyph[0] >= '\uE000' && glyph[0] <= '\uF8FF'
            ? new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets")
            : new System.Windows.Media.FontFamily("Segoe UI Emoji");

    /// <summary>Crear o editar un workspace: nombre, icono y color. Devuelve null si se cancela.</summary>
    public static (string Name, string Glyph, string Color)? WorkspaceEditor(Window owner, string title, string name, string glyph, string color)
    {
        var win = Base(owner, title, 470, 300);
        win.ResizeMode = ResizeMode.NoResize;
        win.SizeToContent = SizeToContent.Height;
        TextBlock Label(string t, double top)
        {
            var l = new TextBlock { Text = t, Margin = new Thickness(0, top, 0, 6) };
            l.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return l;
        }
        var box = new TextBox { Text = name, Style = (Style)Application.Current.FindResource("AddressBox"), Height = 32 };
        AutomationProperties.SetAutomationId(box, "WsEdit_Name");
        var err = new TextBlock { Foreground = System.Windows.Media.Brushes.IndianRed, Margin = new Thickness(0, 6, 0, 0), FontSize = 12 };

        var chosenGlyph = glyph; var chosenColor = color;
        var style = App.Settings.EmojiStyle;
        var cells = new List<(Border Bd, string G)>();
        var colorButtons = new List<(Button B, string C)>();
        var hover = (System.Windows.Media.Brush)Application.Current.FindResource("HoverBrush");
        System.Windows.Media.Brush Brush(string c) => (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(c)!;
        bool IsFluent(string g) => !EmojiRenderer.IsEmoji(g);
        FrameworkElement Visual(string g, double size)
        {
            if (IsFluent(g)) return new TextBlock { Text = g, FontFamily = GlyphFont(g), FontSize = size, Foreground = Brush(chosenColor), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (EmojiRenderer.TryGet(g, style) is { } bmp)
            {
                var img = new System.Windows.Controls.Image { Source = bmp, Width = size + 6, Height = size + 6 };
                System.Windows.Media.RenderOptions.SetBitmapScalingMode(img, System.Windows.Media.BitmapScalingMode.HighQuality);
                return img;
            }
            // Mientras se dibuja en color se muestra la versión de una sola tinta.
            var tb = new TextBlock { Text = g, FontFamily = GlyphFont(g), FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return tb;
        }
        var preview = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 10, 0) };
        preview.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        AutomationProperties.SetAutomationId(preview, "WsEdit_Preview");
        var emojiBox = new TextBox { Style = (Style)Application.Current.FindResource("AddressBox"), Width = 110, Height = 32, FontSize = 16, FontFamily = new System.Windows.Media.FontFamily("Segoe UI Emoji"), ToolTip = "Escribe o pega cualquier emoji (Win + . abre el panel de emojis de Windows)" };
        AutomationProperties.SetAutomationId(emojiBox, "WsEdit_Emoji");
        var settingBox = false;

        async Task LoadColorAsync(IEnumerable<string> list)
        {
            var imgs = await EmojiRenderer.GetAsync(list.Where(EmojiRenderer.IsEmoji), style);
            foreach (var (bd, g) in cells) if (imgs.ContainsKey(g)) bd.Child = Visual(g, 22);
            Paint();
        }

        void Paint()
        {
            foreach (var (bd, g) in cells)
            {
                var sel = g == chosenGlyph;
                bd.BorderBrush = sel ? Brush(chosenColor) : System.Windows.Media.Brushes.Transparent;
                bd.Background = sel ? hover : System.Windows.Media.Brushes.Transparent;
                if (bd.Child is TextBlock tb && IsFluent(g)) tb.Foreground = Brush(chosenColor);
            }
            foreach (var (b, c) in colorButtons) ((Border)b.Content).BorderBrush = c == chosenColor ? (System.Windows.Media.Brush)Application.Current.FindResource("TextBrush") : System.Windows.Media.Brushes.Transparent;
            preview.Child = Visual(chosenGlyph, 26);
            if (EmojiRenderer.IsEmoji(chosenGlyph) && EmojiRenderer.TryGet(chosenGlyph, style) is null)
            {
                var wanted = chosenGlyph;
                _ = win.Dispatcher.InvokeAsync(async () =>
                {
                    var r = await EmojiRenderer.GetAsync([wanted], style);
                    if (r.ContainsKey(wanted) && chosenGlyph == wanted) preview.Child = Visual(wanted, 26);
                });
            }
        }

        var icons = new WrapPanel { Width = 396 };
        for (var i = 0; i < WorkspaceIcons.Length; i++)
        {
            var g = WorkspaceIcons[i];
            var bd = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2), Child = Visual(g, 20), Width = 42, Height = 42 };
            var b = new Button { Width = 44, Height = 44, Margin = new Thickness(1), Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = Cursors.Hand, Content = bd };
            b.Template = (ControlTemplate)XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><ContentPresenter/></ControlTemplate>");
            AutomationProperties.SetAutomationId(b, "WsIcon_" + i);
            b.Click += (_, _) => { chosenGlyph = g; settingBox = true; emojiBox.Text = ""; settingBox = false; Paint(); };
            cells.Add((bd, g));
            icons.Children.Add(b);
        }
        var colors = new WrapPanel();
        for (var i = 0; i < WorkspaceService.Palette.Length; i++)
        {
            var c = WorkspaceService.Palette[i];
            var b = new Button { Width = 34, Height = 34, Margin = new Thickness(2, 0, 6, 0), Cursor = Cursors.Hand,
                Content = new Border { CornerRadius = new CornerRadius(17), BorderThickness = new Thickness(2.5), Background = Brush(c), Width = 30, Height = 30 } };
            b.Template = (ControlTemplate)XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><ContentPresenter/></ControlTemplate>");
            AutomationProperties.SetAutomationId(b, "WsColor_" + i);
            b.Click += (_, _) => { chosenColor = c; Paint(); };
            colorButtons.Add((b, c));
            colors.Children.Add(b);
        }
        // Un emoji propio (que no está en la lista) se muestra en el cuadro de texto.
        if (!WorkspaceIcons.Contains(chosenGlyph) && EmojiRenderer.IsEmoji(chosenGlyph)) { settingBox = true; emojiBox.Text = chosenGlyph; settingBox = false; }
        else if (!WorkspaceIcons.Contains(chosenGlyph)) chosenGlyph = WorkspaceIcons[0];
        emojiBox.TextChanged += (_, _) =>
        {
            if (settingBox) return;
            var g = EmojiRenderer.FirstElement(emojiBox.Text);
            if (g.Length == 0) return;
            chosenGlyph = g; Paint();
        };

        var styleBox = new ComboBox { Width = 150, Height = 30, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), ToolTip = "Aspecto de los emojis" };
        styleBox.Items.Add("Emojis de Windows"); styleBox.Items.Add("Emojis de Google (Noto)");
        styleBox.SelectedIndex = style == "noto" ? 1 : 0;
        AutomationProperties.SetAutomationId(styleBox, "WsEdit_Style");
        styleBox.SelectionChanged += (_, _) =>
        {
            var ns = styleBox.SelectedIndex == 1 ? "noto" : "windows";
            if (ns == style) return;
            style = ns; App.Settings.EmojiStyle = ns;
            foreach (var (bd, g) in cells) if (EmojiRenderer.IsEmoji(g)) bd.Child = Visual(g, 22);
            Paint();
            _ = LoadColorAsync(WorkspaceIcons);
        };
        var emojiRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Children = { preview, emojiBox, styleBox } };
        var hint = new TextBlock { Text = "Escribe o pega cualquier emoji. Win + . abre el panel de emojis de Windows.", FontSize = 11, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
        Paint();
        win.Loaded += (_, _) => _ = LoadColorAsync(WorkspaceIcons.Append(chosenGlyph));

        (string, string, string)? result = null;
        var ok = new Button { Content = "Guardar", Padding = new Thickness(16, 5, 16, 5), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetAutomationId(ok, "WsEdit_Ok");
        var cancel = new Button { Content = "Cancelar", Padding = new Thickness(16, 5, 16, 5), IsCancel = true };
        ok.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(box.Text)) { err.Text = "Escribe un nombre para el workspace."; return; }
            result = (box.Text.Trim(), chosenGlyph, chosenColor); win.Close();
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), Children = { ok, cancel } };
        var panel = new StackPanel { Margin = new Thickness(16), Children = { Label("Nombre", 0), box, err, Label("Icono", 10), new ScrollViewer { Content = icons, MaxHeight = 236, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, emojiRow, hint, Label("Color", 10), colors, buttons } };
        win.Content = panel;
        win.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        win.ShowDialog();
        return result;
    }
}
