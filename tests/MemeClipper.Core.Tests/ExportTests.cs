using MemeClipper.Core.Media;
using MemeClipper.Core.Processes;

namespace MemeClipper.Core.Tests;

/// <summary>Vrai ffmpeg, vidéos générées. L'image N porte la luminance 20 + 2 x (N mod 100) : on relit donc les numéros exacts.</summary>
public class ExportTests : IDisposable
{
    private const double Fps = 30;
    private static readonly FrameSettings Original = new(OutputAspect.Original, FitMode.Crop);
    private static readonly TempFolder Media = new();
    private static readonly Lazy<Task<string>> Numbered = new(async () =>
    {
        var path = Media.File("numbered.mp4");
        await Tools.FFmpegAsync("-f", "lavfi", "-i", "nullsrc=s=320x180:r=30:d=60,format=yuv420p,geq=lum='20+2*mod(N,100)':cb=128:cr=128",
            "-f", "lavfi", "-i", "sine=f=440:r=44100:d=60", "-c:v", "libx264", "-preset", "veryfast", "-crf", "8", "-g", "150", "-bf", "3",
            "-c:a", "aac", "-shortest", path);
        return path;
    });

    static ExportTests() => AppDomain.CurrentDomain.ProcessExit += (_, _) => Media.Dispose();

    private readonly TempFolder _temp = new();
    private string Output => _temp.File("sortie d'été.mp4");
    private string Cache => _temp.File("cache");

    public void Dispose() => _temp.Dispose();

    private ClipEngine Engine(LocalDownloader downloader, long previewBytes = 1L << 30) =>
        new(Tools.Toolchain, Cache, (_, _) => downloader, previewBytes);

    private static SourceVideo Source(double seconds = 60, int width = 320, int height = 180, string id = "youtube-jNQXAC9IVRw") => new(id, SourcePlatform.YouTube,
        "https://www.youtube.com/watch?v=jNQXAC9IVRw", null, "t", null, TimeSpan.FromSeconds(seconds), width, height, true, null, [height]);

    private static ClipSegment Segment(double start, double end) => new(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end));

    private ExportRequest Request(IReadOnlyList<ClipSegment> segments, FrameSettings? frame = null, double volume = 1, SourceVideo? source = null) =>
        new(source ?? Source(), segments, OutputQuality.Source, frame ?? Original, volume, Output);

    private async Task<int[]> FrameNumbersAsync(string path)
    {
        var raw = _temp.File("frames.yuv");
        await Tools.FFmpegAsync("-i", path, "-an", "-vf", "scale=2:2:flags=area", "-pix_fmt", "yuv420p", "-f", "rawvideo", raw);
        return [.. (await File.ReadAllBytesAsync(raw)).Chunk(6).Select(f => (int)Math.Round((f[0] - 20) / 2d))];
    }

    private static int[] Expected(params (int From, int Count)[] ranges) =>
        [.. ranges.SelectMany(r => Enumerable.Range(r.From, r.Count)).Select(n => n % 100)];

    private void AssertClean()
    {
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(Cache, "work")));
        Assert.Empty(Directory.GetFiles(_temp.Path, ".memeclip-*"));
    }

    [Fact]
    public async Task Two_segments_contain_exactly_the_requested_frames()
    {
        var downloader = new LocalDownloader(await Numbered.Value);
        var recorder = new Recorder();
        // Ordre inversé, coupes loin des images clés (une toutes les 5 s), débuts entre deux images.
        var result = await Engine(downloader).ExportAsync(Request([Segment(42.51, 44), Segment(7.1, 8.1)]), recorder, default);

        Assert.Equal((1, 0), (downloader.SectionCalls, downloader.WholeCalls));
        Assert.Equal(Expected((1275, 45), (213, 30)), await FrameNumbersAsync(Output));
        Assert.Equal((320, 180), (result.Width, result.Height));
        Assert.Equal(2.5, result.Duration.TotalSeconds, 0.05);
        Assert.Equal(new FileInfo(Output).Length, result.SizeBytes);
        var fractions = recorder.Reports.Select(r => r.Fraction).OfType<double>().ToList();
        Assert.Equal(fractions.Order(), fractions);
        Assert.Equal(1, fractions[^1]);
        AssertClean();
    }

    [Fact]
    public async Task Extract_without_source_time_is_detected_and_replaced()
    {
        var downloader = new LocalDownloader(await Numbered.Value) { LosesTimestamps = true };
        await Engine(downloader).ExportAsync(Request([Segment(40, 41)]), null, default);
        Assert.Equal((2, 1), (downloader.SectionCalls, downloader.WholeCalls));
        Assert.Equal(Expected((1200, 30)), await FrameNumbersAsync(Output));
    }

    [Fact]
    public async Task Start_and_end_of_the_video()
    {
        await Engine(new(await Numbered.Value)).ExportAsync(Request([Segment(0, 0.5), Segment(59.5, 75)]), null, default);
        Assert.Equal(Expected((0, 15), (1785, 15)), await FrameNumbersAsync(Output));
    }

    [Fact]
    public async Task Output_format_and_volume()
    {
        var engine = Engine(new(await Numbered.Value));
        await engine.ExportAsync(Request([Segment(10, 12)], new(OutputAspect.Vertical9x16, FitMode.Crop), 3), null, default);
        var tools = await Tools.LocateAsync();
        var probe = await ProcessRunner.RunAsync(new(tools.FFprobe,
            ["-v", "error", "-show_entries", "stream=codec_name,pix_fmt,width,height,sample_aspect_ratio", "-of", "csv=p=0", Output]), default);
        Assert.Contains("h264,100,180,1:1,yuv420p", probe.Output);
        Assert.Contains("aac", probe.Output);
        // faststart : l'index précède les données.
        var bytes = await File.ReadAllBytesAsync(Output);
        Assert.InRange(bytes.AsSpan().IndexOf("moov"u8), 0, bytes.AsSpan().IndexOf("mdat"u8));

        await engine.ExportAsync(Request([Segment(10, 12)], volume: 0), null, default);
        Assert.False((await new MediaProbe(tools.FFprobe).InspectAsync(Output, default)).HasAudio);
    }

    [Theory]
    [InlineData(0.5, 0.4, 0.2)]
    [InlineData(1, 0.4, 0.4)]
    [InlineData(2, 0.2, 0.4)]
    [InlineData(3, 0.8, 0.97)]
    [InlineData(1, 0.4, 0.4, "stereo")]
    [InlineData(1, 0.4, 0.4, "5.1")]
    public async Task Gain_is_linear_then_limited(double volume, double amplitude, double expectedPeak, string layout = "mono")
    {
        var path = _temp.File("tone.mp4");
        await Tools.FFmpegAsync("-f", "lavfi", "-i", "testsrc2=s=64x64:r=30:d=30", "-f", "lavfi", "-i",
            $"aevalsrc={ExportPlan.N(amplitude)}*sin(2*PI*440*t):s=48000:d=30:c={layout}", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "flac", "-strict", "-2", path);
        await Engine(new(path)).ExportAsync(Request([Segment(10, 12)], volume: volume, source: Source(30, 64, 64)), null, default);
        var samples = await SamplesAsync(Output);
        var steady = samples.Skip(4800).Take(76800).ToArray();
        // La crête ondule après l'AAC ; la valeur efficace d'une sinusoïde donne l'amplitude réelle.
        if (volume * amplitude < 0.97) Assert.Equal(expectedPeak, Math.Sqrt(2 * steady.Average(s => (double)s * s)), expectedPeak * 0.03);
        else Assert.InRange(steady.Max(Math.Abs), expectedPeak * 0.93, 1);
    }

    [Fact]
    public async Task Silent_source_exports_without_audio()
    {
        var path = _temp.File("silent.mp4");
        await Tools.FFmpegAsync("-f", "lavfi", "-i", "testsrc2=s=128x72:r=25:d=30", "-c:v", "libx264", "-preset", "ultrafast", path);
        await Engine(new(path)).ExportAsync(Request([Segment(3, 4), Segment(20, 21)], source: Source(30, 128, 72)), null, default);
        var info = await new MediaProbe((await Tools.LocateAsync()).FFprobe).InspectAsync(Output, default);
        Assert.False(info.HasAudio);
        Assert.Equal(2, info.Duration, 0.05);
    }

    [Theory]
    [InlineData("30", 0)]
    [InlineData("30000/1001", 0)]
    [InlineData("25", 0)]
    [InlineData("24", 0.3)] // piste son qui démarre en retard
    public async Task Sound_and_picture_stay_together_across_many_segments(string rate, double audioDelay)
    {
        // Un éclair et un bip au début de chaque seconde.
        var path = _temp.File("sync.mp4");
        await Tools.FFmpegAsync("-f", "lavfi", "-i", $"nullsrc=s=64x64:r={rate}:d=60,format=yuv420p,geq=lum='if(lt(mod(T+0.0001,1),0.2),235,16)':cb=128:cr=128",
            "-itsoffset", ExportPlan.N(audioDelay), "-f", "lavfi", "-i",
            $"aevalsrc='if(lt(mod(t+{ExportPlan.N(audioDelay)},1),0.2),0.5*sin(2*PI*1000*t),0)':s=44100:d=59",
            "-c:v", "libx264", "-preset", "ultrafast", "-g", "120", "-c:a", "aac", path);
        ClipSegment[] segments = [.. Enumerable.Range(0, 12).Select(i => Segment(i * 4 + 0.537, i * 4 + 2.341))];
        await Engine(new(path)).ExportAsync(Request(segments, volume: 1.5, source: Source(60, 64, 64)), null, default);

        var raw = _temp.File("flash.yuv");
        await Tools.FFmpegAsync("-i", Output, "-an", "-vf", "scale=2:2", "-pix_fmt", "yuv420p", "-f", "rawvideo", raw);
        var lights = (await File.ReadAllBytesAsync(raw)).Chunk(6).Select(f => f[0] > 120).ToArray();
        var fps = rate.Split('/') is [var n, var d] ? double.Parse(n) / double.Parse(d) : double.Parse(rate);
        var flashes = Enumerable.Range(1, lights.Length - 1).Where(i => lights[i] && !lights[i - 1]).Select(i => i / fps).ToList();

        var samples = await SamplesAsync(Output);
        // Enveloppe par tranches de 2 ms, pour ignorer les passages à zéro de la sinusoïde.
        var loud = samples.Chunk(96).Select(c => c.Max(Math.Abs) > 0.25).ToArray();
        var beeps = Enumerable.Range(20, loud.Length - 20).Where(i => loud[i] && !loud[(i - 20)..i].Any(x => x)).Select(i => i * 0.002).ToList();

        Assert.Equal(24, flashes.Count);
        Assert.Equal(flashes.Count, beeps.Count);
        Assert.All(flashes.Zip(beeps), p => Assert.InRange(p.Second - p.First, -0.045, 0.045));
        // Pas de dérive : l'écart du dernier passage vaut celui du premier.
        Assert.InRange(beeps[^1] - flashes[^1] - (beeps[0] - flashes[0]), -0.045, 0.045);
    }

    private async Task<float[]> SamplesAsync(string path)
    {
        var raw = _temp.File("audio.f32");
        await Tools.FFmpegAsync("-i", path, "-vn", "-af", "pan=mono|c0=c0", "-ar", "48000", "-f", "f32le", raw);
        return System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(await File.ReadAllBytesAsync(raw)).ToArray();
    }

    [Fact]
    public async Task Many_segments_go_through_a_filter_file()
    {
        ClipSegment[] segments = [.. Enumerable.Range(0, 40).Select(i => Segment(i, i + 0.2))];
        await Engine(new(await Numbered.Value)).ExportAsync(Request(segments), null, default);
        Assert.Equal(Expected([.. Enumerable.Range(0, 40).Select(i => (i * 30, 6))]), await FrameNumbersAsync(Output));
    }

    [Fact]
    public async Task Cancelling_the_encoder_leaves_nothing_and_keeps_the_old_file()
    {
        await File.WriteAllTextAsync(Output, "ancien");
        var crashed = _temp.File($".memeclip-{Guid.NewGuid():N}.mp4");
        await File.WriteAllTextAsync(crashed, "");
        File.SetLastWriteTimeUtc(crashed, DateTime.UtcNow.AddDays(-2));
        using var cancel = new CancellationTokenSource();
        var recorder = new Recorder { OnReport = r => { if (r.Stage == WorkStage.Encoding) cancel.CancelAfter(150); } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await Engine(new(await Numbered.Value)).ExportAsync(Request([Segment(0, 60)], new(OutputAspect.Wide16x9, FitMode.Stretch)), recorder, cancel.Token));
        Assert.Contains(recorder.Reports, r => r.Stage == WorkStage.Encoding);
        Assert.Equal("ancien", await File.ReadAllTextAsync(Output));
        AssertClean();
    }

    [Fact]
    public async Task Unwritable_output_fails_before_downloading()
    {
        var downloader = new LocalDownloader(await Numbered.Value);
        var request = Request([Segment(1, 2)]) with { OutputPath = _temp.File(@"absent\x.mp4") };
        Assert.Equal(ClipError.OutputNotWritable, (await Assert.ThrowsAsync<ClipException>(() => Engine(downloader).ExportAsync(request, null, default))).Code);
        Assert.Equal(0, downloader.SectionCalls);
    }

    [Fact]
    public async Task Preview_is_measured_cached_and_trimmed()
    {
        var file = await Numbered.Value;
        var downloader = new LocalDownloader(file);
        var engine = Engine(downloader, new FileInfo(file).Length * 3 / 2);
        var first = await engine.PreparePreviewAsync(Source(), null, default);
        Assert.Equal((320, 180, true), (first.Width, first.Height, first.HasAudio));
        Assert.Equal(60, first.Duration.TotalSeconds, 0.1);
        Assert.Equal(first, await engine.PreparePreviewAsync(Source(), null, default));
        Assert.Equal(1, downloader.WholeCalls);

        var second = await engine.PreparePreviewAsync(Source(id: "youtube-JNQXAC9IVRw"), null, default);
        Assert.True(File.Exists(second.Path));
        Assert.False(File.Exists(first.Path));

        await File.WriteAllTextAsync(second.Path, "tronqué");
        await engine.PreparePreviewAsync(Source(id: "youtube-JNQXAC9IVRw"), null, default);
        Assert.Equal(3, downloader.WholeCalls);
        AssertClean();
    }
}
