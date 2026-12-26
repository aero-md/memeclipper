using System.Collections.Concurrent;
using MemeClip.Core.Media;
using MemeClip.Core.Processes;
using MemeClip.Core.Sources;
using MemeClip.Core.Tools;

namespace MemeClip.Core;

public sealed class ClipEngine : IClipEngine
{
    private const long PreviewCacheBytes = 4L << 30;
    private const string TemporaryPrefix = ".memeclip-";
    private const double DownloadShare = 0.5;
    private const double EncodeShare = 0.97;
    private static readonly TimeSpan RemoteThreshold = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan WholeFallbackLimit = TimeSpan.FromMinutes(30);

    private readonly IToolLocator? _tools;
    private readonly string _cacheFolder;
    private readonly long _previewCacheBytes;
    private readonly ShortLinkResolver _shortLinks;
    private readonly PreviewCache _previews;
    private readonly Func<ToolPaths, CookieSource, IDownloader> _createDownloader;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _preparing = new();
    private volatile CookieSource _cookies = CookieSource.None;

    public ClipEngine(IToolchain toolchain) : this(toolchain, AppFolders.Cache) { }

    internal ClipEngine(IToolchain toolchain, string cacheFolder, Func<ToolPaths, CookieSource, IDownloader>? createDownloader = null,
        long previewCacheBytes = PreviewCacheBytes, ShortLinkResolver? shortLinks = null)
    {
        _tools = toolchain as IToolLocator;
        _cacheFolder = cacheFolder;
        _previewCacheBytes = previewCacheBytes;
        _shortLinks = shortLinks ?? ShortLinkResolver.Default;
        _previews = new(Path.Combine(cacheFolder, "previews"), previewCacheBytes);
        _createDownloader = createDownloader ?? ((tools, cookies) => new Downloader(tools, cookies, cacheFolder));
    }

    public CookieSource Cookies
    {
        get => _cookies;
        set => _cookies = value ?? CookieSource.None;
    }

    private Task<ToolPaths> LocateAsync(CancellationToken ct) =>
        _tools?.LocateAsync(ct) ?? throw new ClipException(ClipError.ToolsMissing);

    private WorkFolder CreateWorkFolder() => WorkFolder.Create(Path.Combine(_cacheFolder, "work"));

    public Task<IReadOnlyList<SourceVideo>> ResolveAsync(string url, CancellationToken ct) => Failures.GuardAsync(async () =>
    {
        var link = LinkParser.Parse(url);
        if (link.IsShort) link = await _shortLinks.ResolveAsync(link, ct).ConfigureAwait(false);
        var downloader = _createDownloader(await LocateAsync(ct).ConfigureAwait(false), Cookies);
        await using var folder = CreateWorkFolder();
        return await downloader.ReadAsync(link, folder, ct).ConfigureAwait(false);
    }, ct);

    public Task<PreviewMedia> PreparePreviewAsync(SourceVideo source, IProgress<WorkProgress>? progress, CancellationToken ct,
        bool allowRemote = true) => Failures.GuardAsync(async () =>
    {
        source = Checked(source);
        var reporter = new ProgressReporter(progress);
        var gate = _preparing.GetOrAdd(source.Id, _ => new(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_previews.Find(source.Id) is { } cached)
            {
                reporter.Report(WorkStage.Finalizing, 1);
                return cached;
            }
            var tools = await LocateAsync(ct).ConfigureAwait(false);
            await using var folder = CreateWorkFolder();
            var downloader = _createDownloader(tools, Cookies);
            var probe = new MediaProbe(tools.FFprobe);
            reporter.Report(WorkStage.Downloading, null);
            if (allowRemote && source.Duration > RemoteThreshold
                && await OpenRemoteAsync(source, downloader, probe, folder, ct).ConfigureAwait(false) is { } remote)
            {
                reporter.Report(WorkStage.Finalizing, 1);
                return remote;
            }
            var free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder.Path))!).AvailableFreeSpace;
            var file = await downloader
                .FetchPreviewAsync(source, PreviewBudget.ChooseHeight(source.Duration, _previewCacheBytes, free), folder, reporter.Slice(WorkStage.Downloading, 0, EncodeShare), ct).ConfigureAwait(false);
            reporter.Report(WorkStage.Finalizing, EncodeShare);
            var info = await probe.InspectAsync(file, ct).ConfigureAwait(false);
            if (!info.HasVideo) throw new ClipException(ClipError.NoVideo);
            ct.ThrowIfCancellationRequested();
            var media = _previews.Store(source.Id, file, info);
            reporter.Report(WorkStage.Finalizing, 1);
            return media;
        }
        finally { gate.Release(); }
    }, ct);

    private static async Task<PreviewMedia?> OpenRemoteAsync(SourceVideo source, IDownloader downloader, MediaProbe probe, WorkFolder folder, CancellationToken ct)
    {
        if (await downloader.FindRemoteAsync(source, folder, ct).ConfigureAwait(false) is not { } found) return null;
        var headers = found.Stream.Headers;
        var picture = probe.InspectRemoteAsync(found.VideoUrl, headers, source.Duration, ct);
        var sound = found.Stream.AudioUrl is { } audio ? probe.InspectRemoteAsync(audio, headers, source.Duration, ct) : picture;
        await Task.WhenAll(picture, sound).ConfigureAwait(false);
        if (await picture.ConfigureAwait(false) is not { HasVideo: true, Duration: > 0 } info || await sound.ConfigureAwait(false) is not { } track
            || found.Stream.AudioUrl is not null && !track.HasAudio) return null;
        return new(found.VideoUrl, TimeSpan.FromSeconds(info.Duration),
            (int)Math.Round(info.DisplayWidth), (int)Math.Round(info.DisplayHeight), track.HasAudio, found.Stream);
    }

    public Task<IGifPreview> OpenGifPreviewAsync(SourceVideo source, IReadOnlyList<ClipSegment> segments, IProgress<WorkProgress>? progress, CancellationToken ct) =>
        throw new ClipException(ClipError.Internal, "aperçu GIF : à écrire");

    public Task<ExportResult> ExportAsync(ExportRequest request, IProgress<WorkProgress>? progress, CancellationToken ct) => Failures.GuardAsync(async () =>
    {
        ExportPlan.Validate(request);
        request = request with { Source = Checked(request.Source), Segments = [.. request.Segments] };
        var reporter = new ProgressReporter(progress);
        var tools = await LocateAsync(ct).ConfigureAwait(false);
        // Réservé d'abord : inutile de télécharger si le dossier refuse l'écriture.
        var output = ReserveOutput(request.OutputPath);
        try
        {
            await using var folder = CreateWorkFolder();
            var probe = new MediaProbe(tools.FFprobe);
            reporter.Report(WorkStage.Downloading, null);
            var parts = await FetchAsync(request, _createDownloader(tools, Cookies), probe, folder,
                reporter.Slice(WorkStage.Downloading, 0, DownloadShare), ct).ConfigureAwait(false);

            reporter.Report(WorkStage.Encoding, DownloadShare);
            var rate = parts[0].Info.Rate;
            var cuts = request.Segments.Select(s => ExportPlan.Cut(s, PartFor(s, parts), rate)).ToList();
            await new ClipRenderer(tools.FFmpeg).RenderAsync(cuts, request, output, folder.Path,
                reporter.Slice(WorkStage.Encoding, DownloadShare, EncodeShare), ct).ConfigureAwait(false);

            reporter.Report(WorkStage.Finalizing, EncodeShare);
            var info = await probe.InspectAsync(output, ct).ConfigureAwait(false);
            var result = new ExportResult(request.OutputPath, new FileInfo(output).Length, TimeSpan.FromSeconds(info.Duration),
                info.StoredWidth, info.StoredHeight);
            await PublishAsync(output, request.OutputPath, ct).ConfigureAwait(false);
            reporter.Report(WorkStage.Finalizing, 1);
            return result;
        }
        finally
        {
            try { File.Delete(output); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }, ct);

    /// <summary>Le lien repasse par la liste blanche : SourceVideo est un record public, n'importe qui peut en fabriquer.</summary>
    private static SourceVideo Checked(SourceVideo source) => source with { Url = LinkParser.Parse(source.Url).Url };

    private static async Task<IReadOnlyList<MediaPart>> FetchAsync(ExportRequest request, IDownloader downloader, MediaProbe probe,
        WorkFolder folder, Action<double, string?> progress, CancellationToken ct)
    {
        var source = request.Source;
        var windows = ExportPlan.Windows(request.Segments, source.Duration);
        var height = ExportPlan.HeightToFetch(source, request.Frame, request.Quality);
        var sound = request.Volume > 0;

        if (!ExportPlan.PrefersWholeFile(windows, source.Duration))
        {
            for (var attempt = 0; ; attempt++)
            {
                ClipException failure;
                try
                {
                    var files = await downloader.FetchSectionsAsync(source, windows, height, sound,
                        preferHls: source.Platform == SourcePlatform.YouTube && attempt == 0, folder, progress, ct).ConfigureAwait(false);
                    var parts = await Task.WhenAll(files.Select(f => probe.InspectPartAsync(f, keepsSourceTime: true, ct))).ConfigureAwait(false);
                    var wrong = windows.Zip(parts).Where(p => !Covers(p.Second, p.First, request)).ToList();
                    if (wrong.Count == 0) return parts;
                    failure = new(ClipError.Network, string.Join('\n', wrong.Select(p =>
                        $"extrait {p.First.Start}-{p.First.End} reçu {ExportPlan.N(p.Second.FrameTimes[0])}-{ExportPlan.N(p.Second.End)}")));
                }
                // ffmpeg télécharge moins bien que yt-dlp (refus 403, coupures) : ça vaut un second essai puis le fichier entier.
                catch (ClipException e) when (e.Code is ClipError.Internal or ClipError.Network or ClipError.Unavailable) { failure = e; }
                if (attempt == 0) continue;
                if (source.Duration <= TimeSpan.Zero || source.Duration > WholeFallbackLimit) throw failure;
                break;
            }
        }
        var whole = await downloader.FetchWholeAsync(source, height, sound, folder, progress, ct).ConfigureAwait(false);
        return [await probe.InspectPartAsync(whole, keepsSourceTime: false, ct).ConfigureAwait(false)];
    }

    /// <summary>L'extrait contient-il vraiment, à la bonne heure, ce qu'on lui a demandé ?</summary>
    private static bool Covers(MediaPart part, FetchWindow window, ExportRequest request)
    {
        const double tolerance = 0.25;
        var wanted = request.Segments.Where(s => InWindow(s, window)).ToList();
        double first = wanted.Min(s => s.Start.TotalSeconds), last = wanted.Max(s => s.End.TotalSeconds);
        var startsInTime = part.FrameTimes[0] <= Math.Max(first, tolerance) && part.FrameTimes[0] >= window.Start - 60;
        var reachesEnd = part.End >= last - tolerance
                         || request.Source.Duration <= TimeSpan.Zero
                         || window.End is null && part.End >= request.Source.Duration.TotalSeconds - 1.5;
        return part.StartsOnKeyframe && startsInTime && reachesEnd;
    }

    private static bool InWindow(ClipSegment segment, FetchWindow window) =>
        segment.Start.TotalSeconds >= window.Start && (window.End is not { } end || segment.Start.TotalSeconds < end);

    /// <summary>Le dernier fichier qui commence avant le passage ; les fenêtres ne se chevauchent pas.</summary>
    private static MediaPart PartFor(ClipSegment segment, IReadOnlyList<MediaPart> parts) =>
        parts.LastOrDefault(p => p.FrameTimes[0] <= segment.Start.TotalSeconds && p.End > segment.Start.TotalSeconds) ?? parts[0];

    private static string ReserveOutput(string path)
    {
        try
        {
            if (File.Exists(path)) using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete)) { }
            // Même dossier que la destination : le déplacement final est alors instantané et atomique.
            var folder = Path.GetDirectoryName(path)!;
            PurgeAbandoned(folder);
            var temporary = Path.Combine(folder, $"{TemporaryPrefix}{Guid.NewGuid():N}.mp4");
            using (File.Create(temporary)) { }
            return temporary;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new ClipException(Failures.IsDiskFull(e) ? ClipError.DiskFull : ClipError.OutputNotWritable, e.Message, e);
        }
    }

    /// <summary>Restes d'un crash. Un jour de marge : une autre instance peut exporter au même endroit.</summary>
    private static void PurgeAbandoned(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, TemporaryPrefix + "*.mp4"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file)[TemporaryPrefix.Length..], "N", out _)
                || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(1)) continue;
            try { File.Delete(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static async Task PublishAsync(string temporary, string path, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                File.Move(temporary, path, overwrite: true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Un antivirus ou l'indexeur peut tenir le fichier un instant.
                if (attempt == 5) throw new ClipException(ClipError.OutputNotWritable, e.Message, e);
                await Task.Delay(300, ct).ConfigureAwait(false);
            }
        }
    }
}
