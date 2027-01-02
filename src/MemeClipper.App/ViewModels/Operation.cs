using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MemeClipper.App.Services;
using MemeClipper.Core;

namespace MemeClipper.App.ViewModels;

/// <summary>Un travail long du moteur : progression, annulation, erreur. Un seul à la fois par instance.</summary>
public sealed partial class Operation : ObservableObject
{
    private static readonly HashSet<Operation> Active = [];
    private static readonly HashSet<Task> Cleanups = [];
    private CancellationTokenSource? _cts;
    private Task _work = Task.CompletedTask;

    [ObservableProperty] public partial bool IsRunning { get; private set; }
    [ObservableProperty] public partial string Label { get; private set; } = "";
    [ObservableProperty] public partial string? Detail { get; private set; }
    [ObservableProperty] public partial double Percent { get; private set; }
    [ObservableProperty] public partial bool IsIndeterminate { get; private set; } = true;
    [ObservableProperty] public partial string PercentText { get; private set; } = "";
    [ObservableProperty] public partial ErrorInfo? Error { get; set; }

    /// <summary>true si le travail est allé au bout, false s'il a échoué (voir Error) ou a été annulé.</summary>
    public async Task<bool> RunAsync(string label, Func<IProgress<WorkProgress>, CancellationToken, Task> work)
    {
        if (IsRunning) return false;
        using var cts = _cts = new();
        Error = null;
        Report(label, null, null);
        IsRunning = true;
        Active.Add(this);
        CancelCommand.NotifyCanExecuteChanged();
        // Progress<T> repasse par le thread de l'interface ; un rapport en retard est ignoré.
        var progress = new Progress<WorkProgress>(p =>
        {
            if (_cts == cts && !cts.IsCancellationRequested) Report(LabelOf(p.Stage), p.Fraction, p.Detail);
        });
        try
        {
            _work = work(progress, cts.Token);
            await _work;
            return !cts.IsCancellationRequested;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { return false; }
        catch (Exception e)
        {
            if (!cts.IsCancellationRequested) Error = ErrorInfo.From(e);
            return false;
        }
        finally
        {
            _cts = null;
            Active.Remove(this);
            IsRunning = false;
            CancelCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Met à jour yt-dlp, puis relance ce qui avait échoué. false si la mise à jour n'est pas allée au bout.</summary>
    public async Task<bool> UpdateAndRetryAsync(IToolchain tools, Func<Task> retry)
    {
        if (!await RunAsync("Mise à jour de yt-dlp", tools.UpdateDownloaderAsync)) return false;
        await retry();
        Error = Error?.AfterUpdate();
        return true;
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    public void Cancel()
    {
        if (_cts is not { IsCancellationRequested: false } cts) return;
        Report("Annulation…", null, null);
        cts.Cancel();
        CancelCommand.NotifyCanExecuteChanged();
    }

    private bool CanCancel => _cts is { IsCancellationRequested: false };

    /// <summary>Nettoyage sans affichage, à laisser finir avant de quitter.</summary>
    public static async void Track(Task cleanup)
    {
        Cleanups.Add(cleanup);
        await cleanup;
        Cleanups.Remove(cleanup);
    }

    /// <summary>Annule tout et laisse au moteur le temps de tuer ses processus et de nettoyer.</summary>
    public static async Task StopAllAsync(TimeSpan patience)
    {
        var running = Active.ToArray();
        foreach (var operation in running) operation.Cancel();
        var all = Task.WhenAll([.. running.Select(o => o._work), .. Cleanups]);
        await Task.WhenAny(all, Task.Delay(patience));
        _ = all.Exception;
    }

    private void Report(string label, double? fraction, string? detail)
    {
        Label = label;
        Detail = detail;
        IsIndeterminate = fraction is null;
        Percent = Math.Clamp(fraction ?? 0, 0, 1) * 100;
        PercentText = fraction is null ? "" : $"{Math.Floor(Percent):0} %";
    }

    private static string LabelOf(WorkStage stage) => stage switch
    {
        WorkStage.InstallingTools => "Installation des outils",
        WorkStage.Downloading => "Téléchargement",
        WorkStage.Encoding => "Création du clip",
        _ => "Dernières touches",
    };
}
