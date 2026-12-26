using System.Diagnostics;
using System.Globalization;
using MemeClipper.App.Gif;
using MemeClipper.Core;

namespace MemeClipper.App.Fake;

/// <summary>Aperçu GIF factice : un vrai GIF fait par le ffmpeg du PATH, bandes comprises, quel que soit l'encodeur demandé.</summary>
internal sealed class FakeGifPreview(string video, IReadOnlyList<ClipSegment> segments, TimeSpan total, FakeOptions options, ClipException? failure) : IGifPreview
{
    private readonly string _folder = Directory.CreateTempSubdirectory("MemeClipper-faux-gif-").FullName;
    private int _count;

    public TimeSpan ExcerptDuration { get; } = total < TimeSpan.FromSeconds(10) ? total : TimeSpan.FromSeconds(10);
    public TimeSpan TotalDuration => total;

    public async Task<GifPreviewResult> RenderAsync(GifSettings settings, FrameSettings frame, CaptionBands bands, CancellationToken ct)
    {
        // Une fois sur trois, pour voir l'erreur puis la reprise.
        if (failure is not null && Interlocked.Increment(ref _count) % 3 == 2) throw failure;
        var path = Path.Combine(_folder, $"{Guid.NewGuid():N}.gif");
        if (!options.Fast && settings.Encoder == GifEncoder.Gifski) await Task.Delay(1200, ct);
        await RunAsync(settings, frame, bands, path, ct);
        using var clip = await GifClip.OpenAsync(path, ct);
        var size = new FileInfo(path).Length;
        return new(path, size, (long)(size * (total / ExcerptDuration)), clip.Size.Width, clip.Size.Height, clip.Count / clip.Duration);
    }

    private async Task RunAsync(GifSettings settings, FrameSettings frame, CaptionBands bands, string path, CancellationToken ct)
    {
        string N(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        var info = await Task.Run(() => MediaProbe.Read(video), ct) ?? throw new ClipException(ClipError.NoVideo);
        var rect = FrameMath.VisibleRect(frame, info.Width, info.Height);
        var ratio = frame.Mode == FitMode.Stretch ? FrameMath.AspectRatio(frame.Aspect, info.Width, info.Height) : rect.Width / rect.Height;
        var (width, height) = (settings.Width / 2 * 2, (int)Math.Round(settings.Width / ratio / 2) * 2);

        var args = new List<string> { "-v", "error", "-y", "-i", video };
        var keep = segments.Count == 0 ? "1" : string.Join('+', segments.Select(s => $"between(t,{N(s.Start.TotalSeconds)},{N(s.End.TotalSeconds)})"));
        var graph = $"[0:v]select='{keep}',setpts=N/FRAME_RATE/TB,trim=duration=10,fps={settings.Fps},crop={N(rect.Width)}:{N(rect.Height)}:{N(rect.X)}:{N(rect.Y)},scale={width}:{height},setsar=1[image];";
        var stack = new List<string> { "[image]" };
        foreach (var (band, top) in new[] { (bands.Top, true), (bands.Bottom, false) })
        {
            if (band is null) continue;
            args.AddRange(["-i", band.ImagePath]);
            var name = top ? "[haut]" : "[bas]";
            graph += $"[{args.Count(a => a == "-i") - 1}:v]scale={width}:{Math.Max(2, (int)Math.Round(height * band.HeightRatio / 2) * 2)},setsar=1{name};";
            stack.Insert(top ? 0 : stack.Count, name);
        }
        graph += stack.Count > 1 ? $"{string.Concat(stack)}vstack=inputs={stack.Count}[v];" : "[image]null[v];";
        var colors = Math.Clamp(256 - (int)(settings.Compression * 2.4), 8, 256);
        var dither = settings.Encoder == GifEncoder.Gifski ? "sierra2_4a" : "bayer:bayer_scale=2";
        graph += $"[v]split[a][b];[a]palettegen=max_colors={colors}[p];[b][p]paletteuse=dither={dither}";
        args.AddRange(["-filter_complex", graph, "-loop", "0", path]);

        using var process = Process.Start(new ProcessStartInfo("ffmpeg", args) { CreateNoWindow = true, RedirectStandardError = true })!;
        try
        {
            var error = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            if (process.ExitCode != 0) throw new ClipException(ClipError.Internal, await error);
        }
        catch (OperationCanceledException)
        {
            process.Kill();
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Task.Delay(100);
        Directory.Delete(_folder, recursive: true);
    }
}
