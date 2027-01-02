using System.Diagnostics;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MemeClipper.App.Captions;
using MemeClipper.App.Editing;
using MemeClipper.App.Gif;
using MemeClipper.App.Services;
using MemeClipper.Core;

namespace MemeClipper.App.ViewModels;

public sealed record EncoderChoice(GifEncoder Value, string Label);
public sealed record ZoomChoice(double Value, string Label);

/// <summary>Ce que l'éditeur demande de montrer.</summary>
/// <param name="Image">Taille naturelle de l'image de sortie, sans les bandes.</param>
public sealed record GifScene(IReadOnlyList<ClipSegment> Segments, double Length, FrameSettings Frame, PixelSize Image);

/// <summary>Dernier rendu d'un encodeur.</summary>
public sealed partial class GifRenderViewModel(EncoderChoice encoder) : ObservableObject
{
    private object? _key;

    public EncoderChoice Encoder { get; } = encoder;
    public string ChooseName => $"Choisir {Encoder.Label}";
    public string ImageName => $"Rendu {Encoder.Label}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WeightText), nameof(TotalText), nameof(SizeText), nameof(HasResult))]
    public partial GifPreviewResult? Result { get; private set; }

    [ObservableProperty] public partial GifClip? Clip { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ElapsedText))]
    public partial TimeSpan Elapsed { get; private set; }

    /// <summary>L'image affichée ne correspond plus aux réglages.</summary>
    [ObservableProperty] public partial bool IsStale { get; set; }

    public bool HasResult => Result is not null;
    public string WeightText => Result is { } r ? Editing.SizeText.Of(r.SizeBytes) : "";
    public string TotalText => Result is { } r ? Editing.SizeText.Of(r.EstimatedTotalBytes) : "";
    public string SizeText => Result is { } r ? $"{r.Width} × {r.Height}, {r.Fps:0.#} i/s" : "";
    public string ElapsedText => Clip is null ? "" : $"{Elapsed.TotalSeconds:0.0} s";

    public bool Matches(object key) => Clip is not null && key.Equals(_key);

    public void Accept(object key, GifPreviewResult result, GifClip clip, TimeSpan elapsed)
    {
        var old = Clip;
        (_key, Result, Clip, Elapsed, IsStale) = (key, result, clip, elapsed, false);
        old?.Dispose();
    }

    public void Clear()
    {
        var old = Clip;
        (_key, Result, Clip, IsStale) = (null, null, null, false);
        old?.Dispose();
    }
}

/// <summary>
/// Réglages du GIF et rendu en direct. L'extrait est ouvert une fois ; chaque réglage relance l'encodage après
/// un court délai et annule le précédent. L'ancien rendu reste affiché en attendant.
/// </summary>
public sealed partial class GifViewModel : ObservableObject
{
    public const double MinWidth = 120;
    private const int LargestWidth = 1920;
    private const double HugeAfter = 30;
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan SaveAfter = TimeSpan.FromMilliseconds(800);

    private readonly AppServices _services;
    private readonly Desktop _desktop;
    private readonly SourceVideo _source;
    private readonly CaptionsViewModel _captions;
    private readonly Func<GifScene> _scene;
    private readonly GifRenderViewModel[] _renders;

    private IGifPreview? _preview;
    private Task _opening = Task.CompletedTask;
    private Task _closing = Task.CompletedTask;
    private Task _rendering = Task.CompletedTask;
    private CancellationTokenSource? _render;
    private CancellationTokenSource? _save;
    private int _session;

    private BandFiles? _bandFiles;
    private CaptionBands _bands = CaptionBands.None;
    private (int Version, PixelSize Image) _bandsKey;
    private int _captionsVersion;
    private int _width;

    public GifViewModel(AppServices services, Desktop desktop, SourceVideo source, CaptionsViewModel captions, Func<GifScene> scene)
    {
        (_services, _desktop, _source, _captions, _scene) = (services, desktop, source, captions, scene);
        var saved = services.Settings.Current;
        _renders = [.. Encoders.Select(e => new GifRenderViewModel(e))];
        Encoder = Encoders.FirstOrDefault(e => e.Value == saved.GifEncoder) ?? Encoders[0];
        Compression = Math.Clamp(saved.GifCompression ?? 30, 0, 100);
        Fps = Math.Clamp(saved.GifFps ?? 20, 5, 50);
        _width = Math.Clamp(saved.GifWidth ?? 480, (int)MinWidth, LargestWidth);
        Zoom = Zooms[1];
        Shown = Current;
        captions.Changed += () =>
        {
            _captionsVersion++;
            Refresh();
        };
        _ready = true;
    }

    private readonly bool _ready;

    // Réglages

    public IReadOnlyList<EncoderChoice> Encoders { get; } = [new(GifEncoder.Gifski, "gifski"), new(GifEncoder.FFmpeg, "ffmpeg")];
    public IReadOnlyList<ZoomChoice> Zooms { get; } = [new(0, "Entier"), new(1, "100 %"), new(2, "200 %")];

    [ObservableProperty] public partial EncoderChoice Encoder { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompressionText))]
    public partial double Compression { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FpsText))]
    public partial double Fps { get; set; }

    /// <summary>Jamais plus large que la source. Le choix de l'utilisateur est gardé même quand un format étroit le limite.</summary>
    public double Width
    {
        get => Math.Min(_width, MaxWidth);
        set
        {
            // Un maximum qui baisse fait redescendre le curseur tout seul : ce n'est pas un choix.
            if (value == Width || value >= MaxWidth && _width >= MaxWidth) return;
            _width = (int)Math.Round(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(WidthText));
            Changed();
        }
    }

    public double MaxWidth => Math.Max(MinWidth, Math.Min(LargestWidth, _scene().Image.Width));

    public string CompressionText => $"{Compression:0}";
    public string FpsText => $"{Fps:0} i/s";
    public string WidthText => $"{Width:0} px";

    /// <summary>Image du GIF sans les bandes, à la largeur choisie.</summary>
    public PixelSize ImageSize
    {
        get
        {
            var (image, width) = (_scene().Image, (int)Width);
            return new(width, Math.Max(1, (int)Math.Round((double)width * image.Height / image.Width)));
        }
    }

    /// <summary>Taille annoncée par le moteur, qui fait foi ; calculée tant qu'aucun rendu ne correspond.</summary>
    public PixelSize OutputSize => Current is { Result: { } r } render && render.Matches(KeyOf(render))
        ? new(r.Width, r.Height) : _captions.WithBands(ImageSize, 1);

    public GifSettings Settings => For(Encoder);

    private GifSettings For(EncoderChoice encoder) => new(encoder.Value, (int)Compression, (int)Fps, (int)Width);

    partial void OnEncoderChanged(EncoderChoice value) => Changed();
    partial void OnCompressionChanged(double value) => Changed();
    partial void OnFpsChanged(double value) => Changed();

    private void Changed()
    {
        if (!_ready) return;
        OnPropertyChanged(nameof(Settings));
        Refresh();
        _ = SaveSoonAsync();
    }

    private async Task SaveSoonAsync()
    {
        _save?.Cancel();
        var save = _save = new();
        try { await Task.Delay(SaveAfter, save.Token); }
        catch (OperationCanceledException) { return; }
        Save();
    }

    public void Save()
    {
        _save?.Cancel();
        _save = null;
        var current = _services.Settings.Current;
        var next = current with { GifEncoder = Encoder.Value, GifCompression = (int)Compression, GifFps = (int)Fps, GifWidth = _width };
        if (next != current) _services.Settings.Update(_ => next);
    }

    // Avertissements

    public bool IsHuge => _scene().Length > HugeAfter;

    public string? LengthWarning => IsHuge ? $"GIF de {TimeText.Short(_scene().Length)} : le fichier sera énorme." : null;

    public string? ExcerptHint => _scene().Length > 10
        ? "Rendu des 10 premières secondes, poids estimé." : null;

    public bool IsExcerpt => _preview is { } p && p.TotalDuration - p.ExcerptDuration > TimeSpan.FromMilliseconds(50);

    /// <summary>Poids du fichier complet, si le rendu affiché correspond aux réglages.</summary>
    public string? Estimate => Current is { Result: not null, IsStale: false } r && r.Matches(KeyOf(r)) ? r.TotalText : null;

    // Rendu

    public Operation Opening { get; } = new();
    public GifClock Clock { get; } = new();
    public GifRenderViewModel Gifski => _renders[0];
    public GifRenderViewModel FFmpeg => _renders[1];
    private GifRenderViewModel Current => _renders.First(r => r.Encoder == Encoder);

    /// <summary>Rendu visible hors comparaison : celui de l'encodeur choisi, ou l'autre en attendant.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirstRender))]
    public partial GifRenderViewModel Shown { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning), nameof(IsSingle))]
    public partial bool IsShown { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    public partial bool IsSuspended { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSingle))]
    public partial bool IsComparing { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirstRender))]
    public partial bool IsRendering { get; private set; }
    [ObservableProperty] public partial ErrorInfo? RenderError { get; private set; }
    [ObservableProperty] public partial ZoomChoice Zoom { get; set; }
    [ObservableProperty] public partial Vector Pan { get; set; }

    public bool IsRunning => IsShown && !IsSuspended;
    public bool IsFirstRender => IsRendering && _renders.All(r => r.Clip is null);
    public bool IsSingle => !IsComparing;

    partial void OnZoomChanged(ZoomChoice value) => Pan = default;

    [RelayCommand]
    public void Show()
    {
        if (IsShown) return;
        IsShown = true;
        Open();
    }

    [RelayCommand]
    public void Hide()
    {
        if (!IsShown) return;
        IsShown = false;
        CancelRender();
        Opening.Cancel();
    }

    [RelayCommand]
    private void Compare()
    {
        IsComparing = !IsComparing;
        if (IsShown) Refresh(wait: false);
        else Show();
    }

    [RelayCommand]
    private void Choose(GifRenderViewModel render)
    {
        IsComparing = false;
        Encoder = render.Encoder;
        if (render.Clip is not null) Shown = render;
        UpdateLoop();
    }

    [RelayCommand] private void Retry() => Open();

    [RelayCommand]
    private async Task UpdateAsync()
    {
        var updated = await Opening.UpdateAndRetryAsync(_services.Tools, () => { Open(); return _opening; });
        if (!updated && Opening.Error is null) IsShown = false;
    }
    [RelayCommand] private Task CopyDetailsAsync() => _desktop.CopyTextAsync((Opening.Error ?? RenderError)?.Details ?? "");

    /// <summary>Format ou cadre modifiés : l'extrait reste bon, seul l'encodage est à refaire.</summary>
    public void OnFrameChanged()
    {
        OnPropertyChanged(nameof(MaxWidth));
        OnPropertyChanged(nameof(Width));
        OnPropertyChanged(nameof(WidthText));
        Refresh();
    }

    /// <summary>L'extrait ne correspond plus au montage.</summary>
    public void OnCutsChanged()
    {
        OnPropertyChanged(nameof(IsHuge));
        OnPropertyChanged(nameof(LengthWarning));
        OnPropertyChanged(nameof(ExcerptHint));
        Close();
    }

    /// <summary>Laisse le processeur à l'export.</summary>
    public void Suspend()
    {
        IsSuspended = true;
        CancelRender();
    }

    public void Resume()
    {
        IsSuspended = false;
        Refresh(wait: false);
    }

    private void Open()
    {
        if (_preview is not null) Refresh(wait: false);
        else if (_opening.IsCompleted || Opening.IsRunning) _opening = OpenAsync(_opening);
    }

    private async Task OpenAsync(Task previous)
    {
        var session = _session;
        // Une ouverture annulée finit d'abord de se nettoyer.
        await previous;
        await _closing;
        if (session != _session || !IsShown || _preview is not null) return;
        IGifPreview? opened = null;
        var segments = _scene().Segments;
        var done = await Opening.RunAsync("Préparation du rendu",
            async (p, ct) => opened = await _services.Engine.OpenGifPreviewAsync(_source, segments, p, ct));
        if (done && session == _session)
        {
            _preview = opened;
            OnPropertyChanged(nameof(IsExcerpt));
            Refresh(wait: false);
            return;
        }
        if (opened is not null) await opened.DisposeAsync();
        if (session == _session && Opening.Error is null) IsShown = false;
    }

    private void CancelRender()
    {
        _render?.Cancel();
        _render = null;
        IsRendering = false;
    }

    private void Refresh(bool wait = true)
    {
        if (_preview is not { } preview || !IsRunning) return;
        CancelRender();
        GifRenderViewModel[] targets = IsComparing ? [Current, .. _renders.Where(r => r != Current)] : [Current];
        RenderError = null;
        foreach (var render in _renders) render.IsStale = render.Clip is not null && !render.Matches(KeyOf(render));
        if (targets.All(r => r.Matches(KeyOf(r))))
        {
            Shown = Current;
            UpdateLoop();
            return;
        }
        var stop = _render = new();
        IsRendering = true;
        _rendering = RenderAsync(_rendering, preview, targets, wait, stop.Token);
    }

    private async Task RenderAsync(Task previous, IGifPreview preview, GifRenderViewModel[] targets, bool wait, CancellationToken ct)
    {
        await previous;
        try
        {
            if (wait) await Task.Delay(SettleTime, ct);
            ct.ThrowIfCancellationRequested();
            var bands = WriteBands();
            // L'un après l'autre : ensemble, ils se voleraient le processeur et les temps affichés seraient faux.
            foreach (var target in targets)
            {
                var key = KeyOf(target);
                if (target.Matches(key)) continue;
                try
                {
                    var start = Stopwatch.GetTimestamp();
                    var result = await preview.RenderAsync(For(target.Encoder), _scene().Frame, bands, ct);
                    var elapsed = Stopwatch.GetElapsedTime(start);
                    var clip = await GifClip.OpenAsync(result.Path, ct);
                    if (ct.IsCancellationRequested) clip.Dispose();
                    ct.ThrowIfCancellationRequested();
                    target.Accept(key, result, clip, elapsed);
                    OnPropertyChanged(nameof(IsFirstRender));
                }
                catch (Exception e) when (e is not OperationCanceledException) { RenderError = Explain(e); }
                if (target == Current) Shown = target;
                OnPropertyChanged(nameof(OutputSize));
                UpdateLoop();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { RenderError = Explain(e); }
        finally { if (!ct.IsCancellationRequested) IsRendering = false; }
    }

    /// <summary>La phrase habituelle parle de yt-dlp, qui n'a rien à voir avec un encodage.</summary>
    private static ErrorInfo Explain(Exception e)
    {
        var error = ErrorInfo.From(e);
        return e is ClipException { Code: not ClipError.Internal } ? error : error with { Message = "Ce rendu a échoué. Réessaie, ou change d'encodeur." };
    }

    private object KeyOf(GifRenderViewModel render) => (For(render.Encoder), _scene().Frame, _captionsVersion);

    private void UpdateLoop()
    {
        var clips = (IsComparing ? _renders : [Shown]).Select(r => r.Clip).OfType<GifClip>().ToArray();
        if (clips.Length > 0) Clock.Loop = Math.Max(0.02, clips.Max(c => c.Duration));
    }

    private CaptionBands WriteBands()
    {
        var key = (_captionsVersion, ImageSize);
        if (_bandFiles is not null && key == _bandsKey) return _bands;
        _bandFiles?.Dispose();
        _bandFiles = new();
        _bandsKey = key;
        return _bands = _captions.Write(_bandFiles, ImageSize);
    }

    /// <summary>Ferme l'extrait et rend sa place. Un nouveau rendu en rouvrira un.</summary>
    public void Close()
    {
        Hide();
        if (_preview is null && _bandFiles is null && !Opening.IsRunning) return;
        _session++;
        CancelRender();
        Opening.Cancel();
        RenderError = null;
        foreach (var render in _renders) render.Clear();
        var (preview, files, rendering) = (_preview, _bandFiles, _rendering);
        (_preview, _bandFiles) = (null, null);
        _closing = CloseAsync(_closing, rendering, preview, files);
        Operation.Track(_closing);
    }

    private static async Task CloseAsync(Task previous, Task rendering, IGifPreview? preview, BandFiles? files)
    {
        await previous;
        await rendering;
        files?.Dispose();
        try { if (preview is not null) await preview.DisposeAsync(); }
        // Un reste de fichier temporaire ne mérite pas de déranger l'utilisateur.
        catch (Exception) { }
    }
}
