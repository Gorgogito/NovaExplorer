using System.Runtime.InteropServices;

namespace NovaExplorer.Core.AdBlock;

/// <summary>P/Invoke hacia nova_adblock.dll (Rust). Ver native/nova-adblock/src/lib.rs.</summary>
internal static class NativeMethods
{
    private const string Lib = "nova_adblock";

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr nova_engine_create(byte[] lists, nuint listsLen, byte[]? hosts, nuint hostsLen);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr nova_engine_deserialize(byte[] data, nuint len);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr nova_engine_serialize(IntPtr h, out nuint len);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int nova_engine_set_resources(IntPtr h, byte[] json, nuint len);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int nova_engine_check(
        IntPtr h,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string url,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string sourceUrl,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string requestType,
        out IntPtr redirect,
        out IntPtr rewritten);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr nova_engine_cosmetic(IntPtr h, [MarshalAs(UnmanagedType.LPUTF8Str)] string url);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr nova_engine_generic(
        IntPtr h,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string classesJson,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string idsJson,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string exceptionsJson);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void nova_free_string(IntPtr s);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void nova_free_buf(IntPtr p, nuint len);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void nova_engine_free(IntPtr h);
}
