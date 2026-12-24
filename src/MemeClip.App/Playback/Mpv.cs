using System.Runtime.InteropServices;

namespace MemeClip.App.Playback;

/// <summary>Liaison minimale avec libmpv (client.h, render.h, render_gl.h).</summary>
internal static unsafe partial class Mpv
{
    private const string Lib = "libmpv-2";

    public const int FormatFlag = 3;
    public const int FormatDouble = 5;

    public const int RenderParamApiType = 1;
    public const int RenderParamOpenGlInit = 2;
    public const int RenderParamOpenGlFbo = 3;
    public const int RenderParamFlipY = 4;

    [StructLayout(LayoutKind.Sequential)]
    public struct RenderParam { public int Type; public void* Data; }

    [StructLayout(LayoutKind.Sequential)]
    public struct OpenGlInit
    {
        public delegate* unmanaged[Cdecl]<void*, byte*, void*> GetProcAddress;
        public void* Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OpenGlFbo { public int Fbo, Width, Height, InternalFormat; }

    [LibraryImport(Lib)] public static partial nint mpv_create();
    [LibraryImport(Lib)] public static partial int mpv_initialize(nint ctx);
    [LibraryImport(Lib)] public static partial void mpv_terminate_destroy(nint ctx);
    [LibraryImport(Lib)] public static partial nint mpv_error_string(int error);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int mpv_set_option_string(nint ctx, string name, string value);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int mpv_set_property_string(nint ctx, string name, string value);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint mpv_get_property_string(nint ctx, string name);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int mpv_get_property(nint ctx, string name, int format, out double value);
    [LibraryImport(Lib)] public static partial int mpv_command(nint ctx, nint* args);
    [LibraryImport(Lib)] public static partial void mpv_free(nint data);

    [LibraryImport(Lib)] public static partial int mpv_render_context_create(out nint res, nint mpv, RenderParam* args);
    [LibraryImport(Lib)] public static partial int mpv_render_context_render(nint ctx, RenderParam* args);
    [LibraryImport(Lib)] public static partial ulong mpv_render_context_update(nint ctx);
    [LibraryImport(Lib)] public static partial void mpv_render_context_free(nint ctx);
    [LibraryImport(Lib)]
    public static partial void mpv_render_context_set_update_callback(
        nint ctx, delegate* unmanaged[Cdecl]<void*, void> callback, void* data);

    public static void Check(int code, string what)
    {
        if (code < 0)
            throw new InvalidOperationException($"mpv, {what} : {Marshal.PtrToStringUTF8(mpv_error_string(code))}");
    }

    public static int Command(nint ctx, params string[] args)
    {
        var ptrs = stackalloc nint[args.Length + 1];
        for (var i = 0; i < args.Length; i++) ptrs[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
        ptrs[args.Length] = 0;
        try { return mpv_command(ctx, ptrs); }
        finally { for (var i = 0; i < args.Length; i++) Marshal.FreeCoTaskMem(ptrs[i]); }
    }
}