using MemeClipper.Core;

namespace MemeClipper.App.Fake;

/// <summary>
/// Moteur factice : lit une vidéo locale et simule délais et progression. Le lien pilote le scénario :
/// un nom de ClipError fait échouer la lecture du lien (« https://x.com/LoginRequired »), « preview-DiskFull »
/// l'aperçu, « export-DiskFull » l'export, « gif-Network » l'ouverture du rendu GIF, « rendu-Internal » un rendu sur trois, « multi » donne trois vidéos, « muet » une vidéo sans son,
/// « perime » une vidéo indisponible tant que yt-dlp n'est pas mis à jour, « petit » une source en 480p, « casse » un aperçu illisible.
/// Avec --remote : « flux » lit la vidéo sur ce serveur, « flux-separe » avec le son à part, « flux-mort » une adresse
/// introuvable, « flux-expire » un flux périmé au bout de 40 s.
/// </summary>
public sealed class FakeClipEngine(FakeOptions options, FakeToolchain tools) : IClipEngine
{
    private MediaProbe.Info? _info;

    public CookieSource Cookies { get; set; } = CookieSource.None;

    public async Task<IReadOnlyList<SourceVideo>> ResolveAsync(string url, CancellationToken ct)
    {
        await Task.Delay(options.Fast ? 100 : 1500, ct);
        // Une connexion choisie débloque le scénario, comme dans la vraie vie.
        if (Failure(url, "") is { } error && !(error.Code == ClipError.LoginRequired && Cookies.Kind != CookieSourceKind.None))
            throw error;
        if (url.EndsWith("/perime") && !tools.Updated) throw new ClipException(ClipError.Unavailable, "[faux moteur] ERROR: Video unavailable");
        if (!Uri.TryCreate(url, UriKind.Absolute, out _)) throw new ClipException(ClipError.UnsupportedUrl);

        var info = await ProbeAsync(ct);
        var small = url.Contains("petit");
        var count = url.Contains("multi") ? 3 : 1;
        var shown = small ? (Width: 854, Height: 480) : (info.Width, info.Height);
        return [.. Enumerable.Range(1, count).Select(i => new SourceVideo(
            $"fake-{url.GetHashCode():x}-{i}", url.Contains("twitch") ? SourcePlatform.Twitch : url.Contains("tiktok") ? SourcePlatform.TikTok : SourcePlatform.YouTube, url, count > 1 ? i : null,
            count > 1 ? $"Story {i} : ce qui s'est passé hier" : "Le meilleur moment du live : \"QUOI ?!\" (réaction)",
            "Une chaîne", info.Duration, shown.Width, shown.Height, info.HasAudio && !url.Contains("muet"),
            File.Exists($"{options.VideoPath}.{i}.jpg") ? new Uri($"{options.VideoPath}.{i}.jpg").AbsoluteUri : null,
            small ? [480, 360] : [1080, 720, 480, 360]))];
    }

    public async Task<PreviewMedia> PreparePreviewAsync(SourceVideo source, IProgress<WorkProgress>? progress, CancellationToken ct, bool allowRemote = true)
    {
        if (allowRemote && options.RemoteServer is { } server && source.Url.Contains("flux"))
        {
            await Task.Delay(options.Fast ? 300 : 2000, ct);
            var media = await ProbeAsync(ct);
            var split = source.Url.Contains("separe");
            return new($"{server}/{(source.Url.Contains("mort") ? "absent" : split ? "video" : "tout")}?sig=SECRET", media.Duration, media.Width, media.Height, source.HasAudio,
                new(split ? $"{server}/audio?sig=SECRET" : null,
                    new Dictionary<string, string> { ["User-Agent"] = "Faux/1.0 (a, b)", ["X-Liste"] = "un,deux, trois" },
                    source.Url.Contains("expire") ? DateTimeOffset.UtcNow.AddSeconds(40) : null));
        }
        await RunAsync(WorkStage.Downloading, 0, 1, 25, progress, ct, i => $"{i * 1.6:0} Mo / 40 Mo", Failure(source.Url, "preview-"));
        var info = await ProbeAsync(ct);
        return new(source.Url.Contains("casse") ? options.VideoPath + ".absent" : options.VideoPath!,
            info.Duration, info.Width, info.Height, source.HasAudio);
    }

    public async Task<IGifPreview> OpenGifPreviewAsync(SourceVideo source, IReadOnlyList<ClipSegment> segments, IProgress<WorkProgress>? progress, CancellationToken ct)
    {
        await RunAsync(WorkStage.Downloading, 0, 1, 15, progress, ct, i => $"{i * 2} Mo / 30 Mo", Failure(source.Url, "gif-"));
        return new FakeGifPreview(options.VideoPath!, segments, TotalOf(source, segments), options, Failure(source.Url, "rendu-"));
    }

    private static TimeSpan TotalOf(SourceVideo source, IReadOnlyList<ClipSegment> segments) =>
        segments.Count == 0 ? source.Duration : segments.Aggregate(TimeSpan.Zero, (sum, s) => sum + s.OutputDuration);

    public async Task<ExportResult> ExportAsync(ExportRequest request, IProgress<WorkProgress>? progress, CancellationToken ct)
    {
        var part = request.OutputPath + ".part";
        try
        {
            await File.WriteAllBytesAsync(part, [], ct);
            await RunAsync(WorkStage.Downloading, 0, 0.4, 15, progress, ct, i => $"{i * 5} Mo / 75 Mo", null);
            await RunAsync(WorkStage.Encoding, 0.4, 0.95, 25, progress, ct, _ => null, Failure(request.Source.Url, "export-"));
            progress?.Report(new(WorkStage.Finalizing, 0.97));
            await Task.Delay(300, ct);
            File.Copy(options.VideoPath!, part, overwrite: true);
            File.Move(part, request.OutputPath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ClipException(ClipError.OutputNotWritable, e.Message, e);
        }
        finally { File.Delete(part); }

        return new(request.OutputPath, new FileInfo(request.OutputPath).Length, TotalOf(request.Source, request.Segments), request.Source.Width, request.Source.Height);
    }

    private async Task RunAsync(WorkStage stage, double from, double to, int steps, IProgress<WorkProgress>? progress,
        CancellationToken ct, Func<int, string?> detail, ClipException? failure)
    {
        progress?.Report(new(stage, from == 0 ? null : from));
        await Task.Delay(options.Fast ? 20 : 500, ct);
        for (var i = 1; i <= steps; i++)
        {
            await Task.Delay(options.Fast ? 5 : 120, ct);
            progress?.Report(new(stage, from + (to - from) * i / steps, detail(i)));
            if (failure is not null && i == steps / 2) throw failure;
        }
    }

    private async Task<MediaProbe.Info> ProbeAsync(CancellationToken ct)
    {
        if (options.VideoPath is null) throw new ClipException(ClipError.NoVideo, "Donne une vidéo : --fake chemin\\video.mp4");
        return _info ??= await Task.Run(() => MediaProbe.Read(options.VideoPath), ct)
            ?? throw new ClipException(ClipError.NoVideo, $"Vidéo de test illisible : {options.VideoPath}");
    }

    private static ClipException? Failure(string url, string prefix)
    {
        foreach (var code in Enum.GetValues<ClipError>())
            if (url.EndsWith("/" + prefix + code, StringComparison.OrdinalIgnoreCase))
                return new(code, $"[faux moteur] ERROR: scénario {prefix}{code}\nTraceback (most recent call last):\n  File \"fake.py\", line 1, in extract\n    raise ExtractorError('{code}')");
        return null;
    }
}
