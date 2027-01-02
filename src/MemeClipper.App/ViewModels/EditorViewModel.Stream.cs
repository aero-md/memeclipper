using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MemeClipper.App.Services;
using MemeClipper.Core;

namespace MemeClipper.App.ViewModels;

/// <summary>Ouverture de l'aperçu et reprise d'un flux distant : passages, réglages et position ne bougent pas.</summary>
public sealed partial class EditorViewModel
{
    private static readonly TimeSpan ShowWaitAfter = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ExpiryMargin = TimeSpan.FromSeconds(30);

    private CancellationTokenSource? _watch;
    private bool _wantsPlay;
    private bool _opened;
    private bool _allowRemote = true;
    private int _cuts;
    private DateTime _lastCut;
    private double _cutAt = double.NegativeInfinity;

    /// <summary>Renouvellement du flux, ou téléchargement d'une copie s'il est illisible.</summary>
    public Operation Stream { get; } = new();

    /// <summary>L'image se fait attendre. Reste faux pour les attentes trop courtes pour être remarquées.</summary>
    [ObservableProperty] public partial bool IsWaiting { get; private set; }

    private bool IsExpired => Preview.Remote?.ExpiresAt is { } end && DateTimeOffset.UtcNow > end - ExpiryMargin;

    private void OpenPreview()
    {
        PlayerError = null;
        if (RenewIfExpired()) return;
        _opened = false;
        _player?.Load(Preview, Position);
    }

    private void OnLoaded()
    {
        _opened = true;
        ApplyVolume();
        if (_wantsPlay) _player?.Play();
    }

    private void OnFailed(string reason)
    {
        if (Preview.Remote is null)
        {
            _wantsPlay = false;
            PlayerError = new("Impossible de lire l'aperçu de cette vidéo.", reason);
        }
        // Jamais ouvert : ce flux ne passe pas chez nous, il faut une copie. Sinon il a seulement expiré ou coupé.
        else if (!_opened && !IsExpired) _ = RenewAsync(allowRemote: false);
        else OnStreamCut();
    }

    /// <summary>Quand le réseau coupe, mpv saute de lui-même à la fin, ou ailleurs. Cette position-là n'est pas la nôtre.</summary>
    private bool IsStrayJump(double position)
    {
        if (Preview.Remote is null || !_opened || Math.Abs(position - Position) < 10) return false;
        // Deux fois au même endroit, ce n'est plus le réseau : la vidéo a un trou, on le suit.
        var isGap = position < Duration - 3 && Math.Abs(Position - _cutAt) < 10;
        if (!isGap) OnStreamCut();
        return !isGap;
    }

    /// <summary>mpv annonce une coupure réseau comme une fin de vidéo ; seule la position les distingue.</summary>
    private bool IsStreamCut()
    {
        if (Stream.IsRunning) return true;
        if (Preview.Remote is null || Position >= Duration - 3) return false;
        OnStreamCut();
        return true;
    }

    private void OnStreamCut()
    {
        if (Stream.IsRunning) return;
        // Un flux qui coupe sans arrêt ne vaut pas mieux qu'un flux illisible.
        _cuts = DateTime.UtcNow - _lastCut < TimeSpan.FromMinutes(1) ? _cuts + 1 : 1;
        _lastCut = DateTime.UtcNow;
        _cutAt = Position;
        _ = RenewAsync(allowRemote: _cuts < 3);
    }

    private bool RenewIfExpired()
    {
        if (!IsExpired || _player is null) return false;
        if (!Stream.IsRunning) _ = RenewAsync(_allowRemote);
        return true;
    }

    private async Task RenewAsync(bool allowRemote)
    {
        if (Stream.IsRunning || _player is not { } player) return;
        _allowRemote = allowRemote;
        StopResult();
        StopWatching();
        PlayerError = null;
        player.Pause();
        PreviewMedia? preview = null;
        var done = await Stream.RunAsync("Reprise de la vidéo",
            async (p, ct) => preview = await _services.Engine.PreparePreviewAsync(Source, p, ct, allowRemote));
        if (done)
        {
            Preview = preview!;
            // Une durée annoncée peut dépasser de peu celle du fichier : les passages doivent y tenir.
            Cuts.SetDuration(preview!.Duration);
            OnPropertyChanged(nameof(DurationText));
            Position = Math.Clamp(Position, 0, LastFrame);
        }
        // L'éditeur a été quitté, ou rouvert avec un autre lecteur.
        if (_player != player) return;
        if (done)
        {
            _opened = false;
            player.Load(Preview, Position);
            return;
        }
        _wantsPlay = false;
        PlayerError = Stream.Error ?? new("La lecture est interrompue. Ton montage est gardé.", null);
    }

    [RelayCommand]
    private Task RetryPreviewAsync()
    {
        _cuts = 0;
        // Même une copie locale illisible mérite un nouvel essai complet.
        return RenewAsync(_allowRemote);
    }

    [RelayCommand]
    private async Task UpdateAsync()
    {
        var failed = PlayerError;
        PlayerError = null;
        if (await Stream.UpdateAndRetryAsync(_services.Tools, RetryPreviewAsync)) PlayerError = PlayerError?.AfterUpdate();
        // Mise à jour annulée : l'échec d'avant est toujours là.
        else PlayerError = Stream.Error ?? failed;
    }

    private async void OnWaitingChanged()
    {
        FrameDuration = _player!.FrameDuration;
        StopWatching();
        if (!_player.IsWaiting)
        {
            // Un freeze sur la toute première image du passage : elle vient d'arriver.
            if (IsPlaying && _resultIndex >= 0 && _resultIndex < ResultItems.Count) HoldIfFrozen(ResultItems[_resultIndex]);
            return;
        }
        var watch = _watch = new();
        try
        {
            await Task.Delay(ShowWaitAfter, watch.Token);
            // L'image a pu arriver entre la fin du délai et la reprise ici : la barre resterait allumée.
            if (watch.IsCancellationRequested) return;
            IsWaiting = true;
            if (Preview.Remote is null) return;
            // Un long glissé enchaîne les recherches : tant que des images arrivent, le flux est vivant.
            for (var seen = -1; seen != _player.Arrivals;)
            {
                seen = _player.Arrivals;
                await Task.Delay(GiveUpAfter, watch.Token);
                if (watch.IsCancellationRequested) return;
            }
            StopWatching();
            OnStreamCut();
        }
        catch (OperationCanceledException) { }
    }

    private void StopWatching()
    {
        _watch?.Cancel();
        _watch = null;
        IsWaiting = false;
    }
}
