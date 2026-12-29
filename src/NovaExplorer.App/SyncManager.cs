using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Threading;
using NovaExplorer.Core.Services;

namespace NovaExplorer.App;

/// <summary>Sincronización automática por carpeta compartida cifrada. La contraseña se guarda protegida con DPAPI (solo este usuario de Windows).</summary>
public static class SyncManager
{
    /// <summary>Pestañas recibidas de otros dispositivos (se refresca tras cada sincronización).</summary>
    public static IReadOnlyList<FlowItem> Inbox { get; private set; } = [];

    public static async Task RefreshInboxAsync()
    {
        if (Folder is not { } f || Password is not { } p) { Inbox = []; return; }
        try { Inbox = await Task.Run(() => App.Flow.Inbox(f, p)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Envía una pestaña a los demás dispositivos. Devuelve un mensaje de error o null si salió bien.</summary>
    public static async Task<string?> SendTabAsync(string url, string title)
    {
        if (Folder is not { } f || Password is not { } p) return "Activa antes la sincronización (menú ⋯ → Sincronización…).";
        try { await Task.Run(() => App.Flow.Send(f, p, url, title)); return null; }
        catch (Exception ex) when (ex is ArgumentException or SyncPasswordException or IOException or UnauthorizedAccessException) { return ex.Message; }
    }

    public static string Protect(string secret) => Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), null, DataProtectionScope.CurrentUser));

    public static string? Unprotect(string? stored)
    {
        try { return string.IsNullOrEmpty(stored) ? null : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return null; }
    }

    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromMinutes(10) };
    private static int _running;

    /// <summary>Se dispara en el hilo de UI cuando una sincronización cambió datos locales.</summary>
    public static event Action? DataChanged;

    public static string? Folder => App.Settings.Get("sync_folder") is { Length: > 0 } f ? f : null;

    public static string? Password
    {
        get
        {
            try { return App.Settings.Get("sync_pass") is { Length: > 0 } p ? Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(p), null, DataProtectionScope.CurrentUser)) : null; }
            catch (Exception ex) when (ex is CryptographicException or FormatException) { return null; }
        }
    }

    public static bool Configured => Folder is not null && Password is not null;

    public static void Configure(string folder, string password)
    {
        App.Settings.Set("sync_folder", folder);
        App.Settings.Set("sync_pass", Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser)));
        // Una contraseña o carpeta distinta empieza de cero: la base anterior ya no describe lo que hay en esa carpeta.
        App.Settings.Set("sync_base", ""); App.Settings.Set("sync_hash", "");
    }

    public static void Disable()
    {
        Timer.Stop();
        foreach (var k in new[] { "sync_folder", "sync_pass", "sync_base", "sync_hash", "sync_last" }) App.Settings.Set(k, "");
    }

    public static DateTime? LastSync => DateTime.TryParse(App.Settings.Get("sync_last"), null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d.ToLocalTime() : null;

    /// <summary>Sincroniza fuera del hilo de UI. Devuelve el resultado o un mensaje de error en español.</summary>
    public static async Task<(SyncResult? Result, string? Error)> RunAsync()
    {
        if (Folder is not { } folder || Password is not { } pass) return (null, "La sincronización no está configurada.");
        if (Interlocked.Exchange(ref _running, 1) == 1) return (null, "Ya hay una sincronización en curso.");
        try
        {
            var r = await Task.Run(() => App.Sync.Run(folder, pass));
            if (r.Added + r.Removed + r.Changed > 0)
            {
                App.Shortcuts.Reload();
                App.AdBlock.LoadAllowlist();
                DataChanged?.Invoke();
            }
            await RefreshInboxAsync();
            return (r, null);
        }
        catch (SyncPasswordException ex) { return (null, ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (null, "No se pudo acceder a la carpeta: " + ex.Message); }
        finally { Interlocked.Exchange(ref _running, 0); }
    }

    /// <summary>Arranca la sincronización periódica (una vez, desde la ventana principal).</summary>
    public static void StartAuto()
    {
        if (Timer.IsEnabled) return;
        Timer.Tick += async (_, _) => { if (Configured) await RunAsync(); };
        Timer.Start();
        _ = Task.Delay(15_000).ContinueWith(_ => System.Windows.Application.Current?.Dispatcher.BeginInvoke(async () => { if (Configured) await RunAsync(); }));
    }

    /// <summary>Al cerrar: un último intento rápido para no dejar cambios sin subir.</summary>
    public static void FinalSync()
    {
        if (!Configured || Interlocked.Exchange(ref _running, 1) == 1) return;
        try { Task.Run(() => App.Sync.Run(Folder!, Password!)).Wait(5000); } catch { }
        finally { Interlocked.Exchange(ref _running, 0); }
    }
}
