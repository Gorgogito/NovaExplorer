using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32.SafeHandles;

namespace NovaExplorer.Core.AdBlock;

public readonly record struct CheckResult(bool Blocked, bool IsException, string? RedirectDataUrl, string? RewrittenUrl)
{
    public static readonly CheckResult Allow = new(false, false, null, null);
}

public sealed record CosmeticResources(
    [property: JsonPropertyName("hide")] string[] Hide,
    [property: JsonPropertyName("exceptions")] string[] Exceptions,
    [property: JsonPropertyName("script")] string Script,
    [property: JsonPropertyName("generichide")] bool GenericHide)
{
    public static readonly CosmeticResources Empty = new([], [], "", false);
}

/// <summary>Envoltorio gestionado del motor nativo. Seguro frente a Dispose concurrente (SafeHandle).</summary>
public sealed class AdBlockEngine : IDisposable
{
    private sealed class Handle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public Handle() : base(true) { }
        public Handle(IntPtr p) : base(true) => SetHandle(p);
        protected override bool ReleaseHandle() { NativeMethods.nova_engine_free(handle); return true; }
    }

    private const int FlagBlock = 1, FlagRedirect = 2, FlagException = 4;
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private readonly Handle _h;

    private AdBlockEngine(IntPtr p) => _h = new Handle(p);

    /// <summary>Construye el motor desde listas ABP/uBO concatenadas (una regla por línea).</summary>
    public static AdBlockEngine Create(string filterText, string? hostsText = null)
    {
        var lists = Encoding.UTF8.GetBytes(filterText);
        var hosts = hostsText is null ? null : Encoding.UTF8.GetBytes(hostsText);
        var p = NativeMethods.nova_engine_create(lists, (nuint)lists.Length, hosts, (nuint)(hosts?.Length ?? 0));
        return p == IntPtr.Zero ? throw new InvalidOperationException("No se pudo crear el motor de bloqueo.") : new AdBlockEngine(p);
    }

    /// <summary>Restaura desde la caché binaria; devuelve null si el formato no es compatible.</summary>
    public static AdBlockEngine? TryLoad(byte[] cache)
    {
        if (cache.Length == 0) return null;
        var p = NativeMethods.nova_engine_deserialize(cache, (nuint)cache.Length);
        return p == IntPtr.Zero ? null : new AdBlockEngine(p);
    }

    public byte[]? Serialize()
    {
        var added = false;
        try
        {
            _h.DangerousAddRef(ref added);
            var buf = NativeMethods.nova_engine_serialize(_h.DangerousGetHandle(), out var len);
            if (buf == IntPtr.Zero) return null;
            try
            {
                var bytes = new byte[(int)len];
                Marshal.Copy(buf, bytes, 0, bytes.Length);
                return bytes;
            }
            finally { NativeMethods.nova_free_buf(buf, len); }
        }
        finally { if (added) _h.DangerousRelease(); }
    }

    /// <summary>Carga scriptlets/redirecciones. Devuelve el número de recursos, o -1 si el JSON es inválido.</summary>
    public int SetResources(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var added = false;
        try
        {
            _h.DangerousAddRef(ref added);
            return NativeMethods.nova_engine_set_resources(_h.DangerousGetHandle(), bytes, (nuint)bytes.Length);
        }
        finally { if (added) _h.DangerousRelease(); }
    }

    public CheckResult Check(string url, string sourceUrl, string requestType)
    {
        var added = false;
        try
        {
            _h.DangerousAddRef(ref added);
            var flags = NativeMethods.nova_engine_check(_h.DangerousGetHandle(), url, sourceUrl, requestType, out var red, out var rew);
            var redirect = TakeString(red);
            var rewritten = TakeString(rew);
            return new CheckResult((flags & FlagBlock) != 0, (flags & FlagException) != 0, redirect, rewritten);
        }
        catch (ObjectDisposedException) { return CheckResult.Allow; }
        finally { if (added) _h.DangerousRelease(); }
    }

    public CosmeticResources Cosmetic(string url)
    {
        var added = false;
        try
        {
            _h.DangerousAddRef(ref added);
            var json = TakeString(NativeMethods.nova_engine_cosmetic(_h.DangerousGetHandle(), url));
            return json is null ? CosmeticResources.Empty : JsonSerializer.Deserialize<CosmeticResources>(json, Json) ?? CosmeticResources.Empty;
        }
        catch (ObjectDisposedException) { return CosmeticResources.Empty; }
        finally { if (added) _h.DangerousRelease(); }
    }

    public string[] GenericSelectors(IEnumerable<string> classes, IEnumerable<string> ids, IEnumerable<string> exceptions)
    {
        var added = false;
        try
        {
            _h.DangerousAddRef(ref added);
            var json = TakeString(NativeMethods.nova_engine_generic(_h.DangerousGetHandle(),
                JsonSerializer.Serialize(classes), JsonSerializer.Serialize(ids), JsonSerializer.Serialize(exceptions)));
            return json is null ? [] : JsonSerializer.Deserialize<string[]>(json) ?? [];
        }
        catch (ObjectDisposedException) { return []; }
        finally { if (added) _h.DangerousRelease(); }
    }

    private static string? TakeString(IntPtr p)
    {
        if (p == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUTF8(p); }
        finally { NativeMethods.nova_free_string(p); }
    }

    public void Dispose() => _h.Dispose();
}
