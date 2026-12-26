using System.Globalization;
using System.Text;

namespace MemeClipper.Core.Media;

/// <param name="Height">Bandes comprises.</param>
internal sealed record GifShape(int Width, int ImageHeight, int Height, FrameRate Rate, int Frames, TimeSpan Duration)
{
    /// <summary>Poids des images brutes en 4:4:4, ce qui passe dans le tuyau ou dans le fichier intermédiaire.</summary>
    public long RawBytes => 3L * Width * Height * Frames;
}

/// <summary>Calculs purs du GIF : dimensions, cadence, graphe d'images et correspondance de Compression.</summary>
internal static class GifPlan
{
    /// <summary>Durée couverte par l'aperçu en direct.</summary>
    public static readonly TimeSpan Excerpt = TimeSpan.FromSeconds(10);

    public static void Validate(GifSettings gif)
    {
        if (gif.Compression is < 0 or > 100) throw Invalid("compression");
        if (gif.Fps is < 5 or > 50) throw Invalid("cadence");
        if (gif.Width < 16) throw Invalid("largeur");
        if (!Enum.IsDefined(gif.Encoder)) throw Invalid("encodeur");
    }

    private static ClipException Invalid(string details) => new(ClipError.Internal, "GIF : " + details);

    public static GifShape Shape(IReadOnlyList<SegmentCut> cuts, FrameSettings frame, GifSettings gif, BandImages bands)
    {
        var info = cuts[0].Part.Info;
        var (naturalWidth, naturalHeight) = ExportPlan.NaturalSize(frame, info.DisplayWidth, info.DisplayHeight);
        // À pleine largeur, on garde les pixels de la source au lieu de la rétrécir d'une ligne.
        int full = Math.Max(1, (int)Math.Floor(naturalWidth + 1e-6)), width = Math.Min(gif.Width, full);
        var image = Math.Max(1, (int)(width == full ? Math.Floor(naturalHeight + 1e-6) : Math.Round(width * naturalHeight / naturalWidth)));
        var rate = gif.Fps < info.Rate.Value ? new FrameRate(gif.Fps, 1) : info.Rate;
        var seconds = cuts.Sum(c => (long)c.Frames) / info.Rate.Value;
        return new(width, image, image + bands.All.Sum(b => BandHeight(b.HeightRatio, image)), rate,
            Math.Max(1, (int)Math.Round(seconds * rate.Value, MidpointRounding.AwayFromZero)), TimeSpan.FromSeconds(seconds));
    }

    private static int BandHeight(double ratio, int image) => Math.Max(1, (int)Math.Round(ratio * image));

    /// <summary>
    /// Plus petite hauteur proposée qui suffit à la largeur ; null = la meilleure. Un montage court prend au moins
    /// celle de l'aperçu : partir d'une autre copie de la vidéo donnerait un autre GIF que celui qu'on a montré.
    /// </summary>
    public static int? HeightToFetch(SourceVideo source, FrameSettings frame, int width, bool matchesPreview)
    {
        if (source.Width <= 0 || source.Height <= 0 || source.AvailableHeights.Count == 0) return null;
        var ratio = (double)source.Width / source.Height;
        int? useful = null;
        foreach (var height in source.AvailableHeights.Order())
        {
            if (ExportPlan.NaturalSize(frame, Math.Round(height * ratio), height).Width < width) continue;
            useful = height;
            break;
        }
        if (!matchesPreview || useful is null) return useful;
        return PreviewHeight(source) is { } preview ? Math.Max(useful.Value, preview) : null;
    }

    /// <summary>L'aperçu ne connaît pas encore les réglages : 1080p couvre toutes les largeurs raisonnables.</summary>
    public static int? PreviewHeight(SourceVideo source) =>
        ExportPlan.HeightToFetch(source, new(OutputAspect.Original, FitMode.Crop), OutputQuality.P1080);

    /// <summary>Ce qu'il faut de la source pour les premières secondes du montage. Complet : rien n'a été retiré.</summary>
    public static (IReadOnlyList<ClipSegment> Segments, bool Complete) TakeExcerpt(IReadOnlyList<ClipSegment> segments)
    {
        var left = Excerpt;
        var kept = new List<ClipSegment>();
        foreach (var segment in segments)
        {
            if (left <= TimeSpan.Zero) return (kept, false);
            var length = segment.OutputDuration;
            // Un freeze peut encore dépasser : Limit coupe alors à l'image près.
            if (length > left) return ([.. kept, segment with { End = segment.Start + Min(segment.Duration, left * segment.Speed) }], false);
            kept.Add(segment);
            left -= length;
        }
        return (kept, true);
    }

    /// <summary>Coupe le montage à la durée de l'aperçu.</summary>
    public static IReadOnlyList<SegmentCut> Limit(IReadOnlyList<SegmentCut> cuts)
    {
        var left = (int)Math.Round(Excerpt.TotalSeconds * cuts[0].Part.Info.Rate.Value, MidpointRounding.AwayFromZero);
        var kept = new List<SegmentCut>();
        foreach (var cut in cuts)
        {
            if (left <= 0) break;
            kept.Add(cut with { Frames = Math.Min(cut.Frames, left) });
            left -= cut.Frames;
        }
        return kept;
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    public static bool FitsExcerpt(SourceVideo source, IReadOnlyList<ClipSegment> segments) =>
        segments.Count > 0 ? TakeExcerpt(segments).Complete : source.Duration > TimeSpan.Zero && source.Duration <= Excerpt;

    /// <summary>Durée annoncée du montage ; un passage qui dépasse la fin de la vidéo sera raccourci à l'export.</summary>
    public static TimeSpan Total(SourceVideo source, IReadOnlyList<ClipSegment> segments)
    {
        if (segments.Count == 0) return source.Duration;
        var end = source.Duration > TimeSpan.Zero ? source.Duration : TimeSpan.MaxValue;
        return segments.Aggregate(TimeSpan.Zero, (sum, s) => sum + (s.Start < end ? (s with { End = Min(s.End, end) }).OutputDuration : TimeSpan.Zero));
    }

    /// <summary>
    /// Images finales du GIF dans [v], en 4:4:4 bt709. On retire les images en trop avant de redimensionner,
    /// et sur le montage assemblé : arrondir passage par passage ferait dériver la durée.
    /// </summary>
    public static string Filter(IReadOnlyList<SegmentCut> cuts, FrameSettings frame, GifShape shape, BandImages bands)
    {
        const string scaling = "flags=lanczos+accurate_rnd+full_chroma_int:out_color_matrix=bt709:out_range=tv";
        const string ready = ",setsar=1,format=yuv444p";
        var first = cuts[0].Part.Info;
        var rate = first.Rate;
        // Raccorder des tailles différentes est impossible : dans ce cas rare, chaque passage est cadré avant.
        var uniform = cuts.All(c => (c.Part.Info.StoredWidth, c.Part.Info.StoredHeight, c.Part.Info.PixelRatio)
                                    == (first.StoredWidth, first.StoredHeight, first.PixelRatio));
        var graph = new StringBuilder();
        for (var k = 0; k < cuts.Count; k++)
        {
            graph.Append(ExportPlan.Picture(k, cuts[k], rate));
            graph.Append(uniform ? "null" : ExportPlan.Framing(frame, cuts[k].Part.Info, shape.Width, shape.ImageHeight, scaling) + ready)
                .Append(CultureInfo.InvariantCulture, $"[v{k}];");
        }
        for (var k = 0; k < cuts.Count; k++) graph.Append(CultureInfo.InvariantCulture, $"[v{k}]");
        // Chaque image du GIF est celle affichée à cet instant ; le quart d'image absorbe les arrondis d'horodatage.
        graph.Append(CultureInfo.InvariantCulture, $"concat=n={cuts.Count}:v=1:a=0,setpts=PTS-{ExportPlan.N(0.25 / rate.Value)}/TB,")
            .Append(CultureInfo.InvariantCulture, $"fps={shape.Rate}:start_time=0:round=up,tpad=stop_mode=clone:stop={shape.Frames},trim=end_frame={shape.Frames},setpts=PTS-STARTPTS");
        if (uniform) graph.Append(',').Append(ExportPlan.Framing(frame, first, shape.Width, shape.ImageHeight, scaling)).Append(ready);
        return graph.Append("[joined];").Append(ExportPlan.Stack(bands, cuts.Count, shape.Width, shape.ImageHeight,
            r => BandHeight(r, shape.ImageHeight), "bt709", "yuv444")).ToString();
    }

    // Points mesurés sur un film d'animation et un direct de jeu vidéo : le poids y baisse sans marche.
    // De 75 à 100, quality ne change presque rien ; entre 60 et 75, chaque point compte.
    private static readonly (int Compression, int Quality, int Motion)[] GifskiCurve = [(0, 100, 100), (15, 75, 98), (60, 50, 58), (100, 5, 1)];

    /// <summary>
    /// lossy-quality reste à 100 : à poids égal, baisser quality et motion-quality a toujours donné une image plus fidèle.
    /// Chaque niveau de Compression donne un couple différent.
    /// </summary>
    public static string[] GifskiArguments(int compression)
    {
        var end = Math.Max(1, Array.FindIndex(GifskiCurve, p => p.Compression >= compression));
        var (from, to) = (GifskiCurve[end - 1], GifskiCurve[end]);
        var position = (double)(compression - from.Compression) / (to.Compression - from.Compression);
        return ["--quality", Between(from.Quality, to.Quality), "--lossy-quality", "100", "--motion-quality", Between(from.Motion, to.Motion)];

        string Between(int a, int b) => ((int)Math.Round(a + (b - a) * position)).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Réglages ffmpeg. Sans tramage à tous les niveaux : il alourdit le fichier et s'éloigne de la source, même à 256 couleurs.
    /// Smooth gomme les petites différences d'une image à l'autre, qui obligeraient à réécrire des zones immobiles.
    /// </summary>
    public static (string Smooth, string Palette, string Use) PaletteOptions(int compression)
    {
        var c = compression / 100d;
        // hqdn3d prend 0 pour « valeur par défaut », d'où le lissage spatial infime.
        var strength = ExportPlan.N(20 * c + 0.01);
        var colors = (int)Math.Round(256 * Math.Pow(2, -4 * c));
        return ($"hqdn3d=0.01:0.01:{strength}:{strength}",
            string.Create(CultureInfo.InvariantCulture, $"max_colors={colors}:stats_mode=full"), "dither=none:diff_mode=rectangle");
    }

    /// <summary>
    /// La première image coûte bien plus que les suivantes, qui n'écrivent que ce qui change :
    /// on ne prolonge donc que le débit des suivantes.
    /// </summary>
    public static long Extrapolate(GifFile gif, TimeSpan total)
    {
        if (gif.Frames < 2 || gif.Duration <= TimeSpan.Zero) return (long)(gif.Size * Math.Max(1, total / TimeSpan.FromSeconds(1)));
        var perSecond = (gif.Size - gif.FirstFrameEnd) / (gif.Duration.TotalSeconds * (gif.Frames - 1) / gif.Frames);
        return gif.Size + (long)(perSecond * Math.Max(0, (total - gif.Duration).TotalSeconds));
    }
}
