using System.Runtime.InteropServices;

namespace MemeClipper.App.Playback;

/// <summary>Liaison minimale avec libmpv (client.h, render.h, render_gl.h).</summary>
internal static unsafe partial class Mpv
{
    private const string Lib = "libmpv-2";

    public const int FormatNone = 0;
    public const int FormatFlag = 3;
    public const int FormatDouble = 5;

    public const int RenderParamApiType = 1;
    public const int RenderParamOpenGlInit = 2;
    public const int RenderParamOpenGlFbo = 3;
    public const int RenderParamFlipY = 4;

    public const int EventNone = 0;
    public const int EventCommandReply = 5;
    public const int EventStartFile = 6;
    public const int EventEndFile = 7;
    public const int EventFileLoaded = 8;
    public const int EventPlaybackRestart = 21;
    public const int EventPropertyChange = 22;
    public const int EndFileError = 4;

    [StructLayout(LayoutKind.Sequential)]
    public struct Event { public int Id, Error; public ulong UserData; public void* Data; }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventProperty { public nint Name; public int Format; public void* Data; }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventEndFileData { public int Reason, Error; }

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
    public static partial int mpv_get_property(nint ctx, string name, int format, out double value);
    [LibraryImport(Lib)] public static partial int mpv_command_async(nint ctx, ulong userData, nint* args);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int mpv_observe_property(nint ctx, ulong userData, string name, int format);
    [LibraryImport(Lib)] public static partial Event* mpv_wait_event(nint ctx, double timeout);
    [LibraryImport(Lib)]
    public static partial void mpv_set_wakeup_callback(nint ctx, delegate* unmanaged[Cdecl]<void*, void> callback, void* data);

    [LibraryImport(Lib)] public static partial int mpv_render_context_create(out nint res, nint mpv, RenderParam* args);
    [LibraryImport(Lib)] public static partial int mpv_render_context_render(nint ctx, RenderParam* args);
    [LibraryImport(Lib)] public static partial ulong mpv_render_context_update(nint ctx);
    [LibraryImport(Lib)] public static partial void mpv_render_context_free(nint ctx);
    [LibraryImport(Lib)]
    public static partial void mpv_render_context_set_update_callback(
        nint ctx, delegate* unmanaged[Cdecl]<void*, void> callback, void* data);

    public static string Error(int code) => Marshal.PtrToStringUTF8(mpv_error_string(code)) ?? $"erreur {code}";

    public static void Check(int code, string what)
    {
        if (code < 0) throw new InvalidOperationException($"mpv, {what} : {Error(code)}");
    }

    /// <summary>Sans attendre mpv : le thread de l'interface dessine aussi les images, il ne doit jamais bloquer dessus.</summary>
    public static int Command(nint ctx, ulong userData, params ReadOnlySpan<string> args)
    {
        var ptrs = stackalloc nint[args.Length + 1];
        for (var i = 0; i < args.Length; i++) ptrs[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
        ptrs[args.Length] = 0;
        try { return mpv_command_async(ctx, userData, ptrs); }
        finally { for (var i = 0; i < args.Length; i++) Marshal.FreeCoTaskMem(ptrs[i]); }
    }
}
