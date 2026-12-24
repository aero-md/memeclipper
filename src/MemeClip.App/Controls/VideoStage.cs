using Avalonia;
using Avalonia.Controls;
using MemeClip.Core;

namespace MemeClip.App.Controls;

/// <summary>
/// Donne à ses enfants (vidéo et cadre) le plus grand rectangle aux bonnes proportions.
/// En Étirer ce sont celles de la sortie : la vidéo, qui remplit son contrôle, montre alors la vraie déformation.
/// </summary>
public sealed class VideoStage : Panel
{
    public static readonly StyledProperty<FrameSettings?> FrameProperty = AvaloniaProperty.Register<VideoStage, FrameSettings?>(nameof(Frame));
    public static readonly StyledProperty<double> MediaWidthProperty = AvaloniaProperty.Register<VideoStage, double>(nameof(MediaWidth));
    public static readonly StyledProperty<double> MediaHeightProperty = AvaloniaProperty.Register<VideoStage, double>(nameof(MediaHeight));

    static VideoStage() => AffectsArrange<VideoStage>(FrameProperty, MediaWidthProperty, MediaHeightProperty);

    public FrameSettings? Frame { get => GetValue(FrameProperty); set => SetValue(FrameProperty, value); }
    public double MediaWidth { get => GetValue(MediaWidthProperty); set => SetValue(MediaWidthProperty, value); }
    public double MediaHeight { get => GetValue(MediaHeightProperty); set => SetValue(MediaHeightProperty, value); }

    protected override Size MeasureOverride(Size available)
    {
        foreach (var child in Children) child.Measure(available);
        return default;
    }

    protected override Size ArrangeOverride(Size size)
    {
        var ratio = MediaWidth > 0 && MediaHeight > 0 ? MediaWidth / MediaHeight : 16 / 9d;
        if (Frame is { Mode: FitMode.Stretch } frame) ratio = FrameMath.AspectRatio(frame.Aspect, ratio, 1);
        var w = Math.Min(size.Width, size.Height * ratio);
        var h = w / ratio;
        var rect = new Rect((size.Width - w) / 2, (size.Height - h) / 2, w, h);
        foreach (var child in Children) child.Arrange(rect);
        return size;
    }
}
