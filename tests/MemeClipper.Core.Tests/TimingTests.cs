using System.Runtime.InteropServices;
using MemeClipper.Core.Media;
using MemeClipper.Core.Processes;

namespace MemeClipper.Core.Tests;

/// <summary>
/// Vitesse et freezes, avec le vrai ffmpeg. Vidéo numérotée (luminance 20 + 2 x N) pour les images,
/// éclair et bip au début de chaque seconde pour la synchronisation.
/// </summary>
public class TimingTests : IDisposable
{
    private const int Fps = 30;
    private static readonly FrameSettings Original = new(OutputAspect.Original, FitMode.Crop);
    private static readonly TempFolder Media = new();

    private static readonly Lazy<Task<string>> Numbered = new(() => CreateAsync("numbered.mp4", "geq=lum='20+2*mod(N,100)':cb=128:cr=128",
        "sine=f=440:r=48000:d=20", "20"));

    private static readonly Lazy<Task<string>> Beeps = new(() => CreateAsync("beeps.mp4", "geq=lum='if(lt(mod(T+0.0001,1),0.2),235,16)':cb=128:cr=128",
        "aevalsrc='if(lt(mod(t,1),0.2),0.5*sin(2*PI*1000*t),0)':s=48000:d=20", "20"));

    static TimingTests() => AppDomain.CurrentDomain.ProcessExit += (_, _) => Media.Dispose();

    private readonly TempFolder _temp = new();
    private string Output => _temp.File("sortie.mp4");

    public void Dispose() => _temp.Dispose();

    private static async Task<string> CreateAsync(string name, string picture, string sound, string seconds)
    {
        var path = Media.File(name);
        await Tools.FFmpegAsync("-f", "lavfi", "-i", $"nullsrc=s=64x64:r={Fps}:d={seconds},format=yuv420p,{picture}", "-f", "lavfi", "-i", sound,
            "-c:v", "libx264", "-preset", "veryfast", "-crf", "8", "-g", "90", "-c:a", "aac", path);
        return path;
    }

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);
    private static TimeSpan Frame(int number) => S((double)number / Fps);

    private async Task<ExportResult> ExportAsync(string video, IReadOnlyList<ClipSegment> segments, FreezeSound sound = FreezeSound.Silence, GifSettings? gif = null, double volume = 1)
    {
        var source = new SourceVideo("youtube-jNQXAC9IVRw", SourcePlatform.YouTube, "https://www.youtube.com/watch?v=jNQXAC9IVRw", null, "t", null,
            S(20), 64, 64, true, null, [64]);
        return await new ClipEngine(Tools.Toolchain, _temp.File("cache"), (_, _) => new LocalDownloader(video))
            .ExportAsync(new(source, segments, OutputQuality.Source, Original, volume, gif is null ? Output : _temp.File("sortie.gif"), null, gif, sound), null, default);
    }

    private async Task<int[]> LumaAsync(string path)
    {
        var raw = _temp.File("frames.yuv");
        await Tools.FFmpegAsync("-i", path, "-an", "-vf", "scale=2:2:flags=area", "-pix_fmt", "yuv420p", "-f", "rawvideo", raw);
        return [.. (await File.ReadAllBytesAsync(raw)).Chunk(6).Select(f => (int)f[0])];
    }

    private async Task<int[]> NumbersAsync() => [.. (await LumaAsync(Output)).Select(l => (int)Math.Round((l - 20) / 2d))];

    private async Task<float[]> SamplesAsync()
    {
        var raw = _temp.File("audio.f32");
        await Tools.FFmpegAsync("-i", Output, "-vn", "-af", "pan=mono|c0=c0", "-ar", "48000", "-f", "f32le", raw);
        return MemoryMarshal.Cast<byte, float>(await File.ReadAllBytesAsync(raw)).ToArray();
    }

    /// <summary>Débuts de bips et d'éclairs, en secondes.</summary>
    private async Task<(double[] Flashes, double[] Beeps)> EventsAsync()
    {
        var lights = (await LumaAsync(Output)).Select(l => l > 120).ToArray();
        var loud = (await SamplesAsync()).Chunk(96).Select(c => c.Max(Math.Abs) > 0.2).ToArray();
        return ([.. Enumerable.Range(1, lights.Length - 1).Where(i => lights[i] && !lights[i - 1]).Select(i => (double)i / Fps)],
            [.. Enumerable.Range(20, loud.Length - 20).Where(i => loud[i] && !loud[(i - 20)..i].Any(x => x)).Select(i => i * 0.002)]);
    }

    private static double Loudness(float[] samples, double from, double to) =>
        Math.Sqrt(samples[(int)(from * 48000)..(int)(to * 48000)].Average(s => (double)s * s));

    [Theory]
    [InlineData(0.1)]
    [InlineData(0.5)]
    [InlineData(0.75)]
    [InlineData(1.25)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(8)]
    public async Task Speed_shows_the_right_source_frame_at_every_instant(double speed)
    {
        var result = await ExportAsync(await Numbered.Value, [new(Frame(153), Frame(183), speed)]);
        var expected = Enumerable.Range(0, (int)Math.Round(30 / speed, MidpointRounding.AwayFromZero)).Select(s => (153 + (int)Math.Floor(s * speed + 1e-6)) % 100);
        Assert.Equal(expected, await NumbersAsync());
        Assert.Equal(1 / speed, result.Duration.TotalSeconds, 0.06);
    }

    [Fact]
    public async Task Freezes_hold_exactly_the_chosen_frames()
    {
        // La première, une au milieu et la dernière image, données dans le désordre ; un freeze hors passage ne compte pas.
        await ExportAsync(await Numbered.Value,
        [
            new(Frame(213), Frame(243), 1, [new(Frame(242), S(0.2)), new(Frame(213), S(0.1)), new(Frame(220), S(0.5)), new(Frame(300), S(3))]),
            new(Frame(30), Frame(33)),
        ]);
        int[] expected = [.. Enumerable.Repeat(13, 4), .. Enumerable.Range(14, 6), .. Enumerable.Repeat(20, 16), .. Enumerable.Range(21, 21), .. Enumerable.Repeat(42, 7), 30, 31, 32];
        Assert.Equal(expected, await NumbersAsync());
    }

    [Theory]
    [InlineData(4)]
    [InlineData(0.5)]
    public async Task Freeze_is_exact_even_when_the_speed_skips_frames(double speed)
    {
        await ExportAsync(await Numbered.Value, [new(Frame(200), Frame(240), speed, [new(Frame(217), S(1))])]);
        var numbers = await NumbersAsync();
        Assert.Equal((int)(40 / speed) + 30, numbers.Length);
        Assert.InRange(numbers.Count(n => n == 17), 30, 32);
        Assert.Equal(numbers.Order(), numbers);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Silenced_freeze_keeps_sound_and_picture_together(double speed)
    {
        // Freeze entre deux bips : du silence, puis tout reprend ensemble.
        await ExportAsync(await Beeps.Value, [new(S(2.5), S(8.5), speed, [new(S(4.5), S(1))]), new(S(10.5), S(12.5))]);
        var (flashes, beeps) = await EventsAsync();
        Assert.Equal(8, flashes.Length);
        Assert.Equal(flashes.Length, beeps.Length);
        Assert.All(flashes.Zip(beeps), p => Assert.InRange(p.Second - p.First, -0.045, 0.045));
        Assert.Equal(1 / speed + 1, flashes[2] - flashes[1], 0.05);
    }

    [Fact]
    public async Task Silenced_freeze_is_really_silent()
    {
        await ExportAsync(await Numbered.Value, [new(S(5), S(7), 1, [new(S(6), S(1))])]);
        var samples = await SamplesAsync();
        Assert.True(Loudness(samples, 0.2, 0.95) > 0.05);
        Assert.True(Loudness(samples, 1.05, 1.95) < 0.001);
        Assert.True(Loudness(samples, 2.05, 2.9) > 0.05);
    }

    [Fact]
    public async Task Continuing_sound_runs_ahead_and_past_the_end_of_the_segment()
    {
        // L'extrait téléchargé doit aller chercher la seconde de son en plus.
        await ExportAsync(await Beeps.Value, [new(S(2.5), S(6.5), 1, [new(S(4.5), S(1.5))]), new(S(10.5), S(12.5))], FreezeSound.Continue);
        var (flashes, beeps) = await EventsAsync();
        Assert.Equal([0.5, 1.5, 4, 5, 6, 7], flashes.Select(f => Math.Round(f, 1)));
        // Dans le premier passage, un bip par seconde sans interruption ; le second repart synchronisé.
        Assert.Equal([0.5, 1.5, 2.5, 3.5, 4.5, 6, 7], beeps.Select(b => Math.Round(b, 1)));
    }

    [Fact]
    public async Task Continuing_sound_stops_with_the_video()
    {
        var result = await ExportAsync(await Numbered.Value, [new(S(18), S(20), 1, [new(S(19), S(2))])], FreezeSound.Continue);
        Assert.Equal(4, result.Duration.TotalSeconds, 0.06);
        var samples = await SamplesAsync();
        Assert.True(Loudness(samples, 0.2, 1.8) > 0.05);
        Assert.True(Loudness(samples, 2.2, 3.8) < 0.001);
    }

    [Theory]
    [InlineData(FreezeSound.Silence)]
    [InlineData(FreezeSound.Continue)]
    public async Task Freeze_on_the_first_and_last_frame_keeps_its_length_with_sound(FreezeSound sound)
    {
        var result = await ExportAsync(await Numbered.Value, [new(Frame(60), Frame(90), 1, [new(Frame(60), S(0.5)), new(Frame(89), S(0.5))])], sound);
        Assert.Equal(60, (await NumbersAsync()).Length);
        Assert.Equal(2, result.Duration.TotalSeconds, 0.06);
        var samples = await SamplesAsync();
        Assert.Equal(sound == FreezeSound.Continue, Loudness(samples, 0.1, 0.4) > 0.05);
        Assert.True(Loudness(samples, 0.7, 1.3) > 0.05);
    }

    [Theory]
    [InlineData(GifEncoder.Gifski)]
    [InlineData(GifEncoder.FFmpeg)]
    public async Task Gif_follows_speed_and_freezes(GifEncoder encoder)
    {
        var result = await ExportAsync(await Numbered.Value, [new(S(2), S(4), 2, [new(S(3), S(1))])], gif: new(encoder, 0, 10, 64));
        Assert.Equal(2, result.Duration.TotalSeconds, 0.02);
        var luma = await LumaAsync(_temp.File("sortie.gif"));
        // Image 90 tenue une seconde : au moins 10 images identiques de suite à 10 i/s.
        var longest = 1;
        for (int i = 1, run = 1; i < luma.Length; i++) longest = Math.Max(longest, run = Math.Abs(luma[i] - luma[i - 1]) <= 1 ? run + 1 : 1);
        // gifski fond les images identiques en une seule, plus longue : la durée totale, elle, reste juste.
        if (encoder == GifEncoder.FFmpeg && luma.Length >= 20) Assert.InRange(longest, 10, 12);
    }

    [Fact]
    public void Excerpt_counts_montage_time()
    {
        // 30 s à la vitesse 2, avec 4 s de freeze : les 10 premières secondes du montage n'ont besoin que de 20 s de source au plus.
        var segment = new ClipSegment(S(0), S(30), 2, [new(S(4), S(4))]);
        Assert.Equal(S(19), segment.OutputDuration);
        var (kept, complete) = GifPlan.TakeExcerpt([segment]);
        Assert.False(complete);
        Assert.Equal(S(20), Assert.Single(kept).End);

        var part = new MediaPart("x.mkv", new(0, 60, 0, 1, 64, 64, 1, new(30, 1)), 0, [.. Enumerable.Range(0, 1800).Select(i => i / 30d)], 60, true);
        var cuts = GifPlan.Limit([ExportPlan.Cut(kept[0], part, new(30, 1)), ExportPlan.Cut(new(S(40), S(41)), part, new(30, 1))]);
        Assert.Equal(300, Assert.Single(cuts).Frames);
    }

    [Fact]
    public void Only_a_continuing_sound_downloads_more()
    {
        var segment = new ClipSegment(S(10), S(12), 2, [new(S(11), S(3))]);
        Assert.Equal(segment, ExportPlan.Reach(segment, FreezeSound.Silence, S(60)));
        Assert.Equal(S(18), ExportPlan.Reach(segment, FreezeSound.Continue, S(60)).End);
        Assert.Equal(S(15), ExportPlan.Reach(segment, FreezeSound.Continue, S(15)).End);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0.05, 1)]
    [InlineData(9, 1)]
    [InlineData(double.NaN, 1)]
    [InlineData(1, 0)]
    [InlineData(1, -1)]
    public void Refuses_impossible_timing(double speed, double hold) =>
        Assert.Throws<ClipException>(() => ExportPlan.Validate([new ClipSegment(S(1), S(2), speed, [new(S(1.5), S(hold))])]));
}