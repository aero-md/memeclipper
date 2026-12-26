using System.Globalization;
using System.Text;

namespace MemeClipper.Core.Media;

/// <param name="End">null : jusqu'au bout de la vidéo.</param>
internal sealed record FetchWindow(int Start, int? End);

/// <summary>Morceau de fichier à décoder pour un passage.</summary>
/// <param name="Seek">Position de départ dans le fichier, un peu avant la première image voulue.</param>
/// <param name="Lead">Ce qu'il faut encore retirer après Seek, son et image ensemble.</param>
/// <param name="Frames">Nombre d'images dans le montage.</param>
/// <param name="Timing">null : vitesse normale, sans freeze.</param>
internal sealed record SegmentCut(MediaPart Part, double Seek, double Lead, int Frames, SegmentTiming? Timing = null)
{
    /// <summary>Durée à lire dans le fichier après Lead.</summary>
    public double SourceSeconds(FrameRate rate) => Timing is not { } timing ? Frames / rate.Value
        : Math.Max(timing.SourceFrames, timing.Sound == FreezeSound.Continue ? Frames * timing.Speed : 0) / rate.Value;
}

/// <summary>L'image s du montage montre l'image ⌊s x Speed⌋ du passage ; chaque freeze décale tout ce qui suit la sienne.</summary>
/// <param name="Freezes">Triés : numéro de l'image dans le passage, à la cadence de la source, et images ajoutées.</param>
internal sealed record SegmentTiming(double Speed, int SourceFrames, IReadOnlyList<(int Frame, int Hold)> Freezes, FreezeSound Sound)
{
    // La marge absorbe les erreurs d'arrondi : 3 / 0,3 ne tombe pas juste.
    private const double Epsilon = 1e-6;

    /// <summary>Première image du montage, freezes non comptés, où l'image donnée est visible.</summary>
    public int Slot(int frame) => (int)Math.Ceiling(frame / Speed - Epsilon);

    /// <summary>La même règle pour setpts, où N est le numéro de l'image du passage.</summary>
    public string Expression => $"(ceil(N/{ExportPlan.N(Speed)}-{ExportPlan.N(Epsilon)})"
        + string.Concat(Freezes.Select(f => string.Create(CultureInfo.InvariantCulture, $"+{f.Hold}*gt(N,{f.Frame})"))) + ")";
}

/// <summary>Calculs purs de l'export : fenêtres, dimensions, coupes et filtres.</summary>
internal static class ExportPlan
{
    private const double Margin = 1;
    private const double MergeGap = 5;

    public static void Validate(ExportRequest request)
    {
        Validate(request.Segments);
        if (request.Gif is { } gif) GifPlan.Validate(gif);
        if (!double.IsFinite(request.Volume)) throw Invalid("volume");
        if (!Path.IsPathFullyQualified(request.OutputPath)) throw new ClipException(ClipError.OutputNotWritable, "chemin relatif");
    }

    /// <summary>Une liste vide est valide : c'est toute la vidéo.</summary>
    public static void Validate(IReadOnlyList<ClipSegment> segments)
    {
        if (segments.Any(s => s.Start < TimeSpan.Zero || s.End <= s.Start)) throw Invalid("passage vide ou négatif");
        if (segments.Any(s => s.Speed is not (>= ClipSegment.MinSpeed and <= ClipSegment.MaxSpeed))) throw Invalid("vitesse");
        if (segments.Any(s => s.ActiveFreezes.Any(f => f.Hold <= TimeSpan.Zero))) throw Invalid("freeze sans durée");
    }

    /// <summary>Ce qu'il faut télécharger. Un son qui continue pendant les freezes déborde après la fin du passage.</summary>
    public static ClipSegment Reach(ClipSegment segment, FreezeSound sound, TimeSpan duration)
    {
        if (sound == FreezeSound.Silence || !segment.ActiveFreezes.Any()) return segment;
        var end = segment.Start + segment.OutputDuration * segment.Speed;
        if (duration > TimeSpan.Zero && end > duration) end = duration;
        return end > segment.End ? segment with { End = end } : segment;
    }

    private static ClipException Invalid(string details) => new(ClipError.Internal, details);

    /// <summary>Fenêtres à télécharger, triées, avec marge ; les passages proches ou répétés n'en font qu'une.</summary>
    public static IReadOnlyList<FetchWindow> Windows(IEnumerable<ClipSegment> segments, TimeSpan duration)
    {
        var merged = new List<(double Start, double End)>();
        foreach (var s in segments.OrderBy(s => s.Start))
        {
            double start = Math.Max(0, Math.Floor(s.Start.TotalSeconds - Margin)), end = Math.Ceiling(s.End.TotalSeconds + Margin);
            if (merged.Count > 0 && start - merged[^1].End <= MergeGap)
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, end));
            else merged.Add((start, end));
        }
        // La durée annoncée est souvent arrondie : près de la fin, on prend tout ce qui reste.
        return [.. merged.Select(w => new FetchWindow((int)w.Start,
            duration > TimeSpan.Zero && w.End >= duration.TotalSeconds - 1 ? null : (int)w.End))];
    }

    /// <summary>Tout télécharger va plus vite quand on veut presque tout, ou que la vidéo est très courte.</summary>
    public static bool PrefersWholeFile(IReadOnlyList<FetchWindow> windows, TimeSpan duration)
    {
        var total = duration.TotalSeconds;
        return total > 0 && total <= 1200
               && (total <= 20 || windows.Sum(w => (w.End ?? total) - w.Start) >= total * 0.7);
    }

    /// <summary>Dimensions paires. À l'échelle 1 on arrondit vers le bas pour ne pas inventer de pixels.</summary>
    public static (int Width, int Height) OutputSize(FrameSettings frame, OutputQuality quality, double width, double height)
    {
        var (w, h) = NaturalSize(frame, width, height);
        var scale = Scale(quality, w, h);
        int maxWidth = EvenFloor(w), maxHeight = EvenFloor(h);
        return scale >= 1
            ? (maxWidth, maxHeight)
            : (Math.Min(maxWidth, EvenRound(w * scale)), Math.Min(maxHeight, EvenRound(h * scale)));
    }

    public static (double Width, double Height) NaturalSize(FrameSettings frame, double width, double height)
    {
        if (frame.Mode == FitMode.Stretch && frame.Aspect != OutputAspect.Original)
            return (height * FrameMath.AspectRatio(frame.Aspect, width, height), height);
        var rect = FrameMath.VisibleRect(frame, width, height);
        return (rect.Width, rect.Height);
    }

    private static double Limit(OutputQuality quality) => quality switch
    {
        OutputQuality.P1080 => 1080, OutputQuality.P720 => 720, OutputQuality.P480 => 480, _ => double.PositiveInfinity,
    };

    private static double Scale(OutputQuality quality, double width, double height) =>
        Math.Min(1, Limit(quality) / Math.Min(width, height));

    private static int EvenFloor(double value) => Math.Max(2, (int)Math.Floor(value / 2 + 1e-6) * 2);
    public static int EvenRound(double value) => Math.Max(2, (int)Math.Round(value / 2, MidpointRounding.AwayFromZero) * 2);

    /// <summary>Plus petite hauteur proposée qui donne déjà la sortie voulue ; null = la meilleure.</summary>
    public static int? HeightToFetch(SourceVideo source, FrameSettings frame, OutputQuality quality)
    {
        if (quality == OutputQuality.Source || source.Width <= 0 || source.Height <= 0 || source.AvailableHeights.Count == 0) return null;
        var ratio = (double)source.Width / source.Height;
        foreach (var height in source.AvailableHeights.Order())
        {
            var (w, h) = NaturalSize(frame, Math.Round(height * ratio), height);
            if (Math.Min(w, h) >= Limit(quality)) return height;
        }
        return null;
    }

    /// <summary>Cale la coupe sur l'image affichée à Start, pour le son comme pour l'image.</summary>
    public static SegmentCut Cut(ClipSegment segment, MediaPart part, FrameRate rate, FreezeSound sound = FreezeSound.Silence)
    {
        var frame = 1 / rate.Value;
        double start = segment.Start.TotalSeconds, end = Math.Min(segment.End.TotalSeconds, part.End);
        if (start >= part.End) throw Invalid("passage au-delà de la fin de la vidéo");

        // Tolérance : l'aperçu et l'export n'arrondissent pas les temps pareil.
        var index = Array.BinarySearch(part.FrameTimes, start + frame / 4);
        var shown = part.FrameTimes[Math.Max(0, index >= 0 ? index : ~index - 1)];
        // Cadence variable : si l'image était déjà là depuis longtemps, on garde Start et on la prolonge.
        if (Math.Abs(start - shown) <= frame * 1.5) start = shown;

        var seek = Math.Max(0, Math.Min(shown, start) - frame / 4 - part.Origin);
        var frames = Math.Max(1, (int)Math.Round((end - start) * rate.Value, MidpointRounding.AwayFromZero));
        var lead = start - part.Origin - seek;
        if (segment.Speed == 1 && !segment.ActiveFreezes.Any()) return new(part, seek, lead, frames);

        // Même tolérance que pour le début : le temps vient d'un aperçu qui n'arrondit pas comme l'export.
        var freezes = segment.ActiveFreezes.Select(f => (
            Frame: Math.Clamp((int)Math.Floor((f.At.TotalSeconds - start) * rate.Value + 0.25), 0, frames - 1),
            Hold: Math.Max(1, (int)Math.Round(f.Hold.TotalSeconds * rate.Value, MidpointRounding.AwayFromZero)))).ToList();
        var moving = Math.Max(1, (int)Math.Round(frames / segment.Speed, MidpointRounding.AwayFromZero));
        return new(part, seek, lead, moving + freezes.Sum(f => f.Hold), new(segment.Speed, frames, freezes, sound));
    }

    /// <summary>Graphe complet ; l'entrée k correspond au passage k, puis viennent les bandes. Sorties [v] et, avec du son, [a].</summary>
    public static string Filter(IReadOnlyList<SegmentCut> cuts, FrameSettings frame, OutputQuality quality, FrameRate rate, double volume,
        BandImages? bands = null)
    {
        bands ??= BandImages.None;
        var sound = HasSound(cuts, volume);
        var first = cuts[0].Part.Info;
        var (width, height) = OutputSize(frame, quality, first.DisplayWidth, first.DisplayHeight);
        var graph = new StringBuilder();
        for (var k = 0; k < cuts.Count; k++)
        {
            var (cut, info) = (cuts[k], cuts[k].Part.Info);
            var length = N(cut.Frames / rate.Value);
            graph.Append(Picture(k, cut, rate)).Append(Framing(frame, info, width, height))
                .Append(CultureInfo.InvariantCulture, $",setsar=1,format=yuv420p[v{k}];");
            if (!sound) continue;
            graph.Append(info.HasAudio
                ? string.Create(CultureInfo.InvariantCulture,
                    $"[{k}:{info.AudioIndex}]atrim=start={N(cut.Lead)},asetpts=PTS-{N(cut.Lead)}/TB,aresample=48000:async=1:first_pts=0,{Stereo(info.Channels)}")
                : "anullsrc=r=48000:cl=stereo,");
            graph.Append(StereoFormat).Append(',');
            if (info.HasAudio && cut.Timing is { } timing) graph.Append(Retime(k, timing, cut.Frames, rate));
            graph.Append(CultureInfo.InvariantCulture,
                $"apad=whole_dur={length},atrim=end={length},asetpts=PTS-STARTPTS[a{k}];");
        }
        for (var k = 0; k < cuts.Count; k++)
            graph.Append(CultureInfo.InvariantCulture, $"[v{k}]").Append(sound ? $"[a{k}]" : "");
        graph.Append(CultureInfo.InvariantCulture, $"concat=n={cuts.Count}:v=1:a={(sound ? 1 : 0)}[joined]");
        if (sound) graph.Append("[mix];[mix]").Append(Gain(volume)).Append("[a]");
        graph.Append(';').Append(Stack(bands, cuts.Count, width, height,
            r => EvenRound(r * height), ScaleMatrix(first), "yuv420"));
        return graph.ToString();
    }

    private const string StereoFormat = "aformat=sample_fmts=fltp:sample_rates=48000:channel_layouts=stereo";

    /// <summary>Vitesse du son, puis silence pendant les freezes s'il ne doit pas continuer.</summary>
    private static string Retime(int input, SegmentTiming timing, int frames, FrameRate rate)
    {
        var graph = new StringBuilder(Tempo(timing.Speed));
        if (timing.Sound == FreezeSound.Continue || timing.Freezes.Count == 0) return graph.ToString();

        // Une source au son plus court que l'image laisserait des morceaux vides, que apad ne sait pas prolonger.
        var moving = frames - timing.Freezes.Sum(f => f.Hold);
        graph.Append(CultureInfo.InvariantCulture, $"apad=whole_dur={N(moving / rate.Value)},");
        var pieces = new List<(int From, int? To, int Hold)>();
        var from = 0;
        foreach (var (frame, hold) in timing.Freezes)
        {
            var slot = timing.Slot(frame);
            pieces.Add((from, slot, hold));
            from = slot;
        }
        pieces.Add((from, null, 0));

        var heard = pieces.Count(p => p.To != p.From);
        graph.Append(CultureInfo.InvariantCulture, $"asplit={heard}");
        for (var i = 0; i < pieces.Count; i++) if (pieces[i].To != pieces[i].From) graph.Append(CultureInfo.InvariantCulture, $"[s{input}_{i}]");
        for (var i = 0; i < pieces.Count; i++)
        {
            var (start, to, hold) = pieces[i];
            graph.Append(';');
            if (to == start) graph.Append(CultureInfo.InvariantCulture, $"anullsrc=r=48000:cl=stereo,{StereoFormat},atrim=end={N(hold / rate.Value)}");
            else if (to is { } stop)
            {
                var length = N((stop - start + hold) / rate.Value);
                graph.Append(CultureInfo.InvariantCulture, $"[s{input}_{i}]atrim=start={N(start / rate.Value)}:end={N(stop / rate.Value)},asetpts=PTS-STARTPTS,apad=whole_dur={length},atrim=end={length}");
            }
            else graph.Append(CultureInfo.InvariantCulture, $"[s{input}_{i}]atrim=start={N(start / rate.Value)},asetpts=PTS-STARTPTS");
            graph.Append(CultureInfo.InvariantCulture, $"[p{input}_{i}]");
        }
        graph.Append(';');
        for (var i = 0; i < pieces.Count; i++) graph.Append(CultureInfo.InvariantCulture, $"[p{input}_{i}]");
        return graph.Append(CultureInfo.InvariantCulture, $"concat=n={pieces.Count}:v=0:a=1,").ToString();
    }

    /// <summary>atempo descend à 0,5 au plus, et au-delà de 2 il saute des morceaux au lieu de les fondre : on enchaîne.</summary>
    private static string Tempo(double speed)
    {
        if (speed == 1) return "";
        var graph = new StringBuilder();
        for (; speed > 2; speed /= 2) graph.Append("atempo=2,");
        for (; speed < 0.5; speed /= 0.5) graph.Append("atempo=0.5,");
        return graph.Append(CultureInfo.InvariantCulture, $"atempo={N(speed)},").ToString();
    }

    /// <summary>
    /// Images exactes d'un passage, à la cadence donnée et à la taille de la source.
    /// Ralenti et freezes ne font qu'espacer les images : le second fps répète la dernière dans les trous.
    /// </summary>
    public static string Picture(int input, SegmentCut cut, FrameRate rate) => string.Create(CultureInfo.InvariantCulture,
        $"[{input}:{cut.Part.Info.VideoIndex}]setpts=PTS-{N(cut.Lead)}/TB,fps={rate}:start_time=0,{(cut.Timing is { } timing ? $"setpts='{timing.Expression}/({rate})/TB',fps={rate}:start_time=0," : "")}tpad=stop_mode=clone:stop={cut.Frames},trim=end_frame={cut.Frames},setpts=PTS-STARTPTS,{MatrixTag(cut.Part.Info)}");

    /// <summary>Ajoute les bandes de [joined] vers [v]. Elles prennent la matrice de l'image, sinon c'est elle qu'il faudrait convertir.</summary>
    public static string Stack(BandImages bands, int firstInput, int width, int height, Func<double, int> bandHeight, string matrix, string format)
    {
        int top = bands.Top is { } t ? bandHeight(t.HeightRatio) : 0, bottom = bands.Bottom is { } b ? bandHeight(b.HeightRatio) : 0;
        if (top + bottom == 0) return "[joined]null[v]";
        var graph = new StringBuilder();
        var last = "stacked";
        graph.Append(CultureInfo.InvariantCulture, $"[joined]pad={width}:{top + height + bottom}:0:{top}[stacked]");
        if (top > 0) Add(firstInput, "top", 0, top);
        if (bottom > 0) Add(firstInput + (top > 0 ? 1 : 0), "bottom", top + height, bottom);
        return graph.Append(CultureInfo.InvariantCulture, $";[{last}]null[v]").ToString();

        void Add(int input, string name, int y, int size)
        {
            graph.Append(CultureInfo.InvariantCulture, $";[{input}:v]scale={width}:{size}:flags=lanczos+accurate_rnd+full_chroma_int:out_color_matrix={matrix}:out_range=tv,")
                .Append(CultureInfo.InvariantCulture, $"setsar=1,format={format}p[{name}];[{last}][{name}]overlay=0:{y}:format={format}[with{name}]");
            last = "with" + name;
        }
    }

    /// <summary>Sans matrice annoncée, les lecteurs devinent d'après la taille : redimensionner ou ajouter une bande changerait les couleurs.</summary>
    private static string MatrixTag(MediaInfo info) => info.Matrix is null ? $"setparams=colorspace={GuessedMatrix(info)}," : "";

    private static string GuessedMatrix(MediaInfo info) => info.StoredWidth >= 1280 || info.StoredHeight > 576 ? "bt709" : "smpte170m";

    private static string ScaleMatrix(MediaInfo info) => (info.Matrix ?? GuessedMatrix(info)) switch
    {
        "bt2020nc" or "bt2020c" => "bt2020",
        "fcc" or "bt470bg" or "smpte170m" or "smpte240m" => info.Matrix ?? GuessedMatrix(info),
        _ => "bt709",
    };

    /// <summary>Par défaut ffmpeg retire 3 dB au mono et laisse saturer le 5.1.</summary>
    private static string Stereo(int channels) => channels switch
    {
        1 => "pan=stereo|c0=c0|c1=c0,",
        2 => "",
        _ => "aresample=ochl=stereo:rematrix_maxval=1,",
    };

    public static bool HasSound(IReadOnlyList<SegmentCut> cuts, double volume) => volume > 0 && cuts.Any(c => c.Part.Info.HasAudio);

    private static string Gain(double volume)
    {
        var gain = Math.Clamp(volume, 0, 3);
        if (gain == 1) return "anull";
        // level=0 : pas de normalisation. latency=1 : compense le retard du limiteur, sinon le son décale.
        return $"volume={N(gain)}:precision=float" + (gain > 1 ? ",alimiter=limit=0.97:level=0:latency=1" : "");
    }

    public static string Framing(FrameSettings frame, MediaInfo info, int width, int height, string scaling = "flags=lanczos:out_range=tv")
    {
        var rect = FrameMath.VisibleRect(frame, info.DisplayWidth, info.DisplayHeight);
        var stretched = frame.Mode == FitMode.Stretch && frame.Aspect != OutputAspect.Original;
        // À l'échelle 1, on découpe exactement la taille de sortie : aucun rééchantillonnage, donc aucun flou.
        var exact = !stretched && info.PixelRatio == 1 && rect.Width - width < 2 && rect.Height - height < 2;
        int cropWidth = exact ? width : Math.Max(1, (int)Math.Floor(rect.Width / info.PixelRatio + 1e-6));
        int cropHeight = exact ? height : Math.Max(1, (int)Math.Floor(rect.Height + 1e-6));
        int x = Math.Clamp((int)Math.Round(rect.X / info.PixelRatio), 0, Math.Max(0, info.StoredWidth - cropWidth));
        int y = Math.Clamp((int)Math.Round(rect.Y), 0, Math.Max(0, info.StoredHeight - cropHeight));
        return string.Create(CultureInfo.InvariantCulture,
            $"crop={cropWidth}:{cropHeight}:{x}:{y},scale={width}:{height}:{scaling}");
    }

    /// <summary>Culture invariante : une virgule décimale serait lue comme un séparateur de filtres.</summary>
    public static string N(double value) => value.ToString("0.#########", CultureInfo.InvariantCulture);
}
