using System.Diagnostics;
using MemeClipper.Core.Media;
using Xunit.Abstractions;

namespace MemeClipper.Core.Tests;

/// <summary>
/// Mesures, pas vérifications. MEMECLIP_BENCH = dossier de clips d'au moins 12 s, puis dotnet test --filter Category=Bench.
/// </summary>
[Trait("Category", "Bench")]
public class GifBench(ITestOutputHelper log)
{
    private static readonly FrameSettings Original = new(OutputAspect.Original, FitMode.Crop);

    /// <summary>Trois heures d'images minuscules : la mémoire ne doit pas suivre la durée.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(GifEncoder.Gifski)]
    [InlineData(GifEncoder.FFmpeg)]
    public async Task Memory_on_three_hours(GifEncoder? encoder)
    {
        if (Environment.GetEnvironmentVariable("MEMECLIP_BENCH") is null) return;
        using var temp = new TempFolder();
        var file = temp.File("long.mp4");
        await Tools.FFmpegAsync("-f", "lavfi", "-i", "testsrc2=s=128x72:r=10:d=10800", "-c:v", "libx264", "-preset", "ultrafast", file);
        var source = new SourceVideo("youtube-jNQXAC9IVRw", SourcePlatform.YouTube, "https://www.youtube.com/watch?v=jNQXAC9IVRw", null, "t", null,
            TimeSpan.FromHours(3), 128, 72, true, null, [72]);
        var known = Process.GetProcesses().Select(p => p.Id).ToHashSet();
        long peak = 0;
        var recorder = new Recorder
        {
            OnReport = _ =>
            {
                foreach (var process in Process.GetProcesses().Where(p => p.ProcessName is "ffmpeg" or "gifski" && !known.Contains(p.Id)))
                    try { peak = Math.Max(peak, process.PeakWorkingSet64); }
                    catch (InvalidOperationException) { }
            },
        };
        var watch = Stopwatch.StartNew();
        var result = await new ClipEngine(Tools.Toolchain, temp.File("cache"), (_, _) => new LocalDownloader(file)).ExportAsync(
            new(source, [], OutputQuality.Source, Original, 1, temp.File(encoder is null ? "x.mp4" : "x.gif"), null,
                encoder is { } e ? new(e, 50, 10, 128) : null), recorder, default);
        log.WriteLine($"{encoder?.ToString() ?? "MP4"} 3 h : {watch.Elapsed.TotalSeconds:0} s, {result.SizeBytes >> 20} Mo, durée {result.Duration}, pic {peak >> 20} Mo, "
                      + $"appli {Process.GetCurrentProcess().PeakWorkingSet64 >> 20} Mo, {recorder.Reports.Count} rapports");
    }

    [Fact]
    public async Task Preview_speed_and_estimate()
    {
        if (Environment.GetEnvironmentVariable("MEMECLIP_BENCH") is not { } clips) return;
        using var temp = new TempFolder();
        foreach (var file in Directory.GetFiles(clips))
        {
            var info = await new MediaProbe((await Tools.LocateAsync()).FFprobe).InspectAsync(file, default);
            var source = new SourceVideo("youtube-jNQXAC9IVRw", SourcePlatform.YouTube, "https://www.youtube.com/watch?v=jNQXAC9IVRw", null, "t", null,
                TimeSpan.FromSeconds(3600), info.StoredWidth, info.StoredHeight, true, null, [info.StoredHeight]);
            var engine = new ClipEngine(Tools.Toolchain, temp.File("cache"), (_, _) => new LocalDownloader(file));
            async Task<(double Seconds, GifPreviewResult Result)> TimeAsync(IGifPreview preview, GifSettings settings, FrameSettings frame)
            {
                var watch = Stopwatch.StartNew();
                var result = await preview.RenderAsync(settings, frame, CaptionBands.None, default);
                return (watch.Elapsed.TotalSeconds, result);
            }

            log.WriteLine($"== {Path.GetFileName(file)}");
            await using (var preview = await engine.OpenGifPreviewAsync(source, [new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(6))], null, default))
                foreach (var encoder in Enum.GetValues<GifEncoder>())
                {
                    var frame = Original with { CropX = encoder == GifEncoder.Gifski ? 0.1 : 0.2 };
                    var first = await TimeAsync(preview, new(encoder, 30, 15, 400), new(OutputAspect.Square1x1, FitMode.Crop, frame.CropX));
                    var again = await TimeAsync(preview, new(encoder, 31, 15, 400), new(OutputAspect.Square1x1, FitMode.Crop, frame.CropX));
                    var wide = await TimeAsync(preview, new(encoder, 30, 20, 480), Original);
                    log.WriteLine($"{encoder} 4 s : cadre changé {first.Seconds:0.00} s, compression seule {again.Seconds:0.00} s, 480 px 20 i/s {wide.Seconds:0.00} s");
                    var watch = Stopwatch.StartNew();
                    using var cancel = new CancellationTokenSource();
                    var render = preview.RenderAsync(new(encoder, 5, 30, 900), Original, CaptionBands.None, cancel.Token);
                    await Task.Delay(encoder == GifEncoder.Gifski ? 300 : 900);
                    watch.Restart();
                    await cancel.CancelAsync();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => render);
                    log.WriteLine($"   annulé en {watch.ElapsedMilliseconds} ms");
                }

            if (info.Duration < 25) continue;
            ClipSegment[] all = [new(TimeSpan.FromSeconds(0), TimeSpan.FromSeconds(Math.Floor(info.Duration) - 1))];
            await using var excerpt = await engine.OpenGifPreviewAsync(source, all, null, default);
            foreach (var encoder in Enum.GetValues<GifEncoder>())
                foreach (var compression in (int[])[10, 60])
                {
                    var gif = new GifSettings(encoder, compression, 15, 320);
                    var estimated = (await excerpt.RenderAsync(gif, Original, CaptionBands.None, default)).EstimatedTotalBytes;
                    var real = (await engine.ExportAsync(new(source, all, OutputQuality.Source, Original, 1, temp.File("x.gif"), null, gif), null, default)).SizeBytes;
                    log.WriteLine($"{encoder} c{compression} : estimé {estimated >> 10} Ko, réel {real >> 10} Ko ({100.0 * estimated / real - 100:+0;-0} %)");
                }
        }
    }
}
