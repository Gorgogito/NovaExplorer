using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using NovaExplorer.Core.AdBlock;

namespace NovaExplorer.App;

/// <summary>Estado de protección de una pestaña (todo se toca desde el hilo de UI).</summary>
public sealed class TabGuard
{
    public string TopUrl = "";
    public bool Allowlisted;
    public bool MainFrameLoading;
    public HashSet<string> Exceptions = [];
    public bool ScriptletsRan;
    public (string Https, string Http)? UpgradeAttempt;
    /// <summary>Identificador del script de scriptlets registrado por DevTools para el siguiente documento (null si no hay).</summary>
    public string? CdpScriptId;
    public bool PageDomainEnabled;
    public readonly SemaphoreSlim RegLock = new(1, 1);
    public string? ResumeUri;
    /// <summary>Ventana emergente con tamaño propio (inicios de sesión, pagos): su dirección no se reescribe, para no perder datos del flujo.</summary>
    public bool KeepOriginal;
}

/// <summary>Conecta el motor de bloqueo con un WebView2: red, cosméticos, scriptlets, HTTPS y limpieza de URL.</summary>
public static class AdBlockIntegration
{
    private static readonly HashSet<string> UpgradeFailedHosts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Debe esperarse antes de la primera navegación de la pestaña: el script solo aplica a documentos posteriores.</summary>
    public static async Task AttachAsync(TabModel tab)
    {
        var core = tab.View!.CoreWebView2;
        try
        {
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        }
        catch (Exception ex) when (ex is NotImplementedException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        }

        core.WebResourceRequested += (_, e) => OnRequest(tab, core, e);
        core.NavigationStarting += (_, e) => OnNavigationStarting(tab, core, e);
        core.ContentLoading += (_, _) => tab.Guard.MainFrameLoading = false;
        core.NavigationCompleted += (_, e) => OnNavigationCompleted(tab, core, e);

        core.AddHostObjectToScript("nova", new CosmeticBridge(tab, core));
        await core.AddScriptToExecuteOnDocumentCreatedAsync(ContentScript.Bootstrap(App.Token));
    }

    // ───────────── Red ─────────────

    private static string RequestType(CoreWebView2WebResourceContext c) => c switch
    {
        CoreWebView2WebResourceContext.Document => "subdocument",
        CoreWebView2WebResourceContext.Stylesheet => "stylesheet",
        CoreWebView2WebResourceContext.Image => "image",
        CoreWebView2WebResourceContext.Media => "media",
        CoreWebView2WebResourceContext.Font => "font",
        CoreWebView2WebResourceContext.Script => "script",
        CoreWebView2WebResourceContext.XmlHttpRequest or CoreWebView2WebResourceContext.Fetch => "xhr",
        CoreWebView2WebResourceContext.Websocket => "websocket",
        CoreWebView2WebResourceContext.Ping => "ping",
        CoreWebView2WebResourceContext.CspViolationReport => "csp_report",
        _ => "other",
    };

    private static void OnRequest(TabModel tab, CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var svc = App.AdBlock;
        var g = tab.Guard;
        var url = e.Request.Uri;

        if (!svc.Enabled || g.Allowlisted || g.TopUrl.Length == 0) return;
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("ws", StringComparison.OrdinalIgnoreCase)) return;

        var r = svc.Check(url, g.TopUrl, RequestType(e.ResourceContext));
        if (!r.Blocked || r.IsException) return;

        tab.BlockedCount++;
        tab.Blocked.Add(url, RequestType(e.ResourceContext));
        if (r.RedirectDataUrl is { } data && TryParseDataUrl(data, out var mime, out var bytes))
        {
            e.Response = core.Environment.CreateWebResourceResponse(
                new MemoryStream(bytes), 200, "OK", $"Content-Type: {mime}\r\nAccess-Control-Allow-Origin: *");
        }
        else
        {
            e.Response = core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
        }
    }

    /// <summary>
    /// Registra (o retira) con DevTools el script de scriptlets del host al que se navega, para que exista ANTES de que se cree el
    /// documento y corra antes que cualquier script de la página, sin depender de la CSP. Se lanza en NavigationStarting (también
    /// para las redirecciones): el registro tarda unos milisegundos y la respuesta de red, bastante más. El script solo actúa en el
    /// marco superior y en ese host.
    /// </summary>
    private static void RegisterEarly(TabModel tab, CoreWebView2 core, string url)
    {
        var svc = App.AdBlock;
        var g = tab.Guard;
        var protectedNow = svc.Enabled && !g.Allowlisted && g.TopUrl.Length > 0 && svc.Engine is not null;
        if (!protectedNow && g.CdpScriptId is null) return;
        _ = RegisterAsync(tab, core, url, protectedNow);
    }

    private static async Task RegisterAsync(TabModel tab, CoreWebView2 core, string url, bool protectedNow)
    {
        var g = tab.Guard;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await g.RegLock.WaitAsync();
        try
        {
            string? source = null;
            if (protectedNow && Uri.TryCreate(url, UriKind.Absolute, out var u))
            {
                var res = App.AdBlock.Cosmetic(url);
                if (!string.IsNullOrWhiteSpace(res.Script))
                    source = "(function(){if(window.top!==window||location.hostname!==" + JsonSerializer.Serialize(u.Host) + ")return;\n" + res.Script + "\n})();";
            }
            if (!g.PageDomainEnabled)
            {
                await core.CallDevToolsProtocolMethodAsync("Page.enable", "{}");
                g.PageDomainEnabled = true;
            }
            if (g.CdpScriptId is { } old)
            {
                g.CdpScriptId = null;
                await core.CallDevToolsProtocolMethodAsync("Page.removeScriptToEvaluateOnNewDocument", JsonSerializer.Serialize(new { identifier = old }));
            }
            if (source is not null)
            {
                var json = await core.CallDevToolsProtocolMethodAsync("Page.addScriptToEvaluateOnNewDocument", JsonSerializer.Serialize(new { source }));
                using var doc = JsonDocument.Parse(json);
                g.CdpScriptId = doc.RootElement.GetProperty("identifier").GetString();
                g.ScriptletsRan = true;   // ya se ejecutará con el documento: el puente no debe repetirlo con ExecuteScriptAsync
                Diag.Log($"scriptlets registrados por DevTools id={g.CdpScriptId} ({source.Length} bytes) en {sw.ElapsedMilliseconds} ms");
            }
        }
        catch (Exception ex) { Diag.Error("scriptlet register", ex); }
        finally { g.RegLock.Release(); }
    }

    /// <summary>Al arrancar (p. ej. al restaurar la sesión) el motor puede seguir cargando: se pospone la navegación unos instantes para no abrir la página sin protección.</summary>
    private static async Task ResumeWhenReadyAsync(TabModel tab, CoreWebView2 core, string uri)
    {
        var waited = await App.AdBlock.WaitReadyAsync(TimeSpan.FromSeconds(5));
        Diag.Log($"motor no listo al navegar: esperado {waited.TotalMilliseconds:F0} ms, listo={App.AdBlock.Engine is not null}");
        tab.Guard.ResumeUri = uri;   // la segunda navegación ya no se vuelve a posponer
        core.Navigate(uri);
    }

    internal static bool TryParseDataUrl(string data, out string mime, out byte[] bytes)
    {
        mime = "text/plain"; bytes = [];
        if (!data.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return false;
        var comma = data.IndexOf(',');
        if (comma < 0) return false;
        var meta = data[5..comma];
        var body = data[(comma + 1)..];
        if (meta.EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
        {
            meta = meta[..^7];
            try { bytes = Convert.FromBase64String(body); } catch (FormatException) { return false; }
        }
        else bytes = System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(body));
        if (meta.Length > 0) mime = meta;
        return true;
    }

    // ───────────── Navegación ─────────────

    private static void OnNavigationStarting(TabModel tab, CoreWebView2 core, CoreWebView2NavigationStartingEventArgs e)
    {
        var g = tab.Guard;
        var svc = App.AdBlock;
        var uri = e.Uri;

        if (!uri.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            g.TopUrl = ""; g.Allowlisted = false; g.MainFrameLoading = false; g.ScriptletsRan = false; g.Exceptions = [];
            return;
        }

        var host = Uri.TryCreate(uri, UriKind.Absolute, out var parsed) ? parsed.Host : "";
        var allowlisted = svc.IsAllowlisted(host);

        // 1) Quitar parámetros de rastreo de la URL (lista propia + reglas $removeparam de las listas).
        if (!allowlisted && App.Settings.StripTracking && !e.IsRedirected && !g.KeepOriginal)
        {
            var cleaned = UrlCleaner.StripTracking(uri);
            if (svc.Enabled && svc.Check(cleaned, cleaned, "document").RewrittenUrl is { Length: > 0 } rewritten) cleaned = rewritten;
            if (cleaned != uri && Uri.TryCreate(cleaned, UriKind.Absolute, out _))
            {
                e.Cancel = true;
                core.Navigate(cleaned);   // nueva navegación; esta se cancela
                return;
            }
        }

        // 2) Mejorar http:// a https:// (con retroceso si el sitio no responde por https).
        if (App.Settings.HttpsUpgrade && !g.KeepOriginal && !e.IsRedirected && UrlCleaner.TryUpgradeToHttps(uri, out var https) && !UpgradeFailedHosts.Contains(host))
        {
            e.Cancel = true;
            g.UpgradeAttempt = (https, uri);
            core.Navigate(https);
            return;
        }

        if (svc.Enabled && !allowlisted && svc.Engine is null && svc.State == AdBlockState.Loading && !e.IsRedirected && g.ResumeUri != uri)
        {
            e.Cancel = true;
            _ = ResumeWhenReadyAsync(tab, core, uri);
            return;
        }
        g.ResumeUri = null;

        g.TopUrl = uri;
        g.Allowlisted = allowlisted;
        g.MainFrameLoading = true;
        g.ScriptletsRan = false;
        g.Exceptions = [];
        if (!e.IsRedirected) { tab.BlockedCount = 0; tab.Blocked.Clear(); }
        Diag.Log($"nav {uri} enabled={svc.Enabled} allow={allowlisted} redirected={e.IsRedirected}");
        RegisterEarly(tab, core, uri);
    }

    private static void OnNavigationCompleted(TabModel tab, CoreWebView2 core, CoreWebView2NavigationCompletedEventArgs e)
    {
        var g = tab.Guard;
        if (g.UpgradeAttempt is not { } attempt || !string.Equals(core.Source, attempt.Https, StringComparison.OrdinalIgnoreCase) && e.IsSuccess) return;
        if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled && g.UpgradeAttempt is not null)
        {
            g.UpgradeAttempt = null;
            if (Uri.TryCreate(attempt.Http, UriKind.Absolute, out var u)) UpgradeFailedHosts.Add(u.Host);
            core.Navigate(attempt.Http);   // el sitio no admite https: se vuelve a http
            return;
        }
        if (e.IsSuccess) g.UpgradeAttempt = null;
    }

    // ───────────── Selectores genéricos (mensaje desde la página) ─────────────

    public static void HandleCosmeticMessage(TabModel tab, JsonElement root)
    {
        var svc = App.AdBlock;
        if (!svc.Enabled || tab.Guard.Allowlisted || svc.Engine is null) return;
        var classes = Strings(root, "classes");
        var ids = Strings(root, "ids");
        if (classes.Count == 0 && ids.Count == 0) return;

        var selectors = svc.Engine.GenericSelectors(classes, ids, tab.Guard.Exceptions);
        Diag.Log($"cosmetic msg classes={classes.Count} ids={ids.Count} -> selectores={selectors.Length}");
        if (selectors.Length == 0) return;
        // Sin el token: la página también puede escuchar este mensaje.
        var msg = JsonSerializer.Serialize(new { type = "nova-hide", selectors });
        tab.Core?.PostWebMessageAsJson(msg);
    }

    private static List<string> Strings(JsonElement root, string name)
    {
        var list = new List<string>();
        if (!root.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var x in arr.EnumerateArray())
        {
            if (list.Count >= 4000) break;
            if (x.ValueKind == JsonValueKind.String && x.GetString() is { Length: > 0 and < 200 } s) list.Add(s);
        }
        return list;
    }
}
