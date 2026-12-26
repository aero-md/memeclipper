using System.Diagnostics;
using System.Runtime.InteropServices;
using MemeClipper.Core.Media;
using Xunit.Abstractions;

namespace MemeClipper.Core.Tests;

/// <summary>Vidéos de plusieurs heures et TikTok, en vrai. Seuls quelques extraits sont téléchargés.</summary>
[Trait("Category", "Network")]
public class LongVideoTests(ITestOutputHelper log) : IDisposable
{
    private readonly TempFolder _temp = new();
    private ClipEngine Engine => field ??= new(Tools.Toolchain, _temp.File("cache"));

    public void Dispose() => _temp.Dispose();

    private static ClipSegment Segment(double start, double length) => new(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(start + length));

    [Theory]
    [InlineData("https://www.twitch.tv/videos/2967420678?t=1h", 26918, 26890)]
    [InlineData("https://youtu.be/F8E3II0CYGY", 13109, 12900)]
    public async Task Start_middle_and_end_of_a_long_video(string url, double duration, double late)
    {
        var watch = Stopwatch.StartNew();
        var source = Assert.Single(await Engine.ResolveAsync(url, default));
        log.WriteLine($"résolution {watch.Elapsed.TotalSeconds:0.0} s");

        watch.Restart();
        var preview = await Engine.PreparePreviewAsync(source, null, default);
        log.WriteLine($"aperçu distant {watch.Elapsed.TotalSeconds:0.0} s, {preview.Width}x{preview.Height}, son séparé : {preview.Remote?.AudioUrl is not null}, expire : {preview.Remote?.ExpiresAt}");
        Assert.NotNull(preview.Remote);
        Assert.Equal(duration, preview.Duration.TotalSeconds, 2.0);
        Assert.True(preview.HasAudio);

        const double length = 3;
        double[] starts = [120.4, Math.Floor(duration / 2) + 0.7, late + 0.2];
        var recorder = new Recorder();
        var output = _temp.File("clip.mp4");
        watch.Restart();
        var result = await Engine.ExportAsync(new(source, [.. starts.Select(s => Segment(s, length))], OutputQuality.P480,
            new(OutputAspect.Original, FitMode.Crop), 1, output), recorder, default);
        log.WriteLine($"export {watch.Elapsed.TotalSeconds:0.0} s, {result.Width}x{result.Height}, {result.SizeBytes / 1e6:0.0} Mo");
        Assert.Equal(starts.Length * length, result.Duration.TotalSeconds, 0.15);
        Assert.Contains(recorder.Reports, r => r.Detail == "3/3");

        foreach (var (start, index) in starts.Select((s, i) => (s, i)))
        {
            var (picture, sound) = await OffsetsAsync(preview, start, output, index * length);
            log.WriteLine($"à {start} s : image décalée de {picture} image(s), son de {sound * 1000:0} ms");
            // Le calage sur l'image affichée peut ajouter une image à chaque passage précédent, au son comme à l'image.
            Assert.InRange(picture, -1, 1 + index);
            Assert.InRange(sound, -0.01, (1 + index) / 30d + 0.01);
            Assert.InRange(sound - picture / 30d, -0.04, 0.04);
        }
    }

    [Fact]
    public async Task Forced_local_copy_starts_small_and_stops_clean()
    {
        var source = Assert.Single(await Engine.ResolveAsync("https://www.twitch.tv/videos/2967420678", default));
        using var cancel = new CancellationTokenSource();
        var recorder = new Recorder { OnReport = r => { if (r.Fraction > 0.004) cancel.Cancel(); } };
        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Engine.PreparePreviewAsync(source, recorder, cancel.Token, allowRemote: false));
        log.WriteLine($"{recorder.Reports[^1].Detail} après {watch.Elapsed.TotalSeconds:0.0} s");
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_temp.File("cache"), "work")));
    }

    /// <summary>Décalage de l'export par rapport au flux d'aperçu, lu comme le fera le lecteur (temps relatif au début du flux).</summary>
    private async Task<(int Frames, double Seconds)> OffsetsAsync(PreviewMedia preview, double start, string output, double at)
    {
        string[] headers = ["-headers", string.Concat(preview.Remote!.Headers.Select(h => $"{h.Key}: {h.Value}\r\n"))];
        string[] remote = [.. headers, "-ss", ExportPlan.N(start), "-t", "2.5", "-i"], local = ["-ss", ExportPlan.N(at), "-t", "2.5", "-i"];
        string[] picture = ["-an", "-vf", "fps=30,scale=160:90", "-pix_fmt", "gray", "-f", "rawvideo"];
        string[] sound = ["-vn", "-ac", "1", "-ar", "8000", "-f", "f32le"];
        string a = _temp.File("a.raw"), b = _temp.File("b.raw"), c = _temp.File("c.raw"), d = _temp.File("d.raw");
        await Task.WhenAll(
            Tools.FFmpegAsync([.. remote, preview.Path, .. picture, a]), Tools.FFmpegAsync([.. local, output, .. picture, b]),
            Tools.FFmpegAsync([.. remote, preview.Remote.AudioUrl ?? preview.Path, .. sound, c]), Tools.FFmpegAsync([.. local, output, .. sound, d]));

        const int frame = 160 * 90;
        byte[] left = await File.ReadAllBytesAsync(a), right = await File.ReadAllBytesAsync(b);
        double Difference(int lag)
        {
            double sum = 0;
            for (var f = 10; f < 60; f++)
                for (var p = 0; p < frame; p += 3)
                    sum += Math.Abs(left[f * frame + p] - right[(f + lag) * frame + p]);
            return sum;
        }
        // À égalité (image fixe), le plus petit décalage l'emporte.
        var frames = Enumerable.Range(-8, 17).OrderBy(l => Difference(l) * (1 + Math.Abs(l) * 1e-3)).First();

        float[] x = MemoryMarshal.Cast<byte, float>(await File.ReadAllBytesAsync(c)).ToArray(), y = MemoryMarshal.Cast<byte, float>(await File.ReadAllBytesAsync(d)).ToArray();
        Assert.Contains(x, v => Math.Abs(v) > 0.001); // un silence ne prouverait rien
        double Correlation(int lag)
        {
            double sum = 0;
            for (var i = 2000; i < 16000; i++) sum += x[i] * y[i + lag];
            return sum;
        }
        return (frames, Enumerable.Range(-1600, 3201).MaxBy(Correlation) / 8000d);
    }

    [Theory]
    [InlineData("https://www.tiktok.com/@patroxofficial/video/6742501081818877190", 540, 960)] // annoncé 576x1024 par TikTok
    [InlineData("https://www.tiktok.com/@tiktok/video/7106594312292453675", 1080, 1920)] // 1080p en H.265 seulement
    public async Task TikTok_preview_and_export(string url, int width, int height)
    {
        var watch = Stopwatch.StartNew();
        var source = Assert.Single(await Engine.ResolveAsync(url, default));
        var preview = await Engine.PreparePreviewAsync(source, null, default);
        log.WriteLine($"lien puis aperçu {watch.Elapsed.TotalSeconds:0.0} s");
        Assert.Null(preview.Remote);
        Assert.Equal(source.Duration.TotalSeconds, preview.Duration.TotalSeconds, 1.0);
        watch.Restart();
        var output = _temp.File("t.mp4");
        var result = await Engine.ExportAsync(new(source, [Segment(3.2, 1.5), Segment(15, 1)], OutputQuality.Source,
            new(OutputAspect.Original, FitMode.Crop), 1, output), null, default);
        log.WriteLine($"export {watch.Elapsed.TotalSeconds:0.0} s, {result.Width}x{result.Height}");
        Assert.Equal((width, height), (result.Width, result.Height));
        Assert.Equal(2.5, result.Duration.TotalSeconds, 0.1);
        var probe = await Processes.ProcessRunner.RunAsync(new((await Tools.LocateAsync()).FFprobe,
            ["-v", "error", "-select_streams", "v", "-show_entries", "stream=codec_name,pix_fmt", "-of", "csv=p=0", output]), default);
        Assert.Equal("h264,yuv420p", probe.Output.Trim());
    }

    [Fact]
    public async Task Short_link()
    {
        var source = Assert.Single(await Engine.ResolveAsync("https://vm.tiktok.com/ZMS6nWQFF", default));
        Assert.Equal("tiktok-7508455561915043103", source.Id);
    }

    [Theory]
    [InlineData("https://www.tiktok.com/@denidil6/video/7065799023130643713", ClipError.Unavailable)]
    [InlineData("https://vm.tiktok.com/ZMabcdefg/", ClipError.Unavailable)]
    [InlineData("https://www.twitch.tv/videos/1", ClipError.Unavailable)]
    public async Task Refusals(string url, ClipError expected) =>
        Assert.Equal(expected, (await Assert.ThrowsAsync<ClipException>(() => Engine.ResolveAsync(url, default))).Code);
}
