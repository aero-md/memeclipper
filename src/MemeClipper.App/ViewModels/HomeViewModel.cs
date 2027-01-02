using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MemeClipper.App.Editing;
using MemeClipper.App.Services;
using MemeClipper.Core;

namespace MemeClipper.App.ViewModels;

public sealed partial class HomeViewModel(
    IClipEngine engine, IToolchain tools, Desktop desktop, Action<SourceVideo, PreviewMedia> open, Action login, Action install) : ObservableObject
{
    private SourceVideo? _chosen;
    private CancellationTokenSource? _thumbnails;

    public Operation Operation { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    public partial string Url { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChoices))]
    public partial IReadOnlyList<VideoChoice> Choices { get; private set; } = [];

    public bool HasChoices => Choices.Count > 0;

    private bool CanOpen => !string.IsNullOrWhiteSpace(Url);

    partial void OnUrlChanged(string value)
    {
        Operation.Error = null;
        _chosen = null;
        ClearChoices();
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task OpenAsync()
    {
        // Après un échec de téléchargement, on reprend la vidéo déjà choisie.
        if (_chosen is { } again)
        {
            await PrepareAsync(again);
            return;
        }

        ClearChoices();
        IReadOnlyList<SourceVideo> found = [];
        var ok = await Operation.RunAsync("Lecture du lien", async (_, ct) => found = await engine.ResolveAsync(Url.Trim(), ct));
        if (!ok) LeaveIfToolsMissing();
        else if (found.Count == 1) await PrepareAsync(found[0]);
        else ShowChoices(found);
    }

    [RelayCommand]
    private Task ChooseAsync(VideoChoice choice) => PrepareAsync(choice.Video);

    /// <summary>Colle le presse-papiers. Un lien est ouvert aussitôt ; sinon false, et le collage normal reprend la main.</summary>
    public async Task<bool> PasteAsync()
    {
        string? text;
        try { text = (await desktop.ReadTextAsync())?.Trim(); }
        catch (Exception) { return false; }
        if (Operation.IsRunning || !Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return false;
        Url = text;
        OpenCommand.Execute(null);
        return true;
    }

    public void Reset() => Url = "";

    [RelayCommand] private void Login() => login();
    [RelayCommand] private void Install() => install();
    [RelayCommand] private Task UpdateAsync() => Operation.UpdateAndRetryAsync(tools, OpenAsync);
    [RelayCommand] private Task CopyDetailsAsync() => desktop.CopyTextAsync(Operation.Error?.Details ?? "");

    private async Task PrepareAsync(SourceVideo source)
    {
        _chosen = source;
        PreviewMedia? preview = null;
        if (await Operation.RunAsync("Préparation de l'aperçu", async (p, ct) => preview = await engine.PreparePreviewAsync(source, p, ct)))
        {
            _chosen = null;
            open(source, preview!);
            return;
        }
        // Annulé : on revient au choix ou au lien, sans rien garder.
        if (Operation.Error is null) _chosen = null;
        LeaveIfToolsMissing();
    }

    private void LeaveIfToolsMissing()
    {
        if (Operation.Error?.OffersInstall == true) install();
    }

    private void ShowChoices(IReadOnlyList<SourceVideo> videos)
    {
        Choices = [.. videos.Select(v => new VideoChoice(v))];
        _thumbnails = new();
        foreach (var choice in Choices) _ = choice.LoadThumbnailAsync(_thumbnails.Token);
    }

    private void ClearChoices()
    {
        _thumbnails?.Cancel();
        _thumbnails = null;
        Choices = [];
    }
}

public sealed partial class VideoChoice(SourceVideo video) : ObservableObject
{
    public SourceVideo Video { get; } = video;
    public string Number { get; } = $"{video.PlaylistIndex}";
    public string Title { get; } = video.Title;
    public string Length { get; } = video.Duration > TimeSpan.Zero ? TimeText.Short(video.Duration.TotalSeconds) : "";

    [ObservableProperty] public partial Bitmap? Thumbnail { get; private set; }

    public async Task LoadThumbnailAsync(CancellationToken ct)
    {
        var bitmap = await Thumbnails.LoadAsync(Video.ThumbnailUrl, 192, ct);
        if (!ct.IsCancellationRequested) Thumbnail = bitmap;
    }
}
