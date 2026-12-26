using System.Globalization;
using System.Text.RegularExpressions;
using MemeClipper.Core.Media;
using MemeClipper.Core.Processes;
using MemeClipper.Core.Tools;

namespace MemeClipper.Core.Sources;

/// <summary>Couture de test : les tests d'intégration servent des vidéos générées, sans réseau.</summary>
internal interface IDownloader
{
    Task<IReadOnlyList<SourceVideo>> ReadAsync(ParsedLink link, WorkFolder folder, CancellationToken ct);

    /// <summary>Flux lisible à distance, ou null si la plateforme n'en propose pas.</summary>
    Task<RemoteCandidate?> FindRemoteAsync(SourceVideo source, WorkFolder folder, CancellationToken ct);

    /// <summary>Copie légère. maxHeight descend sous 480 quand la vidéo est très longue.</summary>
    Task<string> FetchPreviewAsync(SourceVideo source, int maxHeight, WorkFolder folder, Action<double, string?> progress, CancellationToken ct);

    /// <summary>Vidéo entière, horodatée à partir de zéro.</summary>
    Task<string> FetchWholeAsync(SourceVideo source, int? height, bool sound, WorkFolder folder, Action<double, string?> progress, CancellationToken ct);

    /// <summary>Un fichier par fenêtre, dans l'ordre, qui garde les horodatages de la source.</summary>
    /// <param name="preferHls">YouTube refuse souvent ses adresses https à ffmpeg, jamais son HLS.</param>
    Task<IReadOnlyList<string>> FetchSectionsAsync(SourceVideo source, IReadOnlyList<FetchWindow> windows, int? height, bool sound, bool preferHls,
        WorkFolder folder, Action<double, string?> progress, CancellationToken ct);
}

internal sealed partial class Downloader(ToolPaths tools, CookieSource cookies, string cacheFolder) : IDownloader
{
    private const string ProgressMark = "@memeclip|";

    public async Task<IReadOnlyList<SourceVideo>> ReadAsync(ParsedLink link, WorkFolder folder, CancellationToken ct)
    {
        var result = await RunAsync(["-J", "-f", "bv*+ba/b/bv*/ba"], link.Url, folder, null, null, ct).ConfigureAwait(false);
        var json = result.Output.Split('\n').FirstOrDefault(l => l.StartsWith('{'));
        if (json is null) throw Failure(result, ClipError.NoVideo);
        try
        {
            // Un post mêlant photos et vidéos rend un code d'erreur et pourtant un JSON exploitable.
            return SourceReader.Read(json, link);
        }
        catch (ClipException e) when (e.Code == ClipError.NoVideo && result.ExitCode != 0)
        {
            throw Failure(result, ClipError.NoVideo);
        }
    }

    public async Task<RemoteCandidate?> FindRemoteAsync(SourceVideo source, WorkFolder folder, CancellationToken ct)
    {
        const string hls = "[protocol^=m3u8]";
        var format = source.Platform switch
        {
            SourcePlatform.YouTube => $"bv{hls}+ba{hls}/b{hls}",
            SourcePlatform.Twitch => $"b{hls}",
            SourcePlatform.Twitter => "b[protocol=https]",
            _ => null,
        };
        if (format is null) return null;
        var result = await RunAsync(["-J", "-f", format, "-S", "vcodec:h264,res:480,fps:30,lang", .. Selection(source)],
            source.Url, folder, null, null, ct).ConfigureAwait(false);
        if (result.Output.Split('\n').FirstOrDefault(l => l.StartsWith('{')) is { } json) return RemoteReader.Read(json);
        var failure = Failure(result);
        return failure.Code is ClipError.NoVideo or ClipError.Internal ? null : throw failure;
    }

    public Task<string> FetchPreviewAsync(SourceVideo source, int maxHeight, WorkFolder folder, Action<double, string?> progress, CancellationToken ct)
    {
        // X annonce le codec de ses flux HLS mais pas de ses MP4 directs, pourtant en H.264 et bien plus simples.
        var sort = source.Platform == SourcePlatform.Twitter
            ? string.Create(CultureInfo.InvariantCulture, $"proto:https,res:{maxHeight}")
            : string.Create(CultureInfo.InvariantCulture, $"vcodec:h264,res:{maxHeight},fps:30,+hdr,proto,lang,acodec:aac");
        return WholeAsync(source, ["-f", "bv*+ba/b/bv*", "-S", sort, "--merge-output-format", "mp4/mkv"], folder, progress, ct);
    }

    public Task<string> FetchWholeAsync(SourceVideo source, int? height, bool sound, WorkFolder folder,
        Action<double, string?> progress, CancellationToken ct) =>
        WholeAsync(source, [.. BestFormat(height, sound), "--merge-output-format", "mkv"], folder, progress, ct);

    /// <summary>YouTube refuse parfois (403) une adresse qu'il vient de donner, ou perd un fragment : on recommence, puis on passe par HLS.</summary>
    private async Task<string> WholeAsync(SourceVideo source, string[] options, WorkFolder folder, Action<double, string?> progress, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                // Le dernier -S donné est prioritaire sur les précédents.
                return await WholeOnceAsync(source, attempt < 2 ? options : [.. options, "-S", "proto:m3u8_native"], folder, progress, ct).ConfigureAwait(false);
            }
            catch (ClipException e) when (attempt < 2 && Failures.IsWorthRetrying(e)) { }
        }
    }

    private async Task<string> WholeOnceAsync(SourceVideo source, string[] options, WorkFolder folder, Action<double, string?> progress, CancellationToken ct)
    {
        var name = "whole" + Guid.NewGuid().ToString("N")[..8];
        var result = await DiskGuard.RunAsync([folder.Path], DiskGuard.FreeSpace, guard => RunAsync(
            // Sans « abort », yt-dlp saute les fragments introuvables et rend une vidéo trouée sans rien dire.
            [.. options, "--concurrent-fragments", "8", "--abort-on-unavailable-fragments", "--newline", "--progress", "--progress-template",
             $"download:{ProgressMark}%(progress.downloaded_bytes)s|%(progress.total_bytes,progress.total_bytes_estimate)s|%(info.vcodec)s|%(info.acodec)s|%(info.protocol)s",
             .. Selection(source), "-o", name + ".%(ext)s"],
            source.Url, folder, line =>
            {
                ReportBytes(line, progress);
                if (BytesToCome(line) is { } bytes) guard.Expect(folder.Path, bytes);
            }, null, guard.Token), ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            // L'essai suivant repart de zéro : deux moitiés de longue vidéo ne doivent pas s'empiler sur le disque.
            foreach (var rest in Directory.EnumerateFiles(folder.Path, name + ".*").ToList()) WorkFolder.TryDelete(rest);
            throw Failure(result);
        }
        return FindFile(folder, name) ?? throw Failure(result, ClipError.Unavailable);
    }

    public async Task<IReadOnlyList<string>> FetchSectionsAsync(SourceVideo source, IReadOnlyList<FetchWindow> windows, int? height, bool sound, bool preferHls,
        WorkFolder folder, Action<double, string?> progress, CancellationToken ct)
    {
        var name = "part" + Guid.NewGuid().ToString("N")[..8] + "-";
        // -copyts garde l'heure de la source : c'est ce qui rend la coupe vérifiable. Matroska la conserve telle quelle.
        List<string> options =
        [
            .. BestFormat(height, sound, preferHls), "--merge-output-format", "mkv", "--fixup", "never",
            "--downloader-args", "ffmpeg_i:-rw_timeout 30000000",
            "--downloader-args", "ffmpeg_o:-copyts -start_at_zero -f matroska",
            .. Selection(source), "-o", name + "%(section_start)d.%(ext)s",
        ];
        foreach (var window in windows)
            options.AddRange(["--download-sections", string.Create(CultureInfo.InvariantCulture, $"*{window.Start}-{window.End?.ToString(CultureInfo.InvariantCulture) ?? "inf"}")]);

        var current = -1;
        var result = await RunAsync(options, source.Url, folder,
            line =>
            {
                if (line.StartsWith("[download] Destination:", StringComparison.Ordinal)) Interlocked.Increment(ref current);
            },
            line =>
            {
                if (EncoderTime().Match(line) is { Success: true } time)
                {
                    var index = Math.Clamp(Volatile.Read(ref current), 0, windows.Count - 1);
                    var window = windows[index];
                    var length = Math.Max(1, (window.End ?? source.Duration.TotalSeconds) - window.Start);
                    var done = TimeSpan.TryParse(time.Groups[1].ValueSpan, CultureInfo.InvariantCulture, out var t) ? t.TotalSeconds : 0;
                    progress((index + Math.Clamp(done / length, 0, 1)) / windows.Count, $"{index + 1}/{windows.Count}");
                    return true;
                }
                return line.Contains("Opening '", StringComparison.Ordinal);
            }, ct).ConfigureAwait(false);
        if (result.ExitCode != 0) throw Failure(result);
        return [.. windows.Select(w => FindFile(folder, name + w.Start.ToString(CultureInfo.InvariantCulture)) ?? throw Failure(result))];
    }

    private static string[] BestFormat(int? height, bool sound, bool preferHls = false)
    {
        var limit = height is { } h ? string.Create(CultureInfo.InvariantCulture, $"[height<={h}]") : "";
        var format = sound
            ? $"bv*{limit}+ba/b{limit}/bv*{limit}/bv*+ba/b/bv*"
            : $"bv{limit}/bv*{limit}/bv/bv*/b";
        return ["-f", format, "-S", preferHls ? "res,+hdr,fps,proto:m3u8_native,lang,channels:2" : "res,+hdr,fps,proto,lang,channels:2"];
    }

    private static string[] Selection(SourceVideo source)
    {
        if (SourceReader.StoryEntryId(source) is { } story) return ["--match-filters", $"id='{story}'"];
        return source.PlaylistIndex is { } index ? ["--playlist-items", index.ToString(CultureInfo.InvariantCulture)] : [];
    }

    private async Task<ProcessResult> RunAsync(IEnumerable<string> options, string url, WorkFolder folder,
        Action<string>? onOutput, Func<string, bool>? onError, CancellationToken ct)
    {
        using var access = CookieArguments.Create(cookies, folder.Path);
        List<string> arguments =
        [
            "--ignore-config", "--no-plugin-dirs", "--no-update", "--encoding", "utf-8", "--color", "never",
            "--no-playlist", "--use-extractors", "youtube.*,twitter.*,instagram.*,tiktok,twitch:vod",
            "--ffmpeg-location", Path.GetDirectoryName(tools.FFmpeg)!, "--js-runtimes", "deno:" + tools.Deno,
            "--cache-dir", Path.Combine(cacheFolder, "yt-dlp"),
            "--socket-timeout", "20", "--retries", "3", "--extractor-retries", "2",
            .. access.Arguments, .. options, "--", url,
        ];
        return await ProcessRunner.RunAsync(new(tools.YtDlp, arguments)
        {
            WorkingDirectory = folder.Path,
            Environment = new Dictionary<string, string>
            {
                ["TEMP"] = folder.TempPath,
                ["TMP"] = folder.TempPath,
                ["DENO_DIR"] = Path.Combine(cacheFolder, "deno"),
                ["DENO_NO_UPDATE_CHECK"] = "1",
            },
            OnOutputLine = onOutput,
            OnErrorLine = onError,
        }, ct).ConfigureAwait(false);
    }

    private ClipException Failure(ProcessResult result, ClipError fallback = ClipError.Internal)
    {
        var failure = Failures.FromDownloader(result.ErrorTail, cookies.Kind != CookieSourceKind.None);
        return failure.Code == ClipError.Internal ? new(fallback, failure.Details) : failure;
    }

    private static string? FindFile(WorkFolder folder, string stem) =>
        Directory.EnumerateFiles(folder.Path, stem + ".*").FirstOrDefault(f => Path.GetFileNameWithoutExtension(f) == stem
                                                                              && Path.GetExtension(f) is not (".part" or ".ytdl"));

    private static (double Done, double Total, string Video, string Audio, string Protocol)? ReadBytes(string line) =>
        line.StartsWith(ProgressMark, StringComparison.Ordinal)
        && line[ProgressMark.Length..].Split('|') is [var a, var b, var video, var audio, var protocol]
        && double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var done)
        && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var total) && total > 0
            ? (done, total, video, audio, protocol) : null;

    internal static void ReportBytes(string line, Action<double, string?> progress)
    {
        if (ReadBytes(line) is not var (done, total, video, audio, _)) return;
        // Image et son arrivent l'un après l'autre, et l'image pèse presque tout.
        var (from, to) = video == "none" ? (0.85, 1.0) : audio == "none" ? (0.0, 0.85) : (0.0, 1.0);
        progress(from + Math.Clamp(done / total, 0, 1) * (to - from),
            string.Create(CultureInfo.InvariantCulture, $"{done / 1e6:0} Mo / {total / 1e6:0} Mo"));
    }

    /// <summary>
    /// Ce que ce téléchargement va encore écrire, ou null s'il est trop tôt : le total d'un flux découpé est extrapolé.
    /// Image et son séparés, ou flux HLS : yt-dlp réécrit tout dans un second fichier avant d'effacer le premier.
    /// </summary>
    internal static long? BytesToCome(string line)
    {
        if (ReadBytes(line) is not var (done, total, video, audio, protocol) || done < total * 0.02) return null;
        var rewritten = video != "none" && (audio == "none" || protocol.StartsWith("m3u8", StringComparison.Ordinal));
        return (long)(total - done + (rewritten ? total : 0));
    }

    [GeneratedRegex(@"^(?:frame=.*|size=.*)time=(\d+:\d\d:\d\d(?:\.\d+)?)")]
    private static partial Regex EncoderTime();
}
