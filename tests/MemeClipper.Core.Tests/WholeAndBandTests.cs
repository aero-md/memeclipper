using System.Globalization;
using MemeClipper.Core.Media;
using MemeClipper.Core.Processes;

namespace MemeClipper.Core.Tests;

/// <summary>Bandes de légende, vidéo entière et disque plein, avec le vrai ffmpeg.</summary>
public class WholeAndBandTests : IDisposable
{
    private static readonly FrameSettings Original = new(OutputAspect.Original, FitMode.Crop);
    private static readonly TempFolder Media = new();

    // Un aplat orange sans matrice annoncée : c'est là que la couleur dérive si on ajoute des bandes sans y penser.
    private static readonly Lazy<Task<string>> Orange = new(async () =>
    {
        var path = Media.File("orange.mp4");
        await Tools.FFmpegAsync("-f", "lavfi", "-i", "color=orange:s=640x480:r=30:d=30,format=yuv420p", "-f", "lavfi", "-i", "sine=d=30",
            "-c:v", "libx264", "-preset", "ultrafast", "-crf", "10", "-c:a", "aac", path);
        return path;
    });

    static WholeAndBandTests() => AppDomain.CurrentDomain.ProcessExit += (_, _) => Media.Dispose();

    private readonly TempFolder _temp = new();
    private string Output => _temp.File("sortie.mp4");

    public void Dispose() => _temp.Dispose();

    private static SourceVideo Source(double seconds) => new("youtube-jNQXAC9IVRw", SourcePlatform.YouTube,
        "https://www.youtube.com/watch?v=jNQXAC9IVRw", null, "t", null, TimeSpan.FromSeconds(seconds), 640, 480, true, null, [480]);

    private static ClipSegment[] Second => [new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4))];

    private ExportRequest Request(ClipSegment[] segments, CaptionBands? bands = null, GifSettings? gif = null, double duration = 30) =>
        new(Source(duration), segments, OutputQuality.Source, Original, 1, gif is null ? Output : _temp.File("sortie.gif"), bands, gif);

    private ClipEngine Engine(LocalDownloader downloader, Func<string, long>? freeSpace = null) =>
        new(Tools.Toolchain, _temp.File("cache"), (_, _) => downloader, freeSpace: freeSpace);

    private async Task<CaptionBand> BandAsync(string color, double ratio)
    {
        var path = _temp.File(color + ".png");
        await Tools.FFmpegAsync("-f", "lavfi", "-i", $"color={color}:s=900x250,format=rgba", "-frames:v", "1", path);
        return new(path, ratio);
    }

    private async Task<byte[]> PixelsAsync(string path, string filter, string format)
    {
        var raw = _temp.File("pixels.raw");
        await Tools.FFmpegAsync("-i", path, "-an", "-vf", filter, "-pix_fmt", format, "-f", "rawvideo", raw);
        return await File.ReadAllBytesAsync(raw);
    }

    private void AssertClean()
    {
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_temp.File("cache"), "work")));
        Assert.Empty(Directory.GetFiles(_temp.Path, ".memeclip-*"));
    }

    [Fact]
    public async Task Mp4_bands_keep_exact_colors_and_leave_the_picture_alone()
    {
        var engine = Engine(new(await Orange.Value));
        await engine.ExportAsync(Request(Second), null, default);
        var alone = await PixelsAsync(Output, "crop=200:200:200:100,scale=1:1:flags=area", "rgb24");

        var bands = new CaptionBands(await BandAsync("white", 0.31), await BandAsync("black", 0.2));
        var result = await engine.ExportAsync(Request(Second, bands), null, default);
        Assert.Equal((640, 148 + 480 + 96), (result.Width, result.Height));

        // Valeurs codées : 235/16 et chrominance neutre, exactes.
        AssertPlane(await PixelsAsync(Output, "crop=640:128:0:0", "yuv420p"), 640 * 128, 235, 0);
        AssertPlane(await PixelsAsync(Output, "crop=640:80:0:644", "yuv420p"), 640 * 80, 16, 0);
        // Au bord de l'image, H.264 partage ses blocs entre les deux et laisse un écart invisible.
        AssertPlane(await PixelsAsync(Output, "crop=640:20:0:128", "yuv420p"), 640 * 20, 235, 3);
        AssertPlane(await PixelsAsync(Output, "crop=640:16:0:628", "yuv420p"), 640 * 16, 16, 3);

        // Même orange, relu comme le ferait un lecteur, alors que l'image dépasse maintenant 576 lignes.
        var framed = await PixelsAsync(Output, "crop=200:200:200:248,scale=1:1:flags=area", "rgb24");
        Assert.All(alone.Zip(framed), p => Assert.InRange(p.First - p.Second, -1, 1));
        var probe = await ProcessRunner.RunAsync(new((await Tools.LocateAsync()).FFprobe,
            ["-v", "error", "-select_streams", "v", "-show_entries", "stream=color_space,color_range", "-of", "csv=p=0", Output]), default);
        Assert.Equal("tv,smpte170m", probe.Output.Trim());
        AssertClean();
    }

    [Fact]
    public async Task Mp4_with_several_segments_bands_and_volume()
    {
        // Image et son changent chaque seconde : gris 60 + 20n, amplitude 0,05 x (n mod 4 + 1).
        var file = _temp.File("steps.mp4");
        await Tools.FFmpegAsync("-f", "lavfi", "-i", "nullsrc=s=640x480:r=30:d=30,format=yuv420p,geq=lum='60+20*mod(floor(T+0.001),8)':cb=128:cr=128",
            "-f", "lavfi", "-i", "aevalsrc='0.05*(mod(floor(t),4)+1)*sin(2*PI*500*t)':s=48000:d=30",
            "-c:v", "libx264", "-preset", "ultrafast", "-crf", "8", "-c:a", "aac", file);
        ClipSegment[] segments = [new(TimeSpan.FromSeconds(13), TimeSpan.FromSeconds(14)), new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3)),
            new(TimeSpan.FromSeconds(24), TimeSpan.FromSeconds(25))];
        var bands = new CaptionBands(await BandAsync("black", 0.25), await BandAsync("white", 0.25));
        var result = await Engine(new(file)).ExportAsync(Request(segments, bands) with { Volume = 2 }, null, default);
        Assert.Equal((640, 720), (result.Width, result.Height));
        Assert.Equal(3, result.Duration.TotalSeconds, 0.05);

        var lights = (await PixelsAsync(Output, "crop=600:440:20:140,scale=2:2:flags=area", "yuv420p")).Chunk(6).Select(f => (int)f[0]).ToArray();
        Assert.Equal(90, lights.Length);
        var raw = _temp.File("sound.f32");
        await Tools.FFmpegAsync("-i", Output, "-vn", "-af", "pan=mono|c0=c0", "-ar", "48000", "-f", "f32le", raw);
        var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(await File.ReadAllBytesAsync(raw)).ToArray();
        foreach (var (second, index) in new[] { 13, 2, 24 }.Select((s, i) => (s, i)))
        {
            Assert.All(lights.Skip(index * 30).Take(30), l => Assert.InRange(l, 60 + 20 * (second % 8) - 2, 60 + 20 * (second % 8) + 2));
            var amplitude = Math.Sqrt(2 * samples.Skip(index * 48000 + 9600).Take(28800).Average(v => (double)v * v));
            Assert.Equal(2 * 0.05 * (second % 4 + 1), amplitude, 0.01);
        }
        AssertPlane(await PixelsAsync(Output, "crop=640:96:0:0", "yuv420p"), 640 * 96, 16, 0);
        AssertPlane(await PixelsAsync(Output, "crop=640:96:0:624", "yuv420p"), 640 * 96, 235, 0);
        AssertClean();
    }

    private static void AssertPlane(byte[] frames, int luma, int expected, int tolerance)
    {
        foreach (var frame in frames.Chunk(luma * 3 / 2))
        {
            Assert.Equal(0, frame.Take(luma).Count(p => Math.Abs(p - expected) > tolerance));
            Assert.Equal(0, frame.Skip(luma).Count(p => Math.Abs(p - 128) > tolerance));
        }
    }

    [Theory]
    [InlineData(GifEncoder.Gifski, 1)]
    [InlineData(GifEncoder.Gifski, 2)]
    [InlineData(GifEncoder.FFmpeg, 1)]
    [InlineData(GifEncoder.FFmpeg, 2)]
    public async Task Strongest_compression_keeps_plain_bands(GifEncoder encoder, int seed)
    {
        // Une image qui réclame toute la palette, dont des tons voisins du blanc et du noir.
        var file = _temp.File("busy.mp4");
        await Tools.FFmpegAsync("-f", "lavfi", "-i", $"gradients=s=640x480:seed={seed}:c0=0xF0F4FF:c1=0x100C08:c2=0xFF8020:c3=0x2060F0:nb_colors=4:speed=0.05:r=30:d=30",
            "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", file);
        var bands = new CaptionBands(await BandAsync("white", 0.2), await BandAsync("black", 0.2));
        await Engine(new(file)).ExportAsync(Request(Second, bands, new(encoder, 100, 15, 320)), null, default);
        Assert.Equal([255], (await PixelsAsync(_temp.File("sortie.gif"), "crop=320:48:0:0", "rgb24")).Distinct());
        Assert.Equal([0], (await PixelsAsync(_temp.File("sortie.gif"), "crop=320:48:0:288", "rgb24")).Distinct());
    }

    [Fact]
    public async Task Bad_bands_are_refused_before_downloading()
    {
        var good = await BandAsync("white", 0.3);
        var broken = _temp.File("tronqué.png");
        await File.WriteAllBytesAsync(broken, (await File.ReadAllBytesAsync(good.ImagePath))[..60]);
        var text = _temp.File("texte.png");
        await File.WriteAllTextAsync(text, "pas une image");
        var downloader = new LocalDownloader(await Orange.Value);
        CaptionBand[] bad = [good with { HeightRatio = 0.04 }, good with { HeightRatio = 1.01 }, good with { HeightRatio = double.NaN },
            new(_temp.File("absent.png"), 0.3), new(broken, 0.3), new(text, 0.3)];
        foreach (var band in bad)
            Assert.Equal(ClipError.Internal, (await Assert.ThrowsAsync<ClipException>(() =>
                Engine(downloader).ExportAsync(Request(Second, new(Bottom: band)), null, default))).Code);
        Assert.Equal(0, downloader.SectionCalls + downloader.WholeCalls);
        Assert.False(File.Exists(Output));
        AssertClean();
    }

    [Theory]
    [InlineData(30)]
    [InlineData(40000)] // annoncée 11 h : la limite de 30 min ne protège que le repli
    public async Task No_segment_means_the_whole_video(double announced)
    {
        var downloader = new LocalDownloader(await Orange.Value);
        var recorder = new Recorder();
        var result = await Engine(downloader).ExportAsync(Request([], duration: announced), recorder, default);
        Assert.Equal((0, 1), (downloader.SectionCalls, downloader.WholeCalls));
        Assert.Equal(30, result.Duration.TotalSeconds, 0.05);
        var frames = await ProcessRunner.RunAsync(new((await Tools.LocateAsync()).FFprobe,
            ["-v", "error", "-select_streams", "v", "-count_packets", "-show_entries", "stream=nb_read_packets", "-of", "csv=p=0", Output]), default);
        Assert.InRange(int.Parse(frames.Output, CultureInfo.InvariantCulture), 900, 901);
        Assert.Contains(recorder.Reports, r => r is { Stage: WorkStage.Encoding, Fraction: > 0.55 and < 0.95 });
        AssertClean();
    }

    [Fact]
    public async Task Whole_video_as_a_gif()
    {
        var result = await Engine(new(await Orange.Value)).ExportAsync(Request([], gif: new(GifEncoder.FFmpeg, 50, 5, 100)), null, default);
        Assert.Equal((100, 75), (result.Width, result.Height));
        Assert.Equal(30, result.Duration.TotalSeconds, 0.05);
        AssertClean();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(WorkStage.Encoding)]
    public async Task Disk_is_never_filled(WorkStage? fullFrom)
    {
        var full = fullFrom is null;
        var downloader = new LocalDownloader(await Orange.Value);
        var recorder = new Recorder { OnReport = r => full |= r.Stage == fullFrom };
        var engine = Engine(downloader, _ => full ? 100L << 20 : 1L << 40);
        var gif = new GifSettings(GifEncoder.Gifski, 0, 30, 640);
        Assert.Equal(ClipError.DiskFull, (await Assert.ThrowsAsync<ClipException>(() => engine.ExportAsync(Request([], gif: gif), recorder, default))).Code);
        Assert.Equal(full && fullFrom is null ? 0 : 1, downloader.WholeCalls);
        Assert.False(File.Exists(_temp.File("sortie.gif")));
        AssertClean();
    }

    [Fact]
    public async Task Shortage_is_announced_from_the_first_estimate()
    {
        var error = await Assert.ThrowsAsync<ClipException>(() => DiskGuard.RunAsync([_temp.Path], _ => 1L << 30, async guard =>
        {
            guard.Expect(_temp.Path, 100L << 20);
            Assert.False(guard.Token.IsCancellationRequested);
            guard.Expect(_temp.Path, 2L << 30);
            await Task.Delay(Timeout.Infinite, guard.Token);
            return 0;
        }, default));
        Assert.Equal(ClipError.DiskFull, error.Code);
    }
}
