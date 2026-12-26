using System.Diagnostics;
using MemeClipper.Core.Media;

namespace MemeClipper.Core.Tests;

/// <summary>Vrai ffmpeg et vrai gifski. L'image N de la vidéo est un gris uni de luminance 20 + 2 x (N mod 100).</summary>
public class GifTests : IDisposable
{
    private static readonly FrameSettings Original = new(OutputAspect.Original, FitMode.Crop);
    private static readonly TempFolder Media = new();
    private static readonly Lazy<Task<string>> Numbered = new(async () =>
    {
        var path = Media.File("numbered.mp4");
        await Tools.FFmpegAsync("-f", "lavfi", "-i", "nullsrc=s=320x180:r=30:d=60,format=yuv420p,geq=lum='20+2*mod(N,100)':cb=128:cr=128",
            "-c:v", "libx264", "-preset", "veryfast", "-crf", "4", "-g", "150", path);
        return path;
    });
    private static readonly Lazy<Task<string>> Lively = new(async () =>
    {
        var path = Media.File("lively.mp4");
        await Tools.FFmpegAsync("-f", "lavfi", "-i", "mandelbrot=s=640x360:r=30:maxiter=300", "-t", "30", "-pix_fmt", "yuv420p", "-c:v", "libx264", "-preset", "veryfast", "-crf", "16", path);
        return path;
    });

    static GifTests() => AppDomain.CurrentDomain.ProcessExit += (_, _) => Media.Dispose();

    private readonly TempFolder _temp = new();
    private string Output => _temp.File("sortie d'été.gif");
    private string Work => Path.Combine(_temp.File("cache"), "work");

    public void Dispose() => _temp.Dispose();

    private ClipEngine Engine(string file, string? gifski = null) => new(Tools.Toolchain, _temp.File("cache"), (_, _) => new LocalDownloader(file), gifski: gifski);

    private static SourceVideo Source(double seconds, int width, int height) => new("youtube-jNQXAC9IVRw", SourcePlatform.YouTube,
        "https://www.youtube.com/watch?v=jNQXAC9IVRw", null, "t", null, TimeSpan.FromSeconds(seconds), width, height, true, null, [height]);

    private static ClipSegment Segment(double start, double end) => new(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end));

    private ExportRequest Request(IReadOnlyList<ClipSegment> segments, GifSettings gif, FrameSettings? frame = null, CaptionBands? bands = null, SourceVideo? source = null) =>
        new(source ?? Source(60, 320, 180), segments, OutputQuality.Source, frame ?? Original, 1, Output, bands, gif);

    private async Task<CaptionBand> BandAsync(string color, double ratio)
    {
        var path = _temp.File($"bande {color}.png");
        await Tools.FFmpegAsync("-f", "lavfi", "-i", $"color={color}:s=640x200,format=rgb24", "-frames:v", "1", path);
        return new(path, ratio);
    }

    private async Task<byte[]> PixelsAsync(string path, string filter)
    {
        var raw = _temp.File("pixels.rgb");
        await Tools.FFmpegAsync("-i", path, "-vf", filter, "-fps_mode", "passthrough", "-pix_fmt", "rgb24", "-f", "rawvideo", raw);
        return await File.ReadAllBytesAsync(raw);
    }

    /// <summary>Le gris plein écran 0-255 revient à la luminance limitée, donc au numéro d'image.</summary>
    private async Task<int[]> NumbersAsync(string path) =>
        [.. (await PixelsAsync(path, "fps=100,scale=1:1:flags=area")).Chunk(3).Select(p => (int)Math.Round((p[1] * 219 / 255d + 16 - 20) / 2))];

    [Theory]
    [InlineData(GifEncoder.Gifski)]
    [InlineData(GifEncoder.FFmpeg)]
    public async Task Segments_keep_their_frames_and_exact_duration(GifEncoder encoder)
    {
        var recorder = new Recorder();
        var result = await Engine(await Numbered.Value).ExportAsync(
            Request([Segment(42, 43.5), Segment(7, 8)], new(encoder, 0, 15, 200)), recorder, default);
        var gif = GifFile.Read(Output);
        Assert.Equal((200, 112, 0), (gif.Width, gif.Height, gif.Loops));
        Assert.Equal(2.5, gif.Duration.TotalSeconds, 0.011);
        Assert.Equal((200, 112, gif.Duration, gif.Size), (result.Width, result.Height, result.Duration, result.SizeBytes));

        // À l'instant t du GIF, l'image de la source affichée à cet instant, à une image près.
        var numbers = await NumbersAsync(Output);
        for (var i = 3; i < 245; i += 10)
        {
            var t = i / 100d;
            var expected = (int)(t < 1.5 ? (42 + t) * 30 : (7 + t - 1.5) * 30) % 100;
            // Écart circulaire : l'image 100 porte de nouveau le numéro 0.
            Assert.InRange((numbers[i] - expected + 150) % 100 - 50, -3, 1);
        }
        var fractions = recorder.Reports.Select(r => r.Fraction).OfType<double>().ToList();
        Assert.Equal(fractions.Order(), fractions);
        Assert.Equal(1, fractions[^1]);
        Assert.Empty(Directory.GetFileSystemEntries(Work));
        Assert.Empty(Directory.GetFiles(_temp.Path, ".memeclip-*"));
    }

    [Theory]
    [InlineData(GifEncoder.Gifski)]
    [InlineData(GifEncoder.FFmpeg)]
    public async Task Bands_are_added_around_the_picture_with_exact_colors(GifEncoder encoder)
    {
        var bands = new CaptionBands(await BandAsync("white", 0.25), await BandAsync("black", 0.5));
        await Engine(await Lively.Value).ExportAsync(
            Request([Segment(3, 4)], new(encoder, 20, 10, 300), new(OutputAspect.Square1x1, FitMode.Crop), bands, Source(30, 640, 360)), null, default);
        var gif = GifFile.Read(Output);
        Assert.Equal((300, 525), (gif.Width, gif.Height));
        Assert.All(await PixelsAsync(Output, "crop=300:75:0:0"), p => Assert.Equal(255, p));
        Assert.All(await PixelsAsync(Output, "crop=300:150:0:375"), p => Assert.Equal(0, p));
        Assert.Contains(await PixelsAsync(Output, "crop=300:300:0:75"), p => p is > 40 and < 215);
    }

    [Fact]
    public async Task Width_and_rate_never_exceed_the_source()
    {
        var result = await Engine(await Lively.Value).ExportAsync(
            Request([Segment(3, 4)], new(GifEncoder.Gifski, 0, 50, 1000), new(OutputAspect.Vertical9x16, FitMode.Crop), source: Source(30, 640, 360)), null, default);
        Assert.Equal((202, 360), (result.Width, result.Height));
        Assert.Equal(30, GifFile.Read(Output).Frames);
    }

    [Theory]
    [InlineData(GifEncoder.Gifski)]
    [InlineData(GifEncoder.FFmpeg)]
    public async Task Preview_is_the_same_gif_as_the_export(GifEncoder encoder)
    {
        var engine = Engine(await Lively.Value);
        ClipSegment[] segments = [Segment(12.3, 13.5), Segment(2, 3)];
        var (source, settings, frame) = (Source(30, 640, 360), new GifSettings(encoder, 40, 12, 320), new FrameSettings(OutputAspect.Portrait4x5, FitMode.Crop, 0.2));
        var bands = new CaptionBands(Bottom: await BandAsync("white", 0.3));
        await engine.ExportAsync(Request(segments, settings, frame, bands, source), null, default);

        string folder;
        await using (var preview = await engine.OpenGifPreviewAsync(source, segments, null, default))
        {
            Assert.Equal(2.2, preview.ExcerptDuration.TotalSeconds, 0.05);
            Assert.Equal(preview.ExcerptDuration, preview.TotalDuration);
            var result = await preview.RenderAsync(settings, frame, bands, default);
            Assert.Equal(await File.ReadAllBytesAsync(Output), await File.ReadAllBytesAsync(result.Path));
            Assert.Equal((result.SizeBytes, 12), (result.EstimatedTotalBytes, result.Fps));
            // Réglages identiques : rien n'est recalculé.
            Assert.Equal(result, await preview.RenderAsync(settings, frame, bands, default));
            folder = Path.GetDirectoryName(result.Path)!;
        }
        Assert.False(Directory.Exists(folder));
        Assert.Empty(Directory.GetFileSystemEntries(Work));
    }

    [Fact]
    public async Task Preview_renders_side_by_side_and_cancels_quickly()
    {
        var preview = await Engine(await Lively.Value).OpenGifPreviewAsync(Source(30, 640, 360), [Segment(1, 25)], null, default);
        Assert.Equal((10, 24), (preview.ExcerptDuration.TotalSeconds, preview.TotalDuration.TotalSeconds));
        var both = await Task.WhenAll(
            preview.RenderAsync(new(GifEncoder.Gifski, 60, 10, 160), Original, CaptionBands.None, default),
            preview.RenderAsync(new(GifEncoder.FFmpeg, 60, 10, 160), Original, CaptionBands.None, default));
        Assert.All(both, r => Assert.True(r.EstimatedTotalBytes > r.SizeBytes * 1.5));

        foreach (var encoder in Enum.GetValues<GifEncoder>())
        {
            using var cancel = new CancellationTokenSource();
            var render = preview.RenderAsync(new(encoder, 0, 30, 640), Original, CaptionBands.None, cancel.Token);
            await Task.Delay(700);
            var watch = Stopwatch.StartNew();
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => render);
            Assert.InRange(watch.ElapsedMilliseconds, 0, 400);
        }

        // Fermer pendant un rendu l'arrête et supprime tout.
        var last = preview.RenderAsync(new(GifEncoder.Gifski, 0, 30, 640), Original, CaptionBands.None, default);
        await preview.DisposeAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => last);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => preview.RenderAsync(new(GifEncoder.Gifski, 0, 30, 640), Original, CaptionBands.None, default));
        Assert.Empty(Directory.GetFileSystemEntries(Work));
    }

    [Theory]
    [InlineData(GifEncoder.Gifski)]
    [InlineData(GifEncoder.FFmpeg)]
    public async Task Weight_goes_down_with_compression(GifEncoder encoder)
    {
        await using var preview = await Engine(await Lively.Value).OpenGifPreviewAsync(Source(30, 640, 360), [Segment(4, 7)], null, default);
        var weights = new List<long>();
        foreach (var compression in (int[])[0, 15, 30, 45, 60, 75, 90, 100])
            weights.Add((await preview.RenderAsync(new(encoder, compression, 12, 240), Original, CaptionBands.None, default)).SizeBytes);
        Assert.All(weights.Zip(weights.Skip(1)), p => Assert.InRange((double)p.Second / p.First, 0.4, 0.99));
        Assert.True(weights[^1] < weights[0] / 2);
    }

    [Fact]
    public async Task Preview_keeps_only_the_last_four_gifs()
    {
        await using var preview = await Engine(await Lively.Value).OpenGifPreviewAsync(Source(30, 640, 360), [Segment(4, 5)], null, default);
        Task<GifPreviewResult> Render(int compression) =>
            preview.RenderAsync(new(GifEncoder.Gifski, compression, 10, 120), Original, CaptionBands.None, default);
        var paths = new List<string>();
        for (var i = 0; i < 4; i++) paths.Add((await Render(i * 10)).Path);
        // Le premier est redemandé : c'est donc le deuxième qui est devenu le plus ancien.
        Assert.Equal(paths[0], (await Render(0)).Path);
        paths.Add((await Render(40)).Path);
        Assert.Equal([true, false, true, true, true], paths.Select(File.Exists));
        Assert.Equal(4, Directory.GetFiles(Path.GetDirectoryName(paths[0])!, "*.gif").Length);
        // Un rendu effacé est refait, pas annoncé à tort.
        Assert.True(File.Exists((await Render(10)).Path));
    }

    [Fact]
    public async Task Missing_gifski_is_reported()
    {
        var engine = Engine(await Numbered.Value, _temp.File("absent.exe"));
        var error = await Assert.ThrowsAsync<ClipException>(() => engine.ExportAsync(Request([Segment(1, 2)], new(GifEncoder.Gifski, 50, 15, 200)), null, default));
        Assert.Equal((ClipError.ToolsMissing, "gifski"), (error.Code, error.Details));
        Assert.False(File.Exists(Output));
        await engine.ExportAsync(Request([Segment(1, 2)], new(GifEncoder.FFmpeg, 50, 15, 200)), null, default);
    }
}
