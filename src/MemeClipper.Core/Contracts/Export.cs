namespace MemeClipper.Core;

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

/// <summary>Bande de légende ajoutée au-dessus ou au-dessous de l'image, sans la recouvrir. L'interface dessine, le moteur assemble.</summary>
/// <param name="ImagePath">PNG opaque de la bande entière, texte compris. Lu seulement pendant l'appel.</param>
/// <param name="HeightRatio">Hauteur de la bande divisée par la hauteur de l'image de sortie sans bandes (0.05 à 1). Le PNG est mis à l'échelle à cette taille exacte.</param>
public sealed record CaptionBand(string ImagePath, double HeightRatio);

public sealed record CaptionBands(CaptionBand? Top = null, CaptionBand? Bottom = null)
{
    public static CaptionBands None { get; } = new();
}

public enum GifEncoder { Gifski, FFmpeg }

/// <param name="Compression">0 = la meilleure qualité, 100 = le fichier le plus léger. Même sens pour les deux encodeurs.</param>
/// <param name="Fps">De 5 à 50 ; jamais plus que la source.</param>
/// <param name="Width">Largeur de sortie en pixels, bandes comprises dans la hauteur ; jamais plus que la source.</param>
public sealed record GifSettings(GifEncoder Encoder, int Compression, int Fps, int Width);

/// <param name="Segments">Assemblés dans l'ordre de la liste. Vide = toute la vidéo.</param>
/// <param name="Volume">Gain linéaire de 0 à 3 (1 = inchangé). 0 = pas de piste audio.</param>
/// <param name="OutputPath">Chemin complet du .mp4 ou du .gif ; remplacé s'il existe (l'interface a déjà demandé).</param>
/// <param name="Bands">null = aucune bande. Quality ne plafonne que l'image, pas les bandes.</param>
/// <param name="Gif">null = MP4. Sinon GIF en boucle infinie ; Quality et Volume sont ignorés.</param>
public sealed record ExportRequest(
    SourceVideo Source,
    IReadOnlyList<ClipSegment> Segments,
    OutputQuality Quality,
    FrameSettings Frame,
    double Volume,
    string OutputPath,
    CaptionBands? Bands = null,
    GifSettings? Gif = null);

public sealed record ExportResult(string Path, long SizeBytes, TimeSpan Duration, int Width, int Height);