using System.Globalization;
using MemeClip.Core.Processes;

namespace MemeClip.Core.Media;

internal sealed class ClipRenderer(string ffmpeg)
{
    // Au-delà, la ligne de commande Windows (32 767 caractères) deviendrait trop courte.
    private const int InlineFilterLimit = 8000;

    public async Task RenderAsync(
        IReadOnlyList<SegmentCut> cuts, ExportRequest request, string output, string workFolder,
        Action<double, string?> progress, CancellationToken ct)
    {
        var rate = cuts[0].Part.Info.Rate;
        var sound = ExportPlan.HasSound(cuts, request.Volume);
        var filter = ExportPlan.Filter(cuts, request.Frame, request.Quality, rate, request.Volume);
        var total = cuts.Sum(c => (long)c.Frames) / rate.Value;

        List<string> arguments = ["-hide_banner", "-nostdin", "-y", "-v", "error", "-nostats", "-progress", "pipe:1"];
        foreach (var cut in cuts)
            arguments.AddRange(["-ss", ExportPlan.N(cut.Seek), "-t", ExportPlan.N(cut.Lead + cut.Frames / rate.Value + 1),
                "-i", Path.GetRelativePath(workFolder, cut.Part.Path)]);
        if (filter.Length <= InlineFilterLimit) arguments.AddRange(["-filter_complex", filter]);
        else
        {
            await File.WriteAllTextAsync(Path.Combine(workFolder, "filter.txt"), filter, ct).ConfigureAwait(false);
            arguments.AddRange(["-/filter_complex", "filter.txt"]);
        }
        arguments.AddRange(["-map", "[v]"]);
        if (sound) arguments.AddRange(["-map", "[a]", "-c:a", "aac", "-b:a", "192k"]);
        arguments.AddRange(["-c:v", "libx264", "-preset", "medium", "-crf", "18", "-pix_fmt", "yuv420p",
            "-r", rate.ToString(), "-map_metadata", "-1", "-map_chapters", "-1", "-movflags", "+faststart", "-f", "mp4", output]);

        var result = await ProcessRunner.RunAsync(new(ffmpeg, arguments)
        {
            WorkingDirectory = workFolder,
            OnOutputLine = line =>
            {
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal)
                    && long.TryParse(line.AsSpan(12), CultureInfo.InvariantCulture, out var done))
                    progress(done / 1e6 / total, null);
            },
        }, ct).ConfigureAwait(false);
        if (result.ExitCode != 0) throw Failures.FromEncoder(result.ErrorTail);
    }
}
