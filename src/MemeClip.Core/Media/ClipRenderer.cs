using System.Globalization;
using MemeClip.Core.Processes;

namespace MemeClip.Core.Media;

/// <summary>Morceaux de ligne de commande ffmpeg communs au MP4 et au GIF.</summary>
internal static class EncoderArguments
{
    // Au-delà, la ligne de commande Windows (32 767 caractères) deviendrait trop courte.
    private const int InlineFilterLimit = 8000;

    public static IReadOnlyList<string> Common { get; } = ["-hide_banner", "-nostdin", "-y", "-v", "error", "-nostats", "-progress", "pipe:1"];

    public static IEnumerable<string> Inputs(IReadOnlyList<SegmentCut> cuts, BandImages bands, FrameRate rate, string workFolder)
    {
        foreach (var cut in cuts)
            foreach (var argument in (string[])["-ss", ExportPlan.N(cut.Seek), "-t", ExportPlan.N(cut.Lead + cut.Frames / rate.Value + 1),
                         "-i", Path.GetRelativePath(workFolder, cut.Part.Path)])
                yield return argument;
        foreach (var band in bands.All)
            foreach (var argument in (string[])["-i", Path.GetRelativePath(workFolder, band.Path)])
                yield return argument;
    }

    public static async Task<string[]> FilterAsync(string filter, string workFolder, CancellationToken ct)
    {
        if (filter.Length <= InlineFilterLimit) return ["-filter_complex", filter];
        var name = $"filter-{Guid.NewGuid():N}.txt";
        await File.WriteAllTextAsync(Path.Combine(workFolder, name), filter, ct).ConfigureAwait(false);
        return ["-/filter_complex", name];
    }

    /// <summary>Lit « -progress » ; seconds est la durée totale attendue.</summary>
    public static Action<string> Progress(double seconds, Action<double> progress) => line =>
    {
        if (line.StartsWith("out_time_us=", StringComparison.Ordinal)
            && long.TryParse(line.AsSpan(12), CultureInfo.InvariantCulture, out var done))
            progress(done / 1e6 / seconds);
    };
}

internal sealed class ClipRenderer(string ffmpeg)
{
    public async Task RenderAsync(
        IReadOnlyList<SegmentCut> cuts, ExportRequest request, BandImages bands, string output, string workFolder,
        Action<double, string?> progress, CancellationToken ct)
    {
        var rate = cuts[0].Part.Info.Rate;
        var sound = ExportPlan.HasSound(cuts, request.Volume);
        var filter = ExportPlan.Filter(cuts, request.Frame, request.Quality, rate, request.Volume, bands);
        var total = cuts.Sum(c => (long)c.Frames) / rate.Value;

        List<string> arguments =
        [
            .. EncoderArguments.Common, .. EncoderArguments.Inputs(cuts, bands, rate, workFolder),
            .. await EncoderArguments.FilterAsync(filter, workFolder, ct).ConfigureAwait(false), "-map", "[v]",
        ];
        if (sound) arguments.AddRange(["-map", "[a]", "-c:a", "aac", "-b:a", "192k"]);
        arguments.AddRange(["-c:v", "libx264", "-preset", "medium", "-crf", "18", "-pix_fmt", "yuv420p",
            "-r", rate.ToString(), "-map_metadata", "-1", "-map_chapters", "-1", "-movflags", "+faststart", "-f", "mp4", output]);

        var result = await ProcessRunner.RunAsync(new(ffmpeg, arguments)
        {
            WorkingDirectory = workFolder,
            OnOutputLine = EncoderArguments.Progress(total, f => progress(f, null)),
        }, ct).ConfigureAwait(false);
        if (result.ExitCode != 0) throw Failures.FromEncoder(result.ErrorTail);
    }
}
