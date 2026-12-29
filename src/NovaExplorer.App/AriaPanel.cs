using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using NovaExplorer.Core.Ai;

namespace NovaExplorer.App;

/// <summary>Panel de Aria: chat, resumen, explicación y traducción con un modelo local de Ollama. Nativo (sin WebView2 extra).</summary>
public sealed class AriaPanel : UserControl
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    private static Style PillStyle => (Style)Application.Current.FindResource("PillButton");

    private readonly Func<Task<(string Title, string Text)?>> _getPage;
    private readonly Func<Task<string>> _getSelection;
    private readonly OllamaClient _ollama;
    private AriaService _aria;
    private bool Cloud => App.Settings.AriaProvider == "cloud" && App.Settings.CloudConsent && CloudKey is not null;
    internal static string? CloudKey => SyncManager.Unprotect(App.Settings.Get("aria_cloud_key"));
    private readonly ComboBox _models = new() { MinWidth = 170 };
    private readonly ComboBox _lang = new() { Width = 90 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly Button _startBtn = new() { Style = PillStyle, Content = "Iniciar Ollama", Padding = new Thickness(10, 3, 10, 3), Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly StackPanel _messages = new();
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly CheckBox _usePage = new() { Content = "Usar la página como contexto", IsChecked = false, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBox _input = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 38, MaxHeight = 110, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8, 6, 8, 6) };
    private readonly Button _send = new() { Style = PillStyle, Content = "Enviar", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom };
    private readonly List<ChatMessage> _history = [];
    private CancellationTokenSource? _cts;
    private bool _streaming;

    public AriaPanel(Func<Task<(string Title, string Text)?>> getPage, Func<Task<string>> getSelection)
    {
        _getPage = getPage;
        _getSelection = getSelection;
        _ollama = new OllamaClient(Http, App.Settings.OllamaUrl);
        _aria = new AriaService(_ollama);
        ApplyProvider();
        Build();
        Loaded += async (_, _) => await RefreshModelsAsync();
    }

    private static TextBlock Label(string t, double size = 12, bool dim = false)
    {
        var tb = new TextBlock { Text = t, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
        tb.SetResourceReference(TextBlock.ForegroundProperty, dim ? "SubTextBrush" : "TextBrush");
        return tb;
    }

    private Button Quick(string text, string id, Func<Task> action)
    {
        var b = new Button { Style = PillStyle, Content = text, Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(0, 0, 6, 6) };
        AutomationProperties.SetAutomationId(b, id);
        b.Click += async (_, _) => await action();
        return b;
    }

    private void Build()
    {
        foreach (var l in new[] { "Español", "Inglés", "Francés", "Portugués", "Alemán" }) _lang.Items.Add(l);
        _lang.SelectedIndex = 0;
        AutomationProperties.SetAutomationId(_models, "AriaModel");
        AutomationProperties.SetAutomationId(_status, "AriaStatus");
        AutomationProperties.SetAutomationId(_input, "AriaInput");
        AutomationProperties.SetAutomationId(_send, "AriaSend");
        AutomationProperties.SetAutomationId(_usePage, "AriaUsePage");
        AutomationProperties.SetAutomationId(_messages, "AriaMessages");
        _status.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
        _input.Style = null;
        _input.SetResourceReference(Control.BackgroundProperty, "BgBrush");
        _input.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _input.SetResourceReference(TextBoxBase.CaretBrushProperty, "TextBrush");
        _input.BorderThickness = new Thickness(1);
        _input.SetResourceReference(Control.BorderBrushProperty, "BorderBrushNova");
        _usePage.SetResourceReference(Control.ForegroundProperty, "TextBrush");

        _models.SelectionChanged += (_, _) => { if (_models.SelectedItem is string m) { if (Cloud) App.Settings.CloudModel = m; else App.Settings.AriaModel = m; } };
        _startBtn.Click += async (_, _) => await StartOllamaAsync();
        _send.Click += (_, _) => { if (_cts is not null) _cts.Cancel(); else _ = SendAsync(); };
        _input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { e.Handled = true; if (_cts is null) _ = SendAsync(); }
        };

        var header = new DockPanel { Margin = new Thickness(12, 10, 12, 4) };
        var title = Label("Aria", 16);
        title.FontWeight = FontWeights.SemiBold;
        var gear = new Button { Style = PillStyle, Content = "⚙", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(6, 0, 0, 0), ToolTip = "Ajustes de Aria (local o en la nube)" };
        AutomationProperties.SetAutomationId(gear, "AriaSettings");
        gear.Click += (_, _) => Dialogs.AriaSettings(Window.GetWindow(this)!, Reload);
        DockPanel.SetDock(gear, Dock.Right);
        header.Children.Add(gear);
        DockPanel.SetDock(_models, Dock.Right);
        header.Children.Add(_models);
        header.Children.Add(title);

        var statusBox = new StackPanel { Margin = new Thickness(12, 0, 12, 4), Children = { _status, _startBtn } };

        var quick = new WrapPanel { Margin = new Thickness(12, 4, 12, 0) };
        quick.Children.Add(Quick("Resumir página", "AriaSummarize", SummarizeAsync));
        quick.Children.Add(Quick("Explicar selección", "AriaExplain", ExplainAsync));
        var tr = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 6, 6) };
        tr.Children.Add(Quick("Traducir selección a", "AriaTranslate", TranslateAsync));
        tr.Children.Add(_lang);
        quick.Children.Add(tr);
        quick.Children.Add(new Button { Style = PillStyle, Content = "Limpiar", Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(0, 0, 6, 6), Tag = "clear" });
        ((Button)quick.Children[^1]).Click += (_, _) => { _history.Clear(); _messages.Children.Clear(); };

        _scroll.Content = _messages;
        _messages.Margin = new Thickness(12, 4, 12, 4);

        var inputRow = new DockPanel { Margin = new Thickness(12, 0, 12, 12) };
        DockPanel.SetDock(_send, Dock.Right);
        inputRow.Children.Add(_send);
        inputRow.Children.Add(_input);

        var bottom = new StackPanel { Children = { new Border { Margin = new Thickness(12, 0, 12, 0), Child = _usePage }, new Border { Height = 6 }, inputRow } };

        var top = new StackPanel { Children = { header, statusBox, quick } };
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(_scroll);
        Content = root;
    }

    // ───────────── Proveedor ─────────────

    private OpenAiCompatClient? _cloudClient;

    private void ApplyProvider()
    {
        if (Cloud)
        {
            _cloudClient = new OpenAiCompatClient(Http, App.Settings.CloudUrl, CloudKey!);
            // Los modelos en la nube admiten mucho más contexto: se trocea menos.
            _aria = new AriaService(_cloudClient) { ChunkChars = 24000, MaxChars = 120000 };
        }
        else
        {
            _cloudClient = null;
            _aria = new AriaService(_ollama);
        }
    }

    /// <summary>Se llama al cambiar el proveedor o la clave en los ajustes.</summary>
    /// <summary>Vuelve a leer el proveedor y los modelos tras cambiar los ajustes.</summary>
    public void Reload() => _ = ReloadAsync();

    internal async Task ReloadAsync()
    {
        ApplyProvider();
        _models.ItemsSource = null;
        await RefreshModelsAsync();
    }

    private async Task RefreshCloudAsync()
    {
        var chosen = App.Settings.CloudModel;
        var list = new List<string>();
        try { list = await _cloudClient!.ListModelsAsync(); }
        catch (Exception ex) { SetStatus("No se pudo listar los modelos (" + ex.Message + "). Se usa el modelo configurado.", false); }
        if (chosen.Length > 0 && !list.Contains(chosen)) list.Insert(0, chosen);
        if (list.Count == 0) { SetStatus("Configura un modelo en ⚙.", false); return; }
        _models.ItemsSource = list;
        _models.SelectedItem = chosen.Length > 0 ? chosen : list[0];
        if (_status.Text.Length == 0 || !_status.Text.StartsWith("No se pudo")) SetStatus("Proveedor en la nube: el texto de las páginas que uses con Aria se envía a ese servicio.", false);
    }

    // ───────────── Ollama ─────────────

    private async Task RefreshModelsAsync()
    {
        if (Cloud) { await RefreshCloudAsync(); return; }
        try
        {
            if (!await _ollama.IsRunningAsync())
            {
                SetStatus("Ollama no está activo. Aria funciona con un modelo local y gratuito.", true);
                return;
            }
            var list = await _ollama.ListModelsAsync();
            if (list.Count == 0)
            {
                SetStatus("Ollama no tiene modelos. En una terminal ejecuta: ollama pull qwen2.5:3b", false);
                return;
            }
            _models.ItemsSource = list;
            var saved = App.Settings.AriaModel;
            _models.SelectedItem = list.Contains(saved) ? saved
                : list.FirstOrDefault(m => m.StartsWith("qwen2.5:3b")) ?? list[0];
            SetStatus("Modelo local: nada sale de tu equipo.", false);
        }
        catch (Exception ex) { SetStatus("No se pudo consultar Ollama: " + ex.Message, false); }
    }

    private void SetStatus(string text, bool showStart)
    {
        _status.Text = text;
        _startBtn.Visibility = showStart ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task StartOllamaAsync()
    {
        _startBtn.IsEnabled = false;
        SetStatus("Iniciando Ollama…", false);
        try
        {
            Process.Start(new ProcessStartInfo("ollama", "serve") { CreateNoWindow = true, UseShellExecute = false });
            for (var i = 0; i < 20 && !await _ollama.IsRunningAsync(); i++) await Task.Delay(500);
        }
        catch (Exception ex) { SetStatus("No se pudo iniciar Ollama (¿está instalado?): " + ex.Message, true); _startBtn.IsEnabled = true; return; }
        _startBtn.IsEnabled = true;
        await RefreshModelsAsync();
    }

    // ───────────── Mensajes ─────────────

    private TextBlock AddBubble(string text, bool user)
    {
        var tb = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13.5 };
        var border = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(user ? 40 : 0, 4, user ? 0 : 40, 4),
            HorizontalAlignment = user ? HorizontalAlignment.Right : HorizontalAlignment.Left, Child = tb,
        };
        if (user) { border.SetResourceReference(Border.BackgroundProperty, "AccentBrush"); tb.Foreground = Brushes.White; }
        else { border.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush"); tb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush"); }
        _messages.Children.Add(border);
        _scroll.ScrollToEnd();
        return tb;
    }

    private static readonly System.Text.RegularExpressions.Regex Md = new(@"\*\*(.+?)\*\*|`([^`]+)`", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Formato mínimo de Markdown: **negrita**, `código` y viñetas. Se vuelve a pintar a cada fragmento recibido.</summary>
    private static void Render(TextBlock tb, string text)
    {
        tb.Inlines.Clear();
        var lines = text.Replace("\r", "").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var t = line.TrimStart();
            if (t.StartsWith("- ") || t.StartsWith("* ")) line = new string(' ', line.Length - t.Length) + "• " + t[2..];
            else if (t.StartsWith('#')) line = t.TrimStart('#').TrimStart();
            var pos = 0;
            foreach (System.Text.RegularExpressions.Match m in Md.Matches(line))
            {
                if (m.Index > pos) tb.Inlines.Add(new System.Windows.Documents.Run(line[pos..m.Index]));
                tb.Inlines.Add(m.Groups[1].Success
                    ? new System.Windows.Documents.Run(m.Groups[1].Value) { FontWeight = FontWeights.SemiBold }
                    : new System.Windows.Documents.Run(m.Groups[2].Value) { FontFamily = new FontFamily("Consolas") });
                pos = m.Index + m.Length;
            }
            if (pos < line.Length) tb.Inlines.Add(new System.Windows.Documents.Run(line[pos..]));
            if (i < lines.Length - 1) tb.Inlines.Add(new System.Windows.Documents.LineBreak());
        }
    }

    private string? Model => _models.SelectedItem as string;

    private bool Ready()
    {
        if (Model is not null) return true;
        AddBubble("Aún no hay un modelo disponible. Revisa el estado arriba o los ajustes (⚙).", false);
        return false;
    }

    /// <summary>Ejecuta una tarea de streaming mostrando la respuesta a medida que llega. Devuelve el texto final.</summary>
    private async Task<string> RunAsync(string userText, Func<CancellationToken, IAsyncEnumerable<string>> producer, TextBlock? bubble = null)
    {
        bubble ??= AddBubble("…", false);
        var sb = new System.Text.StringBuilder();
        _cts = new CancellationTokenSource();
        _streaming = false;
        _send.Content = "Detener";
        try
        {
            await foreach (var piece in producer(_cts.Token))
            {
                _streaming = true;
                sb.Append(piece);
                Render(bubble, sb.ToString());
                _scroll.ScrollToEnd();
            }
        }
        catch (OperationCanceledException) { bubble.Text = sb.Length == 0 ? "(detenido)" : sb + "\n(detenido)"; }
        catch (Exception ex) { bubble.Text = (sb.Length == 0 ? "" : sb + "\n") + "Error: " + (ex is HttpRequestException ? (Cloud ? "no se pudo hablar con el proveedor. " : "no se pudo hablar con Ollama. ") : "") + ex.Message; }
        finally { _cts.Dispose(); _cts = null; _send.Content = "Enviar"; }
        return sb.ToString();
    }

    private async Task SendAsync()
    {
        var text = _input.Text.Trim();
        if (text.Length == 0 || !Ready()) return;
        _input.Clear();
        AddBubble(text, true);
        _history.Add(ChatMessage.User(text));
        (string Title, string Text)? page = _usePage.IsChecked == true ? await _getPage() : null;
        var model = Model!;
        var answer = await RunAsync(text, ct => _aria.ChatAsync(model, _history, page?.Title, page?.Text, ct));
        if (answer.Length > 0) _history.Add(ChatMessage.Assistant(answer));
    }

    private async Task SummarizeAsync()
    {
        if (!Ready() || _cts is not null) return;
        var page = await _getPage();
        if (page is null) { AddBubble("Abre una página web para poder resumirla.", false); return; }
        AddBubble($"Resumir: {page.Value.Title}", true);
        var bubble = AddBubble("Leyendo la página…", false);
        var progress = new Progress<string>(m => { if (!_streaming) bubble.Text = m; });
        var model = Model!;
        var summary = await RunAsync("", ct => _aria.SummarizeAsync(model, page.Value.Title, page.Value.Text, progress, ct), bubble);
        if (summary.Length > 0) { _history.Add(ChatMessage.User("Resume la página abierta.")); _history.Add(ChatMessage.Assistant(summary)); }
    }

    private async Task<string?> SelectionOrWarnAsync()
    {
        var sel = (await _getSelection()).Trim();
        if (sel.Length == 0) AddBubble("Selecciona primero un texto en la página.", false);
        return sel.Length == 0 ? null : sel;
    }

    private async Task ExplainAsync()
    {
        if (!Ready() || _cts is not null || await SelectionOrWarnAsync() is not { } sel) return;
        AddBubble("Explicar: «" + AriaService.Clip(sel, 160).Replace("\n", " ") + "»", true);
        var model = Model!;
        await RunAsync("", ct => _aria.ExplainAsync(model, sel, ct));
    }

    private async Task TranslateAsync()
    {
        if (!Ready() || _cts is not null || await SelectionOrWarnAsync() is not { } sel) return;
        var lang = ((string)_lang.SelectedItem).ToLowerInvariant();
        AddBubble($"Traducir al {lang}: «" + AriaService.Clip(sel, 160).Replace("\n", " ") + "»", true);
        var model = Model!;
        await RunAsync("", ct => _aria.TranslateAsync(model, sel, lang, ct));
    }

    public void Focus_Input() => _input.Focus();
}
