namespace MemeClipper.Core;

public readonly record struct FrameRect(double X, double Y, double Width, double Height);

/// <summary>Calcul du cadre, partagé par l'aperçu et l'export pour qu'ils montrent la même chose.</summary>
public static class FrameMath
{
    /// <summary>Rapport largeur/hauteur de sortie.</summary>
    public static double AspectRatio(OutputAspect aspect, double width, double height) => aspect switch
    {
        OutputAspect.Wide16x9 => 16d / 9,
        OutputAspect.Vertical9x16 => 9d / 16,
        OutputAspect.Square1x1 => 1,
        OutputAspect.Portrait4x5 => 4d / 5,
        _ => width / height,
    };

    /// <summary>Zone de la source conservée, dans l'unité de width/height. Toute l'image en Stretch et en Original.</summary>
    public static FrameRect VisibleRect(FrameSettings frame, double width, double height)
    {
        if (frame.Mode == FitMode.Stretch || frame.Aspect == OutputAspect.Original)
            return new(0, 0, width, height);
        var ratio = AspectRatio(frame.Aspect, width, height);
        var w = Math.Min(width, height * ratio);
        var h = Math.Min(height, width / ratio);
        return new((width - w) * Math.Clamp(frame.CropX, 0, 1), (height - h) * Math.Clamp(frame.CropY, 0, 1), w, h);
    }
}