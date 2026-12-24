using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;

namespace MemeClip.App.Playback;

/// <summary>
/// Surface vidéo libmpv dessinée dans la scène Avalonia : on peut donc poser
/// n'importe quel contrôle par-dessus (cadre de crop, boutons).
/// </summary>
public sealed unsafe class VideoView : OpenGlControlBase
{
    private nint _mpv;
    private nint _render;
    private GCHandle _self;
    private GlInterface? _gl;
    private string? _pending;
    private int _frameQueued;

    public VideoView()
    {
        _mpv = Mpv.mpv_create();
        if (_mpv == 0) throw new InvalidOperationException("libmpv ne s'est pas initialisée.");
        foreach (var (name, value) in new[]
        {
            ("vo", "libmpv"), ("hwdec", "auto-safe"), ("config", "no"), ("ytdl", "no"),
            ("terminal", "no"), ("osc", "no"), ("input-default-bindings", "no"),
            ("keep-open", "yes"), ("pause", "yes"), ("hr-seek", "yes"), ("volume-max", "300"),
        })
            Mpv.Check(Mpv.mpv_set_option_string(_mpv, name, value), name);
        Mpv.Check(Mpv.mpv_initialize(_mpv), "initialize");
        _self = GCHandle.Alloc(this);
    }

    public void Load(string path)
    {
        _pending = path;
        if (_render != 0) LoadPending();
    }

    public void Set(string property, string value) => Mpv.mpv_set_property_string(_mpv, property, value);

    public string? Get(string property)
    {
        var p = Mpv.mpv_get_property_string(_mpv, property);
        if (p == 0) return null;
        var s = Marshal.PtrToStringUTF8(p);
        Mpv.mpv_free(p);
        return s;
    }

    public double GetDouble(string property) =>
        Mpv.mpv_get_property(_mpv, property, Mpv.FormatDouble, out var v) >= 0 ? v : 0;

    /// <param name="exact">false pendant un glissé (image clé, rapide), true au relâchement.</param>
    public void Seek(double seconds, bool exact) =>
        Mpv.Command(_mpv, "seek", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
            exact ? "absolute+exact" : "absolute+keyframes");

    private void LoadPending()
    {
        if (_pending is null) return;
        Mpv.Check(Mpv.Command(_mpv, "loadfile", _pending), "loadfile");
        _pending = null;
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        _gl = gl;
        fixed (byte* api = "opengl\0"u8)
        {
            var init = new Mpv.OpenGlInit { GetProcAddress = &GetProc, Context = (void*)GCHandle.ToIntPtr(_self) };
            var args = stackalloc Mpv.RenderParam[3];
            args[0] = new() { Type = Mpv.RenderParamApiType, Data = api };
            args[1] = new() { Type = Mpv.RenderParamOpenGlInit, Data = &init };
            args[2] = default;
            Mpv.Check(Mpv.mpv_render_context_create(out _render, _mpv, args), "render_context_create");
        }
        Mpv.mpv_render_context_set_update_callback(_render, &OnUpdate, (void*)GCHandle.ToIntPtr(_self));
        LoadPending();
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (_render == 0) return;
        Interlocked.Exchange(ref _frameQueued, 0);
        Mpv.mpv_render_context_update(_render);
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var size = PixelSize.FromSize(Bounds.Size, scale);
        var fbo = new Mpv.OpenGlFbo { Fbo = fb, Width = Math.Max(1, size.Width), Height = Math.Max(1, size.Height) };
        var flip = 1;
        var args = stackalloc Mpv.RenderParam[3];
        args[0] = new() { Type = Mpv.RenderParamOpenGlFbo, Data = &fbo };
        args[1] = new() { Type = Mpv.RenderParamFlipY, Data = &flip };
        args[2] = default;
        Mpv.mpv_render_context_render(_render, args);
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        if (_render == 0) return;
        Mpv.mpv_render_context_free(_render);
        _render = 0;
    }

    /// <summary>À appeler une fois, à la fermeture de la fenêtre.</summary>
    public void Shutdown()
    {
        if (_mpv == 0 || _render != 0) return;
        Mpv.mpv_terminate_destroy(_mpv);
        _mpv = 0;
        _self.Free();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void* GetProc(void* ctx, byte* name)
    {
        var view = (VideoView)GCHandle.FromIntPtr((nint)ctx).Target!;
        return (void*)view._gl!.GetProcAddress(Marshal.PtrToStringUTF8((nint)name)!);
    }

    // Appelé depuis un thread de mpv : interdit d'y rappeler mpv, on ne fait que demander une image.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnUpdate(void* ctx)
    {
        var view = (VideoView)GCHandle.FromIntPtr((nint)ctx).Target!;
        if (Interlocked.Exchange(ref view._frameQueued, 1) == 0)
            Dispatcher.UIThread.Post(view.RequestNextFrameRendering, DispatcherPriority.Render);
    }
}