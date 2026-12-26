using MemeClipper.Core.Media;
using MemeClipper.Core.Processes;

namespace MemeClipper.Core.Sources;

/// <summary>Récupère les passages d'un montage et les cale sur les images de la source.</summary>
internal sealed class SegmentFetcher(IDownloader downloader, MediaProbe probe, WorkFolder folder)
{
    private static readonly TimeSpan WholeFallbackLimit = TimeSpan.FromMinutes(30);

    /// <param name="segments">Vide = toute la vidéo.</param>
    public async Task<IReadOnlyList<SegmentCut>> FetchAsync(SourceVideo source, IReadOnlyList<ClipSegment> segments, int? height, bool sound,
        Action<double, string?> progress, CancellationToken ct, FreezeSound freezeSound = FreezeSound.Silence)
    {
        if (segments.Count == 0)
        {
            // Demande explicite : aucune limite de durée, contrairement au repli de secours plus bas.
            var file = await downloader.FetchWholeAsync(source, height, sound, folder, progress, ct).ConfigureAwait(false);
            var all = await probe.InspectWholeAsync(file, ct).ConfigureAwait(false);
            return [ExportPlan.Cut(new(TimeSpan.Zero, TimeSpan.FromSeconds(all.End)), all, all.Info.Rate)];
        }
        var reached = segments.Select(s => ExportPlan.Reach(s, sound ? freezeSound : FreezeSound.Silence, source.Duration)).ToList();
        var parts = await FetchPartsAsync(source, reached, height, sound, progress, ct).ConfigureAwait(false);
        var rate = parts[0].Info.Rate;
        return [.. segments.Select(s => ExportPlan.Cut(s, PartFor(s, parts), rate, freezeSound))];
    }

    private async Task<IReadOnlyList<MediaPart>> FetchPartsAsync(SourceVideo source, IReadOnlyList<ClipSegment> segments, int? height, bool sound,
        Action<double, string?> progress, CancellationToken ct)
    {
        var windows = ExportPlan.Windows(segments, source.Duration);
        if (!ExportPlan.PrefersWholeFile(windows, source.Duration))
        {
            for (var attempt = 0; ; attempt++)
            {
                ClipException failure;
                try
                {
                    var files = await downloader.FetchSectionsAsync(source, windows, height, sound,
                        preferHls: source.Platform == SourcePlatform.YouTube && attempt == 0, folder, progress, ct).ConfigureAwait(false);
                    var parts = await Task.WhenAll(files.Select(f => probe.InspectPartAsync(f, keepsSourceTime: true, ct))).ConfigureAwait(false);
                    var wrong = windows.Zip(parts).Where(p => !Covers(p.Second, p.First, source, segments)).ToList();
                    if (wrong.Count == 0) return parts;
                    failure = new(ClipError.Network, string.Join('\n', wrong.Select(p =>
                        $"extrait {p.First.Start}-{p.First.End} reçu {ExportPlan.N(p.Second.FrameTimes[0])}-{ExportPlan.N(p.Second.End)}")));
                }
                // ffmpeg télécharge moins bien que yt-dlp (refus 403, coupures) : ça vaut un second essai puis le fichier entier.
                catch (ClipException e) when (e.Code is ClipError.Internal or ClipError.Network or ClipError.Unavailable) { failure = e; }
                if (attempt == 0) continue;
                if (source.Duration <= TimeSpan.Zero || source.Duration > WholeFallbackLimit) throw failure;
                break;
            }
        }
        var whole = await downloader.FetchWholeAsync(source, height, sound, folder, progress, ct).ConfigureAwait(false);
        return [await probe.InspectPartAsync(whole, keepsSourceTime: false, ct).ConfigureAwait(false)];
    }

    /// <summary>L'extrait contient-il vraiment, à la bonne heure, ce qu'on lui a demandé ?</summary>
    private static bool Covers(MediaPart part, FetchWindow window, SourceVideo source, IReadOnlyList<ClipSegment> segments)
    {
        const double tolerance = 0.25;
        var wanted = segments.Where(s => InWindow(s, window)).ToList();
        double first = wanted.Min(s => s.Start.TotalSeconds), last = wanted.Max(s => s.End.TotalSeconds);
        var startsInTime = part.FrameTimes[0] <= Math.Max(first, tolerance) && part.FrameTimes[0] >= window.Start - 60;
        var reachesEnd = part.End >= last - tolerance
                         || source.Duration <= TimeSpan.Zero
                         || window.End is null && part.End >= source.Duration.TotalSeconds - 1.5;
        return part.StartsOnKeyframe && startsInTime && reachesEnd;
    }

    private static bool InWindow(ClipSegment segment, FetchWindow window) =>
        segment.Start.TotalSeconds >= window.Start && (window.End is not { } end || segment.Start.TotalSeconds < end);

    /// <summary>Le dernier fichier qui commence avant le passage ; les fenêtres ne se chevauchent pas.</summary>
    private static MediaPart PartFor(ClipSegment segment, IReadOnlyList<MediaPart> parts) =>
        parts.LastOrDefault(p => p.FrameTimes[0] <= segment.Start.TotalSeconds && p.End > segment.Start.TotalSeconds) ?? parts[0];
}
