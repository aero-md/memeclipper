using System.Collections.Concurrent;
using MemeClipper.Core.Media;
using MemeClipper.Core.Processes;
using MemeClipper.Core.Sources;
using MemeClipper.Core.Tools;

namespace MemeClipper.Core;

public sealed class ClipEngine : IClipEngine
{
    private const long PreviewCacheBytes = 4L << 30;
    private const string TemporaryPrefix = ".memeclip-";
    private const double DownloadShare = 0.5;
    private const double EncodeShare = 0.97;
    private static readonly TimeSpan RemoteThreshold = TimeSpan.FromMinutes(20);

    private readonly IToolLocator? _tools;
    private readonly string _cacheFolder;
    private readonly string _gifski;
    private readonly Func<string, long> _freeSpace;
    private readonly long _previewCacheBytes;
    private readonly ShortLinkResolver _shortLinks;
    private readonly PreviewCache _previews;
    private readonly Func<ToolPaths, CookieSource, IDownloader> _createDownloader;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _preparing = new();
    private volatile CookieSource _cookies = CookieSource.None;

    public ClipEngine(IToolchain toolchain) : this(toolchain, AppFolders.Cache) { }

    internal ClipEngine(IToolchain toolchain, string cacheFolder, Func<ToolPaths, CookieSource, IDownloader>? createDownloader = null,
        long previewCacheBytes = PreviewCacheBytes, ShortLinkResolver? shortLinks = null, string? gifski = null, Func<string, long>? freeSpace = null)
    {
        _tools = toolchain as IToolLocator;
        _cacheFolder = cacheFolder;
        _gifski = gifski ?? GifRenderer.DefaultGifski;
        _freeSpace = freeSpace ?? DiskGuard.FreeSpace;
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
            var free = _freeSpace(folder.Path);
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

    public Task<IGifPreview> OpenGifPreviewAsync(SourceVideo source, IReadOnlyList<ClipSegment> segments, IProgress<WorkProgress>? progress,
        CancellationToken ct) => Failures.GuardAsync<IGifPreview>(async () =>
    {
        ExportPlan.Validate(segments);
        source = Checked(source);
        var reporter = new ProgressReporter(progress);
        var tools = await LocateAsync(ct).ConfigureAwait(false);
        var (excerpt, complete) = segments.Count > 0 ? GifPlan.TakeExcerpt(segments)
            : source.Duration > TimeSpan.Zero && source.Duration <= GifPlan.Excerpt ? ([], true)
            : ([new(TimeSpan.Zero, GifPlan.Excerpt)], false);

        var folder = CreateWorkFolder();
        try
        {
            reporter.Report(WorkStage.Downloading, null);
            var cuts = await new SegmentFetcher(_createDownloader(tools, Cookies), new(tools.FFprobe), folder).FetchAsync(
                source, excerpt, GifPlan.PreviewHeight(source), sound: false, reporter.Slice(WorkStage.Downloading, 0, EncodeShare), ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var preview = new GifPreview(new(tools.FFmpeg, _gifski), complete ? cuts : GifPlan.Limit(cuts), folder, complete ? null : GifPlan.Total(source, segments), _freeSpace);
            reporter.Report(WorkStage.Finalizing, 1);
            return preview;
        }
        catch
        {
            await folder.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }, ct);

    public Task<ExportResult> ExportAsync(ExportRequest request, IProgress<WorkProgress>? progress, CancellationToken ct) => Failures.GuardAsync(async () =>
    {
        ExportPlan.Validate(request);
        request = request with { Source = Checked(request.Source), Segments = [.. request.Segments] };
        var reporter = new ProgressReporter(progress);
        var tools = await LocateAsync(ct).ConfigureAwait(false);
        var gifs = new GifRenderer(tools.FFmpeg, _gifski);
        if (request.Gif is { } wanted) gifs.CheckEncoder(wanted.Encoder);
        // Réservé d'abord : inutile de télécharger si le dossier refuse l'écriture.
        var output = ReserveOutput(request.OutputPath, request.Gif is null ? ".mp4" : ".gif");
        try
        {
            await using var folder = CreateWorkFolder();
            return await DiskGuard.RunAsync([folder.Path, Path.GetDirectoryName(output)!], _freeSpace,
                guard => ProduceAsync(request, tools, gifs, output, folder, reporter, guard), ct).ConfigureAwait(false);
        }
        finally
        {
            WorkFolder.TryDelete(output);
        }
    }, ct);

    private async Task<ExportResult> ProduceAsync(ExportRequest request, ToolPaths tools, GifRenderer gifs, string output, WorkFolder folder,
        ProgressReporter reporter, DiskGuard guard)
    {
        var ct = guard.Token;
        var bands = await BandImages.LoadAsync(request.Bands, folder.Path, ct).ConfigureAwait(false);
        var probe = new MediaProbe(tools.FFprobe);
        reporter.Report(WorkStage.Downloading, null);
        var cuts = await new SegmentFetcher(_createDownloader(tools, Cookies), probe, folder).FetchAsync(
            request.Source, request.Segments, HeightToFetch(request), sound: request.Gif is null && request.Volume > 0,
            reporter.Slice(WorkStage.Downloading, 0, DownloadShare), ct, request.Gif is null ? request.FreezeSound : FreezeSound.Silence).ConfigureAwait(false);

        reporter.Report(WorkStage.Encoding, DownloadShare);
        var slice = reporter.Slice(WorkStage.Encoding, DownloadShare, EncodeShare);
        void Encoding(double fraction)
        {
            guard.ExpectOutput(output, fraction);
            slice(fraction, null);
        }
        ExportResult result;
        if (request.Gif is { } gif)
        {
            var written = await gifs.RenderAsync(GifPictures.Create(cuts, request.Frame, gif, bands), gif, output, folder.Path, Encoding, ct).ConfigureAwait(false);
            reporter.Report(WorkStage.Finalizing, EncodeShare);
            result = new(request.OutputPath, written.Size, written.Duration, written.Width, written.Height);
        }
        else
        {
            await new ClipRenderer(tools.FFmpeg).RenderAsync(cuts, request, bands, output, folder.Path, Encoding, ct).ConfigureAwait(false);
            reporter.Report(WorkStage.Finalizing, EncodeShare);
            var info = await probe.InspectAsync(output, ct).ConfigureAwait(false);
            result = new(request.OutputPath, new FileInfo(output).Length, TimeSpan.FromSeconds(info.Duration), info.StoredWidth, info.StoredHeight);
        }
        await PublishAsync(output, request.OutputPath, ct).ConfigureAwait(false);
        reporter.Report(WorkStage.Finalizing, 1);
        return result;
    }

    private static int? HeightToFetch(ExportRequest request) => request.Gif is { } gif
        ? GifPlan.HeightToFetch(request.Source, request.Frame, gif.Width, GifPlan.FitsExcerpt(request.Source, request.Segments))
        : ExportPlan.HeightToFetch(request.Source, request.Frame, request.Quality);

    /// <summary>Le lien repasse par la liste blanche : SourceVideo est un record public, n'importe qui peut en fabriquer.</summary>
    private static SourceVideo Checked(SourceVideo source) => source with { Url = LinkParser.Parse(source.Url).Url };

    private static string ReserveOutput(string path, string extension)
    {
        try
        {
            if (File.Exists(path)) using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete)) { }
            // Même dossier que la destination : le déplacement final est alors instantané et atomique.
            var folder = Path.GetDirectoryName(path)!;
            PurgeAbandoned(folder);
            var temporary = Path.Combine(folder, $"{TemporaryPrefix}{Guid.NewGuid():N}{extension}");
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
        foreach (var file in Directory.EnumerateFiles(folder, TemporaryPrefix + "*"))
        {
            if (Path.GetExtension(file) is not (".mp4" or ".gif")
                || !Guid.TryParseExact(Path.GetFileNameWithoutExtension(file)[TemporaryPrefix.Length..], "N", out _)
                || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(1)) continue;
            WorkFolder.TryDelete(file);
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
