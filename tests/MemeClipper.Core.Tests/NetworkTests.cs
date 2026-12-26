using MemeClipper.Core.Media;

namespace MemeClipper.Core.Tests;

/// <summary>Vraies plateformes, sans cookies. À lancer à la main : dotnet test --filter Category=Network.</summary>
[Trait("Category", "Network")]
public class NetworkTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private ClipEngine Engine => field ??= new(Tools.Toolchain, _temp.File("cache"));

    public void Dispose() => _temp.Dispose();

    private static ClipSegment Segment(double start, double end) => new(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end));

    private void AssertClean() => Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_temp.File("cache"), "work")));

    [Fact]
    public async Task YouTube_preview()
    {
        var source = Assert.Single(await Engine.ResolveAsync("https://www.youtube.com/watch?v=jNQXAC9IVRw&list=PLabc", default));
        Assert.Equal("Me at the zoo", source.Title);
        var recorder = new Recorder();
        var preview = await Engine.PreparePreviewAsync(source, recorder, default);
        Assert.Equal(".mp4", Path.GetExtension(preview.Path));
        Assert.Equal(19, preview.Duration.TotalSeconds, 0.5);
        Assert.Equal((320, 240, true), (preview.Width, preview.Height, preview.HasAudio));
        Assert.Contains(recorder.Reports, r => r.Stage == WorkStage.Downloading && r.Fraction > 0);
        AssertClean();
    }

    [Fact]
    public async Task YouTube_export_of_two_sections_matches_the_preview()
    {
        var source = Assert.Single(await Engine.ResolveAsync("https://youtu.be/aqz-KE-bpKQ", default));
        Assert.Contains(720, source.AvailableHeights);
        var output = _temp.File("clip.mp4");
        var recorder = new Recorder();
        var preparing = Engine.PreparePreviewAsync(source, null, default);
        var result = await Engine.ExportAsync(new(source, [Segment(200.4, 203.4), Segment(100.5, 102.5)], OutputQuality.P480,
            new(OutputAspect.Original, FitMode.Crop), 1, output), recorder, default);
        Assert.Equal((854, 480), (result.Width, result.Height));
        Assert.Equal(5, result.Duration.TotalSeconds, 0.1);
        // Un repli sur le fichier entier donnerait le bon résultat en cachant une panne des extraits.
        Assert.Contains(recorder.Reports, r => r.Detail == "2/2");

        // Même instant, même image : l'aperçu et l'export partagent l'origine des temps.
        var preview = await preparing;
        Assert.True(await SimilarityAsync(preview.Path, 200.4, output, 0) > 0.85);
        Assert.True(await SimilarityAsync(preview.Path, 100.5, output, 3) > 0.85);
        AssertClean();
    }

    private async Task<double> SimilarityAsync(string left, double leftStart, string right, double rightStart)
    {
        var stats = _temp.File("ssim.txt");
        await Tools.FFmpegAsync("-ss", ExportPlan.N(leftStart), "-t", "1.5", "-i", left, "-ss", ExportPlan.N(rightStart), "-t", "1.5", "-i", right, "-lavfi",
            $"[0:v]scale=320:180,fps=30[a];[1:v]scale=320:180,fps=30[b];[a][b]ssim=stats_file='{stats.Replace('\\', '/').Replace(":", "\\:")}'", "-f", "null", "-");
        return (await File.ReadAllLinesAsync(stats)).Average(l =>
            double.Parse(l.Split("All:")[1].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task X_preview_and_export()
    {
        var source = Assert.Single(await Engine.ResolveAsync("https://x.com/SpaceX/status/1845442658397049011", default));
        Assert.Equal((SourcePlatform.Twitter, 1920, 1080), (source.Platform, source.Width, source.Height));
        var preview = await Engine.PreparePreviewAsync(source, null, default);
        Assert.Equal(source.Duration.TotalSeconds, preview.Duration.TotalSeconds, 0.5);
        var recorder = new Recorder();
        var result = await Engine.ExportAsync(new(source, [Segment(10, 11.5), Segment(40, 41)], OutputQuality.P720,
            new(OutputAspect.Square1x1, FitMode.Crop), 1.5, _temp.File("x.mp4")), recorder, default);
        Assert.Equal((720, 720), (result.Width, result.Height));
        Assert.Equal(2.5, result.Duration.TotalSeconds, 0.1);
        Assert.Contains(recorder.Reports, r => r.Detail == "2/2");
        AssertClean();
    }

    [Fact]
    public async Task X_post_with_several_videos()
    {
        var sources = await Engine.ResolveAsync("https://twitter.com/UltimaShadowX/status/1577719286659006464", default);
        Assert.True(sources.Count > 1);
        Assert.Equal(sources.Count, sources.Select(s => s.Id).Distinct().Count());
        var last = sources[^1];
        var preview = await Engine.PreparePreviewAsync(last, null, default);
        // La bonne vidéo du post, pas la première venue.
        Assert.Equal(last.Duration.TotalSeconds, preview.Duration.TotalSeconds, 0.3);
        AssertClean();
    }

    [Fact]
    public async Task Whole_short_video()
    {
        var source = Assert.Single(await Engine.ResolveAsync("https://www.youtube.com/watch?v=jNQXAC9IVRw", default));
        var output = _temp.File("whole.mp4");
        var result = await Engine.ExportAsync(new(source, [], OutputQuality.Source, new(OutputAspect.Original, FitMode.Crop), 1, output), null, default);
        Assert.Equal(19, result.Duration.TotalSeconds, 0.3);
        Assert.Equal((320, 240), (result.Width, result.Height));
        Assert.True((await new MediaProbe((await Tools.LocateAsync()).FFprobe).InspectAsync(output, default)).HasAudio);
        AssertClean();
    }

    [Fact]
    public async Task YouTube_gif_is_the_same_in_preview_and_export()
    {
        var source = Assert.Single(await Engine.ResolveAsync("https://youtu.be/aqz-KE-bpKQ", default));
        ClipSegment[] segments = [Segment(200.4, 202.4), Segment(100.5, 101.5)];
        var (settings, frame) = (new GifSettings(GifEncoder.Gifski, 40, 15, 320), new FrameSettings(OutputAspect.Original, FitMode.Crop));
        await using var preview = await Engine.OpenGifPreviewAsync(source, segments, null, default);
        var shown = await preview.RenderAsync(settings, frame, CaptionBands.None, default);
        var output = _temp.File("clip.gif");
        var result = await Engine.ExportAsync(new(source, segments, OutputQuality.Source, frame, 1, output, null, settings), null, default);
        Assert.Equal((320, 180), (result.Width, result.Height));
        Assert.Equal(3, result.Duration.TotalSeconds, 0.04);
        Assert.Equal(await File.ReadAllBytesAsync(shown.Path), await File.ReadAllBytesAsync(output));
    }

    /// <summary>7 h 28 demandées en entier : ça démarre vraiment, avec un total crédible, et ça s'arrête proprement.</summary>
    [Fact]
    public async Task Whole_long_video_starts_and_stops_clean()
    {
        var source = Assert.Single(await Engine.ResolveAsync("https://www.twitch.tv/videos/2967420678", default));
        using var cancel = new CancellationTokenSource();
        var recorder = new Recorder { OnReport = r => { if (r.Detail is { } d && !d.StartsWith("0 Mo", StringComparison.Ordinal)) cancel.Cancel(); } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Engine.ExportAsync(new(source, [], OutputQuality.P480,
            new(OutputAspect.Original, FitMode.Crop), 1, _temp.File("long.mp4")), recorder, cancel.Token));
        Assert.Contains(recorder.Reports, r => r is { Stage: WorkStage.Downloading, Fraction: < 0.05, Detail: not null });
        AssertClean();
        Assert.Empty(Directory.GetFiles(_temp.Path));
    }

    [Theory]
    [InlineData("https://www.instagram.com/stories/instagram/", ClipError.LoginRequired)]
    [InlineData("https://www.youtube.com/watch?v=AAAAAAAAAAA", ClipError.Unavailable)]
    public async Task Real_errors(string url, ClipError expected) =>
        Assert.Equal(expected, (await Assert.ThrowsAsync<ClipException>(() => Engine.ResolveAsync(url, default))).Code);

    [Fact]
    public async Task Cancelling_a_real_download_leaves_nothing()
    {
        var source = Assert.Single(await Engine.ResolveAsync("https://youtu.be/aqz-KE-bpKQ", default));
        using var cancel = new CancellationTokenSource();
        var recorder = new Recorder { OnReport = r => { if (r.Detail is not null) cancel.Cancel(); } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Engine.ExportAsync(new(source, [Segment(100, 160)], OutputQuality.Source,
            new(OutputAspect.Original, FitMode.Crop), 1, _temp.File("annulé.mp4")), recorder, cancel.Token));
        AssertClean();
        Assert.Empty(Directory.GetFiles(_temp.Path));
    }
}

/// <summary>Installe vraiment les outils (280 Mo), dans un dossier temporaire et sans regarder le PATH.</summary>
[Trait("Category", "Network")]
public class InstallTests
{
    [Fact]
    public async Task Installs_everything_from_scratch_then_updates()
    {
        using var temp = new TempFolder();
        var toolchain = new Toolchain(temp.File("tools"), "");
        Assert.False(await toolchain.IsReadyAsync(default));
        var recorder = new Recorder();
        await toolchain.InstallAsync(recorder, default);
        Assert.True(await toolchain.IsReadyAsync(default));
        Assert.Equal(["deno.exe", "ffmpeg.exe", "ffprobe.exe", "yt-dlp.exe"],
            Directory.GetFiles(temp.File("tools"), "*", SearchOption.AllDirectories).Select(Path.GetFileName).Order());
        Assert.Equal(1, recorder.Reports[^1].Fraction);

        var own = temp.File(@"tools\yt-dlp.exe");
        var written = File.GetLastWriteTimeUtc(own);
        await toolchain.UpdateDownloaderAsync(null, default);
        Assert.Equal(written, File.GetLastWriteTimeUtc(own));
        // Une copie périmée est remplacée.
        await File.AppendAllTextAsync(own, "x");
        await toolchain.UpdateDownloaderAsync(null, default);
        Assert.True(await toolchain.IsReadyAsync(default));
    }
}
