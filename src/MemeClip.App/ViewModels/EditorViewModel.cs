using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MemeClip.App.Editing;
using MemeClip.App.Playback;
using MemeClip.App.Services;
using MemeClip.Core;

namespace MemeClip.App.ViewModels;

public sealed record AspectChoice(OutputAspect Value, string Label, Geometry Icon);
public sealed record ModeChoice(FitMode Value, string Label);
public sealed record QualityChoice(OutputQuality Value, string Label, int Limit, bool IsEnabled);

public sealed partial class EditorViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly Desktop _desktop;
    private readonly Action<object?> _showOverlay;
    private readonly Action _login;
    private readonly Action _install;
    private readonly (double Width, double Height) _size;
    private IPlayer? _player;
    private bool _ended;
    private int _resultIndex = -1;

    public EditorViewModel(SourceVideo source, PreviewMedia preview, AppServices services, Desktop desktop,
        Action<object?> showOverlay, Action login, Action install)
    {
        (Source, Preview, _services, _desktop, _showOverlay, _login, _install) =
            (source, preview, services, desktop, showOverlay, login, install);
        Cuts = new(preview.Duration);
        Cuts.Changed += OnCutsChanged;
        _size = SourceSize();
        var side = (int)Math.Min(_size.Width, _size.Height);
        bool Fits(int limit) => side == 0 || side >= limit;
        Qualities =
        [
            new(OutputQuality.Source, "Source", int.MaxValue, true),
            new(OutputQuality.P1080, "1080p", 1080, Fits(1080)),
            new(OutputQuality.P720, "720p", 720, Fits(720)),
            new(OutputQuality.P480, "480p", 480, Fits(480)),
        ];
        Quality = Qualities[0];
        Aspect = Aspects[0];
        Mode = Modes[0];
    }

    public SourceVideo Source { get; }
    public PreviewMedia Preview { get; }
    public CutList Cuts { get; }
    public double Duration => Preview.Duration.TotalSeconds;
    public bool HasAudio => Preview.HasAudio;

    // Lecture

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    public partial double Position { get; private set; }

    [ObservableProperty] public partial bool IsPlaying { get; private set; }
    [ObservableProperty] public partial bool IsPlayingResult { get; private set; }
    [ObservableProperty] public partial ErrorInfo? PlayerError { get; private set; }

    [ObservableProperty] public partial double FrameDuration { get; private set; } = 1 / 30d;

    public string PositionText => TimeText.Precise(Position);
    public string DurationText => TimeText.Precise(Duration);
    private double Frame => FrameDuration;
    private double LastFrame => Math.Max(0, Duration - Frame);

    public void Attach(IPlayer player)
    {
        _player = player;
        PlayerError = null;
        player.MediaLoaded += OnLoaded;
        player.MediaFailed += OnFailed;
        player.PositionChanged += OnPlayerMoved;
        player.PausedChanged += OnPausedChanged;
        player.Ended += OnEnded;
        player.Load(Preview.Path);
    }

    public void Detach()
    {
        if (_player is not { } player) return;
        _player = null;
        player.MediaLoaded -= OnLoaded;
        player.MediaFailed -= OnFailed;
        player.PositionChanged -= OnPlayerMoved;
        player.PausedChanged -= OnPausedChanged;
        player.Ended -= OnEnded;
        IsPlaying = false;
        StopResult();
    }

    private void OnLoaded()
    {
        ApplyVolume();
        if (Position > 0) SeekTo(Position, true);
    }

    private void OnFailed(string reason) =>
        PlayerError = new("Impossible de lire l'aperçu de cette vidéo.", reason);

    private void OnPausedChanged()
    {
        IsPlaying = !_player!.IsPaused;
        if (!IsPlaying) StopResult();
    }

    private void OnEnded()
    {
        _ended = true;
        StopResult();
    }

    private void OnPlayerMoved()
    {
        FrameDuration = _player!.FrameDuration;
        Position = Math.Min(_player.Position, Duration);
        if (_resultIndex < 0 || !IsPlaying) return;
        var items = Cuts.Items;
        if (_resultIndex >= items.Count) { StopResult(); return; }
        var current = items[_resultIndex];
        if (Position < current.End.TotalSeconds - Frame / 2) return;
        if (_resultIndex == items.Count - 1)
        {
            StopResult();
            _player.Pause();
            SeekTo(current.End.TotalSeconds - Frame, true);
            return;
        }
        var next = items[++_resultIndex];
        if (next.Start > current.End) SeekTo(next.Start.TotalSeconds, true);
    }

    [RelayCommand]
    public void TogglePlay()
    {
        if (IsPlaying) { _player?.Pause(); return; }
        if (_ended || Position >= LastFrame - Frame / 2) SeekTo(0, true);
        _player?.Play();
    }

    [RelayCommand]
    public void TogglePlayResult()
    {
        if (IsPlayingResult) { _player?.Pause(); return; }
        if (Cuts.Items.Count == 0 || _player is null) return;
        _resultIndex = 0;
        IsPlayingResult = true;
        SeekTo(Cuts.Items[0].Start.TotalSeconds, true);
        // IsPlaying passe à vrai tout de suite : sinon une pause encore en route annulerait la lecture.
        IsPlaying = true;
        _player.Play();
    }

    private void StopResult()
    {
        _resultIndex = -1;
        IsPlayingResult = false;
    }

    [RelayCommand] private void PreviousFrame() => StepFrame(-1);
    [RelayCommand] private void NextFrame() => StepFrame(1);

    public void StepFrame(int direction)
    {
        StopResult();
        _ended = false;
        _player?.Step(direction);
    }

    public void SeekBy(double seconds)
    {
        StopResult();
        SeekTo(Position + seconds, true);
    }

    public void SeekToBound(int direction)
    {
        if (Cuts.Neighbour(TimeSpan.FromSeconds(Position), direction) is not { } bound) return;
        StopResult();
        SeekTo(bound.TotalSeconds, true);
    }

    /// <summary>Déplacement à la souris. Un glissé met en pause, un simple clic laisse la lecture continuer.</summary>
    public void Scrub(double seconds, bool exact)
    {
        StopResult();
        if (!exact && IsPlaying) _player?.Pause();
        SeekTo(seconds, exact);
    }

    private void SeekTo(double seconds, bool exact)
    {
        _ended = false;
        Position = Math.Clamp(seconds, 0, LastFrame);
        _player?.Seek(Position, exact);
    }

    // Passages

    public bool HasSelection => Cuts.Selected >= 0;
    public double SelectedStart => Cuts.SelectedItem?.Start.TotalSeconds ?? 0;
    public double SelectedEnd => Cuts.SelectedItem?.End.TotalSeconds ?? 0;
    public string SelectionText => Cuts.Items.Count switch
    {
        0 => "Aucun passage",
        1 => "Passage",
        var n => $"Passage {Cuts.Selected + 1} sur {n}",
    };
    public string SelectedLengthText => TimeText.Precise(Cuts.SelectedItem?.Duration.TotalSeconds ?? 0);
    public string TotalText => TimeText.Precise(Cuts.Total.TotalSeconds);

    private void OnCutsChanged()
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectedStart));
        OnPropertyChanged(nameof(SelectedEnd));
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(SelectedLengthText));
        OnPropertyChanged(nameof(TotalText));
        RemoveCutCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand] public void AddCut() => Cuts.Add(TimeSpan.FromSeconds(Position));
    [RelayCommand(CanExecute = nameof(HasSelection))] public void RemoveCut() => Cuts.RemoveSelected();
    [RelayCommand] public void MarkStart() => Cuts.MarkStart(TimeSpan.FromSeconds(Position));

    // L'image affichée fait partie du passage : la fin tombe donc juste après elle.
    [RelayCommand]
    public void MarkEnd() => Cuts.MarkEnd(TimeSpan.FromSeconds(Position >= LastFrame - Frame / 2 ? Duration : Position + Frame));

    public void TypeStart(double seconds)
    {
        if (!HasSelection) return;
        Cuts.SetStart(Cuts.Selected, TimeSpan.FromSeconds(seconds));
        Scrub(SelectedStart, true);
    }

    public void TypeEnd(double seconds)
    {
        if (!HasSelection) return;
        Cuts.SetEnd(Cuts.Selected, TimeSpan.FromSeconds(seconds));
        Scrub(SelectedEnd - Frame, true);
    }

    // Image

    public IReadOnlyList<AspectChoice> Aspects { get; } =
    [
        new(OutputAspect.Original, "Original", StreamGeometry.Parse("M1,3 H15 V13 H1 Z M3.5,10.5 L6.5,6.8 L9,9.8 L10.5,8.2 L12.5,10.5")),
        new(OutputAspect.Wide16x9, "16:9", StreamGeometry.Parse("M1,4 H15 V12 H1 Z")),
        new(OutputAspect.Vertical9x16, "9:16", StreamGeometry.Parse("M4,1 H12 V15 H4 Z")),
        new(OutputAspect.Square1x1, "1:1", StreamGeometry.Parse("M2.5,2.5 H13.5 V13.5 H2.5 Z")),
        new(OutputAspect.Portrait4x5, "4:5", StreamGeometry.Parse("M3,1.8 H13 V14.2 H3 Z")),
    ];

    public IReadOnlyList<ModeChoice> Modes { get; } = [new(FitMode.Crop, "Recadrer"), new(FitMode.Stretch, "Étirer")];
    public IReadOnlyList<QualityChoice> Qualities { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FrameSettings), nameof(HasFormat), nameof(OutputSizeText), nameof(FormatHint))]
    public partial AspectChoice Aspect { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FrameSettings), nameof(OutputSizeText), nameof(FormatHint))]
    public partial ModeChoice Mode { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutputSizeText))]
    public partial QualityChoice Quality { get; set; }

    [ObservableProperty][NotifyPropertyChangedFor(nameof(FrameSettings))] public partial double CropX { get; set; } = 0.5;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(FrameSettings))] public partial double CropY { get; set; } = 0.5;

    public bool HasFormat => Aspect.Value != OutputAspect.Original;
    public FrameSettings FrameSettings => new(Aspect.Value, Mode.Value, CropX, CropY);
    public string FormatHint => !HasFormat ? "L'image entière, sans changement."
        : Mode.Value == FitMode.Crop ? "Déplace le cadre sur la vidéo." : "Toute l'image, déformée.";

    /// <summary>Taille finale, selon la règle du contrat (plafond sur le petit côté, dimensions paires).</summary>
    public string OutputSizeText
    {
        get
        {
            if (_size.Width <= 0) return "";
            var rect = FrameMath.VisibleRect(FrameSettings, _size.Width, _size.Height);
            var (w, h) = (rect.Width, rect.Height);
            if (Mode.Value == FitMode.Stretch) w = h * FrameMath.AspectRatio(Aspect.Value, w, h);
            var scale = Math.Min(1, Quality.Limit / Math.Min(w, h));
            return $"{Even(w * scale)} × {Even(h * scale)}";
        }
    }

    private static int Even(double v) => Math.Max(2, 2 * (int)Math.Round(v / 2));

    private (double, double) SourceSize()
    {
        if (Source is { Width: > 0, Height: > 0 }) return (Source.Width, Source.Height);
        if (Source.AvailableHeights.Count == 0 || Preview.Height <= 0) return (0, 0);
        double height = Source.AvailableHeights.Max();
        return (height * Preview.Width / Preview.Height, height);
    }

    // Son

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeText))]
    public partial double VolumePercent { get; set; } = 100;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeText))]
    public partial bool IsMuted { get; set; }

    public string VolumeText => !HasAudio ? "Pas de son" : IsMuted ? "Muet" : $"{VolumePercent:0} %";

    partial void OnVolumePercentChanged(double value)
    {
        // Toucher au curseur, c'est vouloir entendre.
        IsMuted = false;
        ApplyVolume();
    }

    partial void OnIsMutedChanged(bool value) => ApplyVolume();

    [RelayCommand]
    public void ToggleMute()
    {
        if (HasAudio) IsMuted = !IsMuted;
    }

    private void ApplyVolume()
    {
        _player?.SetGain(VolumePercent / 100);
        _player?.SetMuted(IsMuted);
    }

    // Export

    [RelayCommand(CanExecute = nameof(HasSelection))]
    public async Task ExportAsync()
    {
        _player?.Pause();
        var path = await _desktop.PickExportFileAsync(FileNames.FromTitle(Source.Title), _services.Settings.Current.LastFolder);
        if (path is null || !HasSelection) return;
        _services.Settings.Update(s => s with { LastFolder = Path.GetDirectoryName(path) });
        await ExportToAsync(path);
    }

    public Task ExportToAsync(string path)
    {
        var request = new ExportRequest(Source, [.. Cuts.Items], Quality.Value, FrameSettings,
            IsMuted || !HasAudio ? 0 : VolumePercent / 100, path);
        var export = new ExportViewModel(_services.Engine, _desktop, request, () => _showOverlay(null), _login, _install);
        _showOverlay(export);
        return export.StartAsync();
    }

    [RelayCommand] private Task CopyDetailsAsync() => _desktop.CopyTextAsync(PlayerError?.Details ?? "");
}
