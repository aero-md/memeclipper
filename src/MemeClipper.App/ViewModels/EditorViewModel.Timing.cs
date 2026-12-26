using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MemeClipper.App.Editing;
using MemeClipper.Core;

namespace MemeClipper.App.ViewModels;

public sealed record FreezeSoundChoice(FreezeSound Value, string Label, string Hint);

/// <summary>Un freeze du passage choisi. Il reste le même objet pendant qu'on tire son curseur.</summary>
public sealed partial class FreezeViewModel(FreezeFrame freeze, CutList cuts, Action<double> show) : ObservableObject
{
    public const double MinHold = 0.1;
    public const double MaxHold = 5;

    public TimeSpan At { get; } = freeze.At;
    public string AtText => TimeText.Precise(At.TotalSeconds);
    public string HoldName => $"Durée du freeze à {AtText}";
    public string RemoveName => $"Supprimer le freeze à {AtText}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HoldText))]
    public partial double Hold { get; set; } = freeze.Hold.TotalSeconds;

    public string HoldText => $"{Hold.ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',')} s";

    // Arrondi : le curseur donne 1,2000000000000002.
    partial void OnHoldChanged(double value) => cuts.SetHold(At, TimeSpan.FromSeconds(Math.Round(value, 1)));

    [RelayCommand] private void Show() => show(At.TotalSeconds);
    [RelayCommand] private void Remove() => cuts.RemoveFreeze(At);
}

/// <summary>Vitesse et freezes : réglages, et lecture du résultat telle qu'elle sera exportée.</summary>
public sealed partial class EditorViewModel
{
    private static readonly TimeSpan DefaultHold = TimeSpan.FromSeconds(1);

    /// <summary>Crans du curseur, resserrés autour de 1.</summary>
    private static readonly double[] Speeds = [0.1, 0.25, 0.5, 0.75, 1, 1.25, 1.5, 2, 3, 4, 8];
    private static readonly int NormalSpeed = Array.IndexOf(Speeds, 1);

    private TimeSpan _lastFrozen;
    private double _lead;
    private bool _retimed;
    private CancellationTokenSource? _hold;

    public double MaxSpeedIndex => Speeds.Length - 1;

    public double SpeedIndex
    {
        get => Array.IndexOf(Speeds, SelectedSpeed) is >= 0 and var index ? index : NormalSpeed;
        set { if (HasSelection) Cuts.SetSpeed(Speeds[(int)Math.Clamp(Math.Round(value), 0, MaxSpeedIndex)]); }
    }

    private double SelectedSpeed => Cuts.SelectedItem?.Speed ?? 1;
    public string SpeedText => TimeText.Speed(SelectedSpeed);

    /// <summary>Ce que devient la durée du passage, quand elle change.</summary>
    public string? RetimedText => Cuts.SelectedItem is { } item && item.OutputDuration != item.Duration
        ? $"{TimeText.Precise(item.Duration.TotalSeconds)} de vidéo, {TimeText.Precise(item.OutputDuration.TotalSeconds)} dans le clip." : null;

    public ObservableCollection<FreezeViewModel> Freezes { get; } = [];
    public bool HasFreezes => Freezes.Count > 0;

    /// <summary>L'image affichée est dans un passage.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddFreezeCommand))]
    public partial bool CanFreeze { get; private set; }

    public IReadOnlyList<FreezeSoundChoice> FreezeSounds { get; } =
    [
        new(FreezeSound.Silence, "Coupé", "Silence pendant le freeze, puis le son reprend avec l'image."),
        new(FreezeSound.Continue, "Continu", "Le son ne s'arrête pas : il garde ensuite son avance sur l'image, jusqu'à la fin du passage."),
    ];

    [ObservableProperty] public partial FreezeSoundChoice FreezeSoundChoice { get; set; }

    /// <summary>Un seul réglage pour tout le clip : visible dès qu'un passage a un freeze, même si ce n'est pas celui-ci.</summary>
    public bool AsksFreezeSound => IsMp4 && HasAudio && Cuts.Items.Any(s => s.ActiveFreezes.Any());

    partial void OnPositionChanged(double value) => UpdateCanFreeze();

    private void UpdateCanFreeze() => CanFreeze = Cuts.IndexAt(TimeSpan.FromSeconds(Position), TimeSpan.FromSeconds(Frame)) >= 0;

    [RelayCommand(CanExecute = nameof(CanFreeze))]
    public void AddFreeze()
    {
        if (!CanFreeze) return;
        PausePlayer();
        Cuts.AddFreeze(TimeSpan.FromSeconds(Position), DefaultHold, TimeSpan.FromSeconds(Frame));
    }

    private void OnTimingChanged()
    {
        var active = Cuts.SelectedItem?.ActiveFreezes.ToList() ?? [];
        for (var i = Freezes.Count - 1; i >= 0; i--) if (active.All(f => f.At != Freezes[i].At)) Freezes.RemoveAt(i);
        for (var i = 0; i < active.Count; i++)
        {
            if (i >= Freezes.Count || Freezes[i].At != active[i].At) Freezes.Insert(i, new(active[i], Cuts, t => Scrub(t, true)));
            // Même temps dans un autre passage ou curseur tiré : dans les deux cas, la liste fait foi.
            else if (Math.Abs(Freezes[i].Hold - active[i].Hold.TotalSeconds) > 0.051) Freezes[i].Hold = active[i].Hold.TotalSeconds;
        }
        OnPropertyChanged(nameof(SpeedIndex));
        OnPropertyChanged(nameof(SpeedText));
        OnPropertyChanged(nameof(RetimedText));
        OnPropertyChanged(nameof(HasFreezes));
        OnPropertyChanged(nameof(AsksFreezeSound));
        UpdateCanFreeze();
        // Le curseur de vitesse s'entend tout de suite pendant la lecture du résultat.
        if (_retimed && _resultIndex >= 0 && _resultIndex < ResultItems.Count) _player?.SetSpeed(ResultItems[_resultIndex].Speed);
    }

    // Lecture du résultat

    /// <summary>Prépare la vitesse et les freezes du passage qui commence.</summary>
    private void EnterResultItem(ClipSegment item)
    {
        _lastFrozen = TimeSpan.MinValue;
        SetSoundLead(0);
        _player?.SetSpeed(item.Speed);
        _retimed = true;
    }

    private void SetSoundLead(double seconds)
    {
        if (_lead == seconds) return;
        _lead = seconds;
        _player?.SetSoundLead(seconds);
    }

    /// <summary>true si l'image affichée vient d'être figée.</summary>
    private bool HoldIfFrozen(ClipSegment item)
    {
        if (_hold is not null) return true;
        // Pendant une recherche, la position est celle demandée : l'image n'est pas encore là.
        if (_player!.IsWaiting) return false;
        if (item.ActiveFreezes.FirstOrDefault(f => f.At > _lastFrozen) is not { } freeze || Position < freeze.At.TotalSeconds - Frame / 2) return false;
        _lastFrozen = freeze.At;
        if (AsksFreezeSound && FreezeSoundChoice.Value == FreezeSound.Continue)
        {
            // Le lecteur tient l'image tout seul, le temps que le son prenne son avance.
            SetSoundLead(_lead + freeze.Hold.TotalSeconds * item.Speed);
            return true;
        }
        _ = HoldAsync(freeze);
        return true;
    }

    private async Task HoldAsync(FreezeFrame freeze)
    {
        var hold = _hold = new();
        _player!.Pause();
        // La suite passe par un délai, jamais par l'événement de pause : il est ignoré pendant un freeze.
        // À grande vitesse, le lecteur saute des images : on revient sur la bonne.
        if (Position > freeze.At.TotalSeconds + Frame / 2) _player.Seek(freeze.At.TotalSeconds, true);
        try { await Task.Delay(freeze.Hold, hold.Token); }
        catch (OperationCanceledException) { return; }
        if (_hold != hold) return;
        _hold = null;
        _player?.Play();
    }

    /// <summary>Hors du résultat, la vidéo se lit telle quelle.</summary>
    private void ResetTiming()
    {
        if (_retimed)
        {
            _retimed = false;
            SetSoundLead(0);
            _player?.SetSpeed(1);
        }
        if (_hold is not { } hold) return;
        _hold = null;
        hold.Cancel();
        // Le lecteur est déjà en pause : il n'annoncera rien.
        if (_wantsPlay) _player?.Play();
        else IsPlaying = false;
    }
}