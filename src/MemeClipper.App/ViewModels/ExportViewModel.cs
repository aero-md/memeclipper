using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MemeClipper.App.Captions;
using MemeClipper.App.Editing;
using MemeClipper.App.Services;
using MemeClipper.Core;

namespace MemeClipper.App.ViewModels;

public sealed partial class ExportViewModel(
    IClipEngine engine, IToolchain tools, Desktop desktop, ExportRequest request, Func<BandFiles, CaptionBands> drawBands,
    Action close, Action login, Action install) : ObservableObject
{
    public Operation Operation { get; } = new();
    public string FileName { get; } = Path.GetFileName(request.OutputPath);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDone), nameof(Summary))]
    public partial ExportResult? Result { get; private set; }

    [ObservableProperty] public partial string CopyLabel { get; private set; } = "Copier le fichier";

    public string DoneTitle { get; } = request.Gif is null ? "Ton clip est prêt" : "Ton GIF est prêt";
    public bool IsDone => Result is not null;

    public string Summary => Result is not { } r ? "" :
        $"{r.Width} × {r.Height}   {TimeText.Precise(r.Duration.TotalSeconds)}   {SizeText.Of(r.SizeBytes)}";

    [RelayCommand]
    public async Task StartAsync()
    {
        ExportResult? result = null;
        using var files = new BandFiles();
        if (await Operation.RunAsync("Préparation", async (p, ct) =>
                result = await engine.ExportAsync(request with { Bands = drawBands(files) }, p, ct))) Result = result;
        else if (Operation.Error is null) close();
    }

    [RelayCommand]
    private void OpenFolder() => Desktop.ShowInFolder(Result!.Path);

    [RelayCommand]
    private async Task CopyFileAsync()
    {
        var copied = false;
        // Le presse-papiers est partagé : une autre appli peut le tenir à cet instant.
        try { copied = await desktop.CopyFileAsync(Result!.Path); }
        catch (Exception) { }
        CopyLabel = copied ? "Copié, colle-le dans Discord" : "Copie impossible, réessaie";
    }

    [RelayCommand] private Task CopyDetailsAsync() => desktop.CopyTextAsync(Operation.Error?.Details ?? "");
    [RelayCommand] private void Login() => login();
    [RelayCommand] private void Install() => install();

    [RelayCommand]
    private async Task UpdateAsync()
    {
        if (!await Operation.UpdateAndRetryAsync(tools, StartAsync) && Operation.Error is null) close();
    }

    [RelayCommand]
    public void Close()
    {
        if (!Operation.IsRunning) close();
    }
}
