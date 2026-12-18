using System.Runtime.InteropServices;
using System.Text;

namespace Pluma.Core;

/// <summary>P/Invoke sobre pluma_adblock.dll (adblock-rust, el motor de Brave).</summary>
internal static unsafe partial class AdblockNative
{
    const string Dll = "pluma_adblock";

    public const uint Block = 1, Important = 2, Exception = 4, Redirect = 8;

    [LibraryImport(Dll)] public static partial nint ab_set_new();
    [LibraryImport(Dll)] public static partial void ab_set_add(nint set, byte* text, nuint len, byte permission, [MarshalAs(UnmanagedType.U1)] bool hosts);
    [LibraryImport(Dll)] public static partial nint ab_set_build(nint set);
    [LibraryImport(Dll)] public static partial void ab_engine_free(nint engine);
    [LibraryImport(Dll)] public static partial byte* ab_serialize(nint engine, out nuint len);
    [LibraryImport(Dll)] public static partial void ab_free_bytes(byte* ptr, nuint len);
    [LibraryImport(Dll)] public static partial nint ab_deserialize(byte* data, nuint len);
    [LibraryImport(Dll)] public static partial int ab_use_resources(nint engine, byte* json, nuint len);
    [LibraryImport(Dll)] public static partial uint ab_check(nint engine, byte* url, nuint urlLen, byte* src, nuint srcLen, byte* type, nuint typeLen, out nint redirect);
    [LibraryImport(Dll)] public static partial nint ab_url_cosmetic(nint engine, byte* url, nuint len);
    [LibraryImport(Dll)] public static partial nint ab_hidden_selectors(nint engine, byte* json, nuint len);
    [LibraryImport(Dll)] public static partial void ab_free_string(nint s);

    public static void AddList(nint set, string text, byte permission, bool hosts = false)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        fixed (byte* p = bytes) ab_set_add(set, p, (nuint)bytes.Length, permission, hosts);
    }

    public static byte[] Serialize(nint engine)
    {
        var p = ab_serialize(engine, out var len);
        if (p == null) return [];
        try { return new ReadOnlySpan<byte>(p, (int)len).ToArray(); }
        finally { ab_free_bytes(p, len); }
    }

    public static nint Deserialize(byte[] data)
    {
        fixed (byte* p = data) return ab_deserialize(p, (nuint)data.Length);
    }

    public static int UseResources(nint engine, byte[] json)
    {
        fixed (byte* p = json) return ab_use_resources(engine, p, (nuint)json.Length);
    }

    /// <summary>Comprobación caliente: se llama por cada petición, sin asignaciones salvo en redirecciones.</summary>
    public static uint Check(nint engine, string url, string source, string type, out string? redirect)
    {
        redirect = null;
        int ul = Encoding.UTF8.GetMaxByteCount(url.Length), sl = Encoding.UTF8.GetMaxByteCount(source.Length);
        Span<byte> tb = stackalloc byte[24];
        int tl = Encoding.UTF8.GetBytes(type, tb);
        byte[]? rented = null;
        Span<byte> buf = ul + sl <= 8192 ? stackalloc byte[ul + sl] : (rented = new byte[ul + sl]);
        int un = Encoding.UTF8.GetBytes(url, buf);
        int sn = Encoding.UTF8.GetBytes(source, buf[un..]);
        uint flags;
        nint red;
        fixed (byte* pu = buf) fixed (byte* pt = tb)
            flags = ab_check(engine, pu, (nuint)un, pu + un, (nuint)sn, pt, (nuint)tl, out red);
        if (red != 0)
        {
            redirect = Marshal.PtrToStringUTF8(red);
            ab_free_string(red);
        }
        return flags;
    }

    public static string? UrlCosmetic(nint engine, string url)
    {
        var bytes = Encoding.UTF8.GetBytes(url);
        nint r;
        fixed (byte* p = bytes) r = ab_url_cosmetic(engine, p, (nuint)bytes.Length);
        return TakeString(r);
    }

    public static string? HiddenSelectors(nint engine, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        nint r;
        fixed (byte* p = bytes) r = ab_hidden_selectors(engine, p, (nuint)bytes.Length);
        return TakeString(r);
    }

    static string? TakeString(nint p)
    {
        if (p == 0) return null;
        try { return Marshal.PtrToStringUTF8(p); }
        finally { ab_free_string(p); }
    }
}
