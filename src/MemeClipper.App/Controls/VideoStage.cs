using Avalonia;
using Avalonia.Controls;
using MemeClipper.Core;

namespace MemeClipper.App.Controls;

/// <summary>
/// Donne à ses enfants (vidéo et cadre) le plus grand rectangle aux bonnes proportions, bandes de légende comprises.
/// En Étirer ce sont celles de la sortie : la vidéo, qui remplit son contrôle, montre alors la vraie déformation.
/// Les bandes se collent à la partie gardée de l'image : on voit le résultat même pendant un recadrage.
/// </summary>
public sealed class VideoStage : Panel
{
    public static readonly StyledProperty<FrameSettings?> FrameProperty = AvaloniaProperty.Register<VideoStage, FrameSettings?>(nameof(Frame));
    public static readonly StyledProperty<double> MediaWidthProperty = AvaloniaProperty.Register<VideoStage, double>(nameof(MediaWidth));
    public static readonly StyledProperty<double> MediaHeightProperty = AvaloniaProperty.Register<VideoStage, double>(nameof(MediaHeight));
    /// <summary>Hauteur des bandes, relative à celle de l'image gardée ; 0 sans bande.</summary>
    public static readonly StyledProperty<double> TopBandProperty = AvaloniaProperty.Register<VideoStage, double>(nameof(TopBand));
    public static readonly StyledProperty<double> BottomBandProperty = AvaloniaProperty.Register<VideoStage, double>(nameof(BottomBand));

    static VideoStage() =>
        AffectsArrange<VideoStage>(FrameProperty, MediaWidthProperty, MediaHeightProperty, TopBandProperty, BottomBandProperty);

    public FrameSettings? Frame { get => GetValue(FrameProperty); set => SetValue(FrameProperty, value); }
    public double MediaWidth { get => GetValue(MediaWidthProperty); set => SetValue(MediaWidthProperty, value); }
    public double MediaHeight { get => GetValue(MediaHeightProperty); set => SetValue(MediaHeightProperty, value); }
    public double TopBand { get => GetValue(TopBandProperty); set => SetValue(TopBandProperty, value); }
    public double BottomBand { get => GetValue(BottomBandProperty); set => SetValue(BottomBandProperty, value); }

    /// <summary>Hauteur de bande qui amène son bord côté image à y. Agrandir une bande réduit l'image : on cherche par dichotomie.</summary>
    public double BandAt(bool top, double y, double min, double max)
    {
        while (max - min > 0.0005)
        {
            var middle = (min + max) / 2;
            var (_, above, below) = Place(Bounds.Size, top ? middle : TopBand, top ? BottomBand : middle);
            if (top ? above.Bottom < y : below.Top > y) min = middle;
            else max = middle;
        }
        return (min + max) / 2;
    }

    protected override Size MeasureOverride(Size available)
    {
        foreach (var child in Children) child.Measure(available);
        return default;
    }

    protected override Size ArrangeOverride(Size size)
    {
        var (media, above, below) = Place(size, TopBand, BottomBand);
        foreach (var child in Children) child.Arrange(child is CaptionView band ? band.IsTop ? above : below : media);
        return size;
    }

    private (Rect Media, Rect Above, Rect Below) Place(Size size, double top, double bottom)
    {
        var ratio = MediaWidth > 0 && MediaHeight > 0 ? MediaWidth / MediaHeight : 16 / 9d;
        if (Frame is { Mode: FitMode.Stretch } frame) ratio = FrameMath.AspectRatio(frame.Aspect, ratio, 1);
        var kept = Frame is null ? new(0, 0, ratio, 1) : FrameMath.VisibleRect(Frame, ratio, 1);
        // La place des bandes ne dépend pas de la position du cadre : le déplacer ne change pas l'échelle.
        var (above, below) = (top * kept.Height, bottom * kept.Height);
        var scale = Math.Min(size.Width / ratio, size.Height / (1 + above + below));
        var media = new Rect((size.Width - ratio * scale) / 2, (size.Height - (1 + above + below) * scale) / 2 + above * scale, ratio * scale, scale);
        var (left, width) = (media.X + kept.X * scale, kept.Width * scale);
        var (edge, floor) = (media.Y + kept.Y * scale, media.Y + (kept.Y + kept.Height) * scale);
        return (media, new(left, edge - above * scale, width, above * scale), new(left, floor, width, below * scale));
    }
}
