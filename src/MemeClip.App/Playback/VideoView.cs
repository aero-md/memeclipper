using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;

namespace MemeClip.App.Playback;

/// <summary>
/// Surface vidéo libmpv dessinée dans la scène Avalonia : on peut donc poser
/// n'importe quel contrôle par-dessus (cadre de crop, boutons).
/// L'image remplit tout le contrôle : c'est le parent qui lui donne ses proportions.
/// Le lecteur vit tant que le contrôle est affiché, et se libère quand il est retiré.
/// </summary>
public sealed unsafe class VideoView : OpenGlControlBase, IPlayer
{
    private const ulong SeekId = 1;
    private const ulong LoadId = 2;

    // En passant du mono à la stéréo, mpv baisse le son de 3 dB. L'export garde le niveau d'origine : l'aperçu aussi.
    private const string MonoAsStereo = "lavfi=[pan=stereo|c0=c0|c1=c0]";

    /// <summary>Coupe la sortie audio (essais automatiques).</summary>
    public static bool Silent { get; set; }

    private nint _mpv;
    private nint _render;
    private GCHandle _self;
    private GlInterface? _gl;
    private string? _pendingFile;
    private int _frameQueued;
    private int _wakeQueued;
    private bool _fileLoaded;
    private bool _wasRendering;
    private bool _atEnd;
    private bool _seeking;
    private bool _lastSeekWasFast;
    private (double Time, bool Exact)? _nextSeek;

    public VideoView()
    {
        _mpv = Mpv.mpv_create();
        if (_mpv == 0) throw new InvalidOperationException("libmpv ne s'est pas initialisée.");
        foreach (var (name, value) in new[]
        {
            ("vo", "libmpv"), ("hwdec", "auto-safe"), ("config", "no"), ("ytdl", "no"),
            ("terminal", "no"), ("osc", "no"), ("osd-level", "0"), ("input-default-bindings", "no"),
            ("load-scripts", "no"), ("sub-auto", "no"), ("sid", "no"), ("audio-file-auto", "no"), ("aid", "no"),
            ("keep-open", "yes"), ("keepaspect", "no"), ("pause", "yes"), ("hr-seek", "yes"),
            // 300 % en gain linéaire correspond à 144 chez mpv, voir SetGain.
            ("volume-max", "200"), ("audio-client-name", "MemeClip"),
        })
            Mpv.Check(Mpv.mpv_set_option_string(_mpv, name, value), name);
        // Scripts Lua intégrés, inutiles ici. Leur liste change selon la version : un refus est sans conséquence.
        foreach (var script in new[] { "stats-overlay", "console", "auto-profiles", "select", "positioning", "commands", "context-menu" })
            _ = Mpv.mpv_set_option_string(_mpv, "load-" + script, "no");
        if (Silent) Mpv.Check(Mpv.mpv_set_option_string(_mpv, "ao", "null"), "ao");
        Mpv.Check(Mpv.mpv_initialize(_mpv), "initialize");

        _self = GCHandle.Alloc(this);
        Mpv.Check(Mpv.mpv_observe_property(_mpv, 0, "time-pos", Mpv.FormatDouble), "time-pos");
        Mpv.Check(Mpv.mpv_observe_property(_mpv, 0, "container-fps", Mpv.FormatDouble), "container-fps");
        Mpv.Check(Mpv.mpv_observe_property(_mpv, 0, "pause", Mpv.FormatFlag), "pause");
        Mpv.Check(Mpv.mpv_observe_property(_mpv, 0, "eof-reached", Mpv.FormatFlag), "eof-reached");
        Mpv.mpv_set_wakeup_callback(_mpv, &OnWakeup, (void*)GCHandle.ToIntPtr(_self));
    }

    public event Action? MediaLoaded;
    public event Action<string>? MediaFailed;
    public event Action? PositionChanged;
    public event Action? PausedChanged;
    public event Action? Ended;

    public double Position { get; private set; }
    public bool IsPaused { get; private set; } = true;
    public double FrameDuration { get; private set; } = 1 / 30d;

    public void Load(string path)
    {
        _pendingFile = path;
        if (_render != 0) LoadPending();
    }

    public void Play()
    {
        if (_atEnd) Seek(0, true);
        _lastSeekWasFast = false;
        Set("pause", "no");
    }

    public void Pause() => Set("pause", "yes");

    public void Step(int direction)
    {
        if (!_fileLoaded) return;
        _lastSeekWasFast = false;
        Command(0, direction > 0 ? "frame-step" : "frame-back-step");
    }

    /// <summary>Une seule demande à la fois chez mpv : pendant qu'il cherche, seule la dernière est retenue.</summary>
    public void Seek(double seconds, bool exact)
    {
        if (!_fileLoaded) return;
        MoveTo(seconds);
        if (_seeking) _nextSeek = (seconds, exact);
        else StartSeek(seconds, exact);
    }

    // mpv applique (volume / 100)³ : la racine cubique redonne le gain linéaire du contrat.
    public void SetGain(double gain) =>
        Set("volume", (100 * Math.Cbrt(Math.Clamp(gain, 0, 3))).ToString("0.###", CultureInfo.InvariantCulture));

    public void SetMuted(bool muted) => Set("mute", muted ? "yes" : "no");

    private void Set(string property, string value) => Command(0, "set", property, value);

    private void Command(ulong id, params ReadOnlySpan<string> args)
    {
        if (_mpv != 0) _ = Mpv.Command(_mpv, id, args);
    }

    private void StartSeek(double seconds, bool exact)
    {
        _seeking = true;
        _lastSeekWasFast = !exact;
        Command(SeekId, "seek", seconds.ToString("0.######", CultureInfo.InvariantCulture),
            exact ? "absolute+exact" : "absolute+keyframes");
    }

    private void FinishSeek()
    {
        if (!_seeking) return;
        _seeking = false;
        if (_nextSeek is not { } next) return;
        _nextSeek = null;
        StartSeek(next.Time, next.Exact);
    }

    private void MoveTo(double seconds)
    {
        if (Position == seconds) return;
        Position = seconds;
        PositionChanged?.Invoke();
    }

    private void LoadPending()
    {
        if (_pendingFile is null) return;
        Command(LoadId, "loadfile", _pendingFile);
        _pendingFile = null;
    }

    // La piste audio attend que le filtre soit choisi : ce qui est déjà en tampon n'y passerait pas.
    private void StartAudio()
    {
        for (var i = 0; i < 4; i++)
            if (Mpv.mpv_get_property(_mpv, $"track-list/{i}/demux-channel-count", Mpv.FormatDouble, out var channels) >= 0 && channels == 1)
                Set("af", MonoAsStereo);
        Set("aid", "auto");
    }

    private void DrainEvents()
    {
        Interlocked.Exchange(ref _wakeQueued, 0);
        // Un abonné peut fermer le lecteur : on revérifie à chaque tour.
        while (_mpv != 0)
        {
            var e = Mpv.mpv_wait_event(_mpv, 0);
            switch (e->Id)
            {
                case Mpv.EventNone:
                    return;
                case Mpv.EventCommandReply when e->Error < 0 && e->UserData == SeekId:
                    FinishSeek();
                    break;
                case Mpv.EventCommandReply when e->Error < 0 && e->UserData == LoadId:
                    MediaFailed?.Invoke(Mpv.Error(e->Error));
                    break;
                case Mpv.EventFileLoaded:
                    _fileLoaded = true;
                    StartAudio();
                    MediaLoaded?.Invoke();
                    break;
                case Mpv.EventEndFile:
                    var end = (Mpv.EventEndFileData*)e->Data;
                    _fileLoaded = false;
                    _seeking = false;
                    _nextSeek = null;
                    if (end->Reason == Mpv.EndFileError) MediaFailed?.Invoke(Mpv.Error(end->Error));
                    break;
                case Mpv.EventPlaybackRestart:
                    FinishSeek();
                    break;
                case Mpv.EventPropertyChange:
                    OnProperty((Mpv.EventProperty*)e->Data);
                    break;
            }
        }
    }

    private void OnProperty(Mpv.EventProperty* p)
    {
        if (p->Format == Mpv.FormatNone) return;
        switch (Marshal.PtrToStringUTF8(p->Name))
        {
            // Pendant une recherche, la position affichée est celle demandée, pas celle de l'image clé.
            case "time-pos" when !_seeking && !_lastSeekWasFast:
                MoveTo(Math.Max(0, *(double*)p->Data));
                break;
            case "container-fps" when *(double*)p->Data is > 1 and < 1000:
                FrameDuration = 1 / *(double*)p->Data;
                break;
            case "pause":
                IsPaused = *(int*)p->Data != 0;
                PausedChanged?.Invoke();
                break;
            case "eof-reached":
                _atEnd = *(int*)p->Data != 0;
                if (_atEnd) Ended?.Invoke();
                break;
        }
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        if (_mpv == 0) return;
        _gl = gl;
        fixed (byte* api = "opengl\0"u8)
        {
            var init = new Mpv.OpenGlInit { GetProcAddress = &GetProc, Context = (void*)GCHandle.ToIntPtr(_self) };
            var args = stackalloc Mpv.RenderParam[3];
            args[0] = new() { Type = Mpv.RenderParamApiType, Data = api };
            args[1] = new() { Type = Mpv.RenderParamOpenGlInit, Data = &init };
            args[2] = default;
            var code = Mpv.mpv_render_context_create(out _render, _mpv, args);
            if (code < 0)
            {
                _render = 0;
                var reason = Mpv.Error(code);
                Dispatcher.UIThread.Post(() => MediaFailed?.Invoke(reason));
                return;
            }
        }
        Mpv.mpv_render_context_set_update_callback(_render, &OnUpdate, (void*)GCHandle.ToIntPtr(_self));
        LoadPending();
        // Après une perte du contexte graphique, mpv a coupé la piste vidéo : on la rebranche.
        if (_wasRendering)
        {
            Set("vid", "no");
            Set("vid", "auto");
        }
        _wasRendering = true;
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

    protected override void OnOpenGlDeinit(GlInterface gl) => FreeRender();

    protected override void OnOpenGlLost()
    {
        FreeRender();
        base.OnOpenGlLost();
    }

    private void FreeRender()
    {
        if (_render == 0) return;
        Mpv.mpv_render_context_free(_render);
        _render = 0;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Shutdown();
    }

    // mpv exige que le rendu soit libéré avant lui ; la classe de base vient de le faire.
    private void Shutdown()
    {
        if (_mpv == 0) return;
        FreeRender();
        var mpv = _mpv;
        _mpv = 0;
        Mpv.mpv_set_wakeup_callback(mpv, null, null);
        Mpv.mpv_terminate_destroy(mpv);
        _self.Free();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void* GetProc(void* ctx, byte* name)
    {
        var view = (VideoView)GCHandle.FromIntPtr((nint)ctx).Target!;
        return (void*)view._gl!.GetProcAddress(Marshal.PtrToStringUTF8((nint)name)!);
    }

    // Les deux rappels suivants viennent d'un thread de mpv : interdit d'y rappeler mpv, on passe la main à l'interface.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnUpdate(void* ctx)
    {
        var view = (VideoView)GCHandle.FromIntPtr((nint)ctx).Target!;
        if (Interlocked.Exchange(ref view._frameQueued, 1) == 0)
            Dispatcher.UIThread.Post(view.RequestNextFrameRendering, DispatcherPriority.Render);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnWakeup(void* ctx)
    {
        var view = (VideoView)GCHandle.FromIntPtr((nint)ctx).Target!;
        if (Interlocked.Exchange(ref view._wakeQueued, 1) == 0)
            Dispatcher.UIThread.Post(view.DrainEvents, DispatcherPriority.Input);
    }
}
