using System.ComponentModel;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MemeClipper.App.Captions;
using MemeClipper.Core;

namespace MemeClipper.App.ViewModels;

public sealed record BandColorChoice(bool IsDark, string Label);

/// <summary>Une bande de légende, en haut ou en bas.</summary>
public sealed partial class CaptionViewModel : ObservableObject
{
    public const double MinHeight = 5;
    public const double MaxHeight = 100;

    private double _imageRatio = 16 / 9d;

    public CaptionViewModel(string place)
    {
        Place = place;
        Color = Colors[0];
    }

    public string Place { get; }
    public string Title => $"Bande {Place}";
    public string AddName => $"Ajouter une bande {Place}";
    public string RemoveName => $"Retirer la bande {Place}";
    public string TextName => $"Texte {Place}";
    public string ColorName => $"Couleur de la bande {Place}";
    public string HeightName => $"Hauteur de la bande {Place}";

    public IReadOnlyList<BandColorChoice> Colors { get; } = [new(true, "Noire"), new(false, "Blanche")];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeightRatio))]
    public partial bool IsOn { get; private set; }

    [ObservableProperty] public partial string Text { get; set; } = "";
    [ObservableProperty] public partial BandColorChoice Color { get; set; }

    /// <summary>En pour cent de la hauteur de l'image.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeightRatio), nameof(HeightText))]
    public partial double HeightPercent { get; set; } = 20;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Warning))]
    public partial CaptionLayout? Layout { get; private set; }

    /// <summary>0 sans bande.</summary>
    public double HeightRatio => IsOn ? Math.Clamp(HeightPercent, MinHeight, MaxHeight) / 100 : 0;
    public string HeightText => $"{HeightPercent:0} %";

    public string? Warning => Layout?.Fit switch
    {
        CaptionFit.Small => "Texte petit : agrandis la bande ou raccourcis-le.",
        CaptionFit.Cut => "Trop de texte : la fin est coupée.",
        _ => null,
    };

    /// <summary>Largeur de l'image de sortie divisée par sa hauteur.</summary>
    public void SetImageRatio(double ratio)
    {
        if (ratio == _imageRatio) return;
        _imageRatio = ratio;
        Compose();
    }

    [RelayCommand] private void Add() => IsOn = true;
    [RelayCommand] private void Remove() => IsOn = false;

    partial void OnIsOnChanged(bool value) => Compose();
    partial void OnTextChanged(string value) => Compose();
    partial void OnColorChanged(BandColorChoice value) => Compose();
    partial void OnHeightPercentChanged(double value) => Compose();

    private void Compose()
    {
        var old = Layout;
        Layout = IsOn ? new(Text, Color.IsDark, HeightRatio / _imageRatio) : null;
        old?.Dispose();
    }

    public CaptionBand? Write(BandFiles files, PixelSize image)
    {
        if (Layout is not { } layout) return null;
        return new(files.Write(layout, new(image.Width, BandHeight(image.Height, 1))), HeightRatio);
    }

    /// <param name="step">2 pour un MP4, dont les dimensions sont paires.</param>
    public int BandHeight(int imageHeight, int step) =>
        IsOn ? Math.Max(step, step * (int)Math.Round(imageHeight * HeightRatio / step, MidpointRounding.AwayFromZero)) : 0;
}

public sealed class CaptionsViewModel
{
    public CaptionsViewModel()
    {
        Top.PropertyChanged += OnChanged;
        Bottom.PropertyChanged += OnChanged;
    }

    public CaptionViewModel Top { get; } = new("en haut");
    public CaptionViewModel Bottom { get; } = new("en bas");

    /// <summary>Le dessin d'une bande a changé.</summary>
    public event Action? Changed;

    public void SetImageRatio(double ratio)
    {
        Top.SetImageRatio(ratio);
        Bottom.SetImageRatio(ratio);
    }

    public CaptionBands Write(BandFiles files, PixelSize image) => new(Top.Write(files, image), Bottom.Write(files, image));

    public PixelSize WithBands(PixelSize image, int step) =>
        new(image.Width, image.Height + Top.BandHeight(image.Height, step) + Bottom.BandHeight(image.Height, step));

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CaptionViewModel.Layout)) Changed?.Invoke();
    }
}
