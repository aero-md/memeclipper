using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MemeClipper.App.Editing;
using MemeClipper.App.Services;
using MemeClipper.Core;

namespace MemeClipper.App.ViewModels;

public sealed record FormatChoice(OutputFormat Value, string Label);

/// <summary>Ce qui sort : format de fichier, taille, passages ou toute la vidéo.</summary>
public sealed partial class EditorViewModel
{
    public CaptionsViewModel Captions { get; } = new();
    public GifViewModel Gif { get; }

    public IReadOnlyList<FormatChoice> Formats { get; } = [new(OutputFormat.Mp4, "MP4"), new(OutputFormat.Gif, "GIF")];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGif), nameof(IsMp4), nameof(OutputSizeText), nameof(AsksFreezeSound))]
    public partial FormatChoice Format { get; set; }

    public bool IsGif => Format.Value == OutputFormat.Gif;
    public bool IsMp4 => !IsGif;

    partial void OnFormatChanged(FormatChoice value)
    {
        // Premier réglage, à l'ouverture de l'éditeur : rien à télécharger tant que rien n'est demandé.
        if (_services.Settings.Current.Format == value.Value) return;
        _services.Settings.Update(s => s with { Format = value.Value });
        if (IsGif)
        {
            PausePlayer();
            Gif.Show();
        }
        else Gif.Hide();
    }

    [RelayCommand]
    private void ShowRender()
    {
        PausePlayer();
        Gif.Show();
    }

    [RelayCommand]
    private void CompareRenders()
    {
        PausePlayer();
        Gif.CompareCommand.Execute(null);
    }

    // Passages gardés

    public bool HasCuts => Cuts.Items.Count > 0;
    public bool IsWholeVideo => !HasCuts;
    public string ExportLabel => HasCuts ? "Exporter" : "Exporter toute la vidéo";

    /// <summary>Durée de ce qui sera exporté.</summary>
    private double ClipLength => HasCuts ? Cuts.Total.TotalSeconds : Duration;

    /// <summary>Ce qu'enchaîne « Lire le résultat » : sans passage, la vidéo entière.</summary>
    private IReadOnlyList<ClipSegment> ResultItems => HasCuts ? Cuts.Items : [new(TimeSpan.Zero, Cuts.Duration)];

    // Taille

    /// <summary>Image de sortie sans les bandes, selon la règle du contrat (plafond sur le petit côté, dimensions paires).</summary>
    private PixelSize ImageSize(int limit)
    {
        var (width, height) = _size.Width > 0 ? _size : MediaWidth > 0 && MediaHeight > 0 ? (MediaWidth, MediaHeight) : (1280, 720);
        var rect = FrameMath.VisibleRect(FrameSettings, width, height);
        var (w, h) = (rect.Width, rect.Height);
        if (Mode.Value == FitMode.Stretch) w = h * FrameMath.AspectRatio(Aspect.Value, w, h);
        var scale = Math.Min(1, limit / Math.Min(w, h));
        static int Floor(double v) => Math.Max(2, 2 * (int)Math.Floor(v / 2 + 1e-6));
        static int Even(double v) => Math.Max(2, 2 * (int)Math.Round(v / 2, MidpointRounding.AwayFromZero));
        return scale >= 1 ? new(Floor(w), Floor(h)) : new(Math.Min(Floor(w), Even(w * scale)), Math.Min(Floor(h), Even(h * scale)));
    }

    private PixelSize OutputImage => IsGif ? Gif.ImageSize : ImageSize(Quality.Limit);

    /// <summary>Taille finale, bandes comprises.</summary>
    public string OutputSizeText
    {
        get
        {
            if (_size.Width <= 0 && IsMp4) return "";
            var size = IsGif ? Gif.OutputSize : Captions.WithBands(OutputImage, 2);
            return $"{size.Width} × {size.Height}";
        }
    }

    private void OnFrameChanged()
    {
        // Le constructeur pose encore ses valeurs de départ ; il rappelle à la fin.
        if (Format is null) return;
        var image = ImageSize(int.MaxValue);
        Captions.SetImageRatio((double)image.Width / image.Height);
        Gif.OnFrameChanged();
        OnPropertyChanged(nameof(OutputSizeText));
    }

    // Export

    [RelayCommand]
    public async Task ExportAsync()
    {
        PausePlayer();
        Gif.Suspend();
        try
        {
            if (Question() is { } question && !await AskAsync(question)) return;
            var path = await _desktop.PickExportFileAsync(FileNames.FromTitle(Source.Title), _services.Settings.Current.LastFolder, IsGif);
            if (path is null) return;
            _services.Settings.Update(s => s with { LastFolder = Path.GetDirectoryName(path) });
            await ExportToAsync(path);
        }
        finally { Gif.Resume(); }
    }

    private ConfirmViewModel? Question()
    {
        var length = TimeText.Short(ClipLength);
        var weight = IsGif && Gif.IsHuge
            ? Gif.Estimate is { } estimate ? $"Un GIF de {length} sera énorme : environ {estimate}." : $"Un GIF de {length} sera énorme."
            : null;
        if (IsWholeVideo)
            return new("Exporter toute la vidéo ?",
                $"Il n'y a aucun passage. La vidéo entière, {TimeText.Precise(ClipLength)}, sera exportée en {Format.Label}.", weight, "Exporter toute la vidéo");
        return weight is null ? null : new("Exporter ce GIF ?", $"{weight} En MP4, il serait bien plus léger.", null, "Exporter le GIF");
    }

    private async Task<bool> AskAsync(ConfirmViewModel question)
    {
        _showOverlay(question);
        var accepted = await question.Answer;
        _showOverlay(null);
        return accepted;
    }

    private Task ExportToAsync(string path)
    {
        Gif.Save();
        var image = OutputImage;
        var request = new ExportRequest(Source, [.. Cuts.Items], Quality.Value, FrameSettings,
            IsMuted || !HasAudio ? 0 : VolumePercent / 100, path, Gif: IsGif ? Gif.Settings : null, FreezeSound: FreezeSoundChoice.Value);
        var export = new ExportViewModel(_services.Engine, _services.Tools, _desktop, request, files => Captions.Write(files, image),
            () => _showOverlay(null), _login, _install);
        _showOverlay(export);
        return export.StartAsync();
    }
}
