namespace MemeClip.Core;

/// <summary>Un passage à garder, en temps de la vidéo source. End est exclu.</summary>
public sealed record ClipSegment(TimeSpan Start, TimeSpan End)
{
    public TimeSpan Duration => End - Start;
}

/// <summary>Plafond de hauteur (petit côté) ; ne suréchantillonne jamais au-delà de la source.</summary>
public enum OutputQuality { Source, P1080, P720, P480 }

public enum OutputAspect { Original, Wide16x9, Vertical9x16, Square1x1, Portrait4x5 }

public enum FitMode { Crop, Stretch }

/// <param name="CropX">Position du cadre dans la marge disponible : 0 = à gauche, 0.5 = centré, 1 = à droite.</param>
/// <param name="CropY">Idem en vertical : 0 = en haut, 1 = en bas. Ignorés en Stretch et en Original.</param>
public sealed record FrameSettings(OutputAspect Aspect, FitMode Mode, double CropX = 0.5, double CropY = 0.5);

/// <param name="Segments">Au moins un ; assemblés dans l'ordre de la liste.</param>
/// <param name="Volume">Gain linéaire de 0 à 3 (1 = inchangé). 0 = pas de piste audio.</param>
/// <param name="OutputPath">Chemin complet du .mp4 ; remplacé s'il existe (l'interface a déjà demandé).</param>
public sealed record ExportRequest(
    SourceVideo Source,
    IReadOnlyList<ClipSegment> Segments,
    OutputQuality Quality,
    FrameSettings Frame,
    double Volume,
    string OutputPath);

public sealed record ExportResult(string Path, long SizeBytes, TimeSpan Duration, int Width, int Height);