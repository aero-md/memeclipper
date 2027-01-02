using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using MemeClipper.Core.Processes;
using MemeClipper.Core.Tools;

namespace MemeClipper.Core;

public sealed class Toolchain : IToolchain, IToolLocator
{
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);
    private static readonly HttpClient SharedClient = CreateClient();

    private readonly string _toolsFolder;
    private readonly string[] _searchPath;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _installing = new(1, 1);
    private readonly ConcurrentDictionary<(string Path, long Size, DateTime Written), string> _versions = new();

    public Toolchain() : this(AppFolders.Tools, Environment.GetEnvironmentVariable("PATH") ?? "", SharedClient) { }

    internal Toolchain(string toolsFolder, string searchPath, HttpClient? http = null)
    {
        _toolsFolder = toolsFolder;
        // Entrées relatives ignorées : elles dépendraient du dossier courant.
        _searchPath = [.. searchPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Trim('"')).Where(Path.IsPathFullyQualified)];
        _http = http ?? SharedClient;
    }

    private string StagingFolder => Path.Combine(_toolsFolder, "staging");

    public Task<bool> IsReadyAsync(CancellationToken ct) => Failures.GuardAsync(async () =>
    {
        var folders = await FindAllAsync(ct).ConfigureAwait(false);
        return folders.All(f => f is not null);
    }, ct);

    public Task InstallAsync(IProgress<WorkProgress>? progress, CancellationToken ct) => Failures.GuardAsync(async () =>
    {
        await _installing.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var reporter = new ProgressReporter(progress);
            var found = await FindAllAsync(ct).ConfigureAwait(false);
            var missing = ToolPackage.All.Where((_, i) => found[i] is null).ToList();
            double total = Math.Max(1, missing.Sum(p => p.ApproximateSize)), done = 0;
            foreach (var package in missing)
            {
                await InstallPackageAsync(package,
                    reporter.Slice(WorkStage.InstallingTools, done / total, (done + package.ApproximateSize) / total), ct).ConfigureAwait(false);
                done += package.ApproximateSize;
            }
            reporter.Report(WorkStage.Finalizing, 1);
            return true;
        }
        finally { _installing.Release(); }
    }, ct);

    public Task<bool> IsDownloaderOutdatedAsync(CancellationToken ct) => Failures.GuardAsync(async () =>
        await FindAsync(ToolPackage.YtDlp, ct).ConfigureAwait(false) is { } folder
        && await ReadVersionAsync(Path.Combine(folder, "yt-dlp.exe"), ct).ConfigureAwait(false) is { } version
        && ToolPackage.IsDownloaderOutdated(version, DateTime.UtcNow), ct);

    public Task UpdateDownloaderAsync(IProgress<WorkProgress>? progress, CancellationToken ct) => Failures.GuardAsync(async () =>
    {
        await _installing.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var reporter = new ProgressReporter(progress);
            var own = Path.Combine(_toolsFolder, "yt-dlp.exe");
            if (!File.Exists(own) || await HashAsync(own, ct).ConfigureAwait(false) != await FetchChecksumAsync(ToolPackage.YtDlp, ct).ConfigureAwait(false))
                await InstallPackageAsync(ToolPackage.YtDlp, reporter.Slice(WorkStage.InstallingTools, 0, 1), ct).ConfigureAwait(false);
            reporter.Report(WorkStage.Finalizing, 1);
            return true;
        }
        finally { _installing.Release(); }
    }, ct);

    async Task<ToolPaths> IToolLocator.LocateAsync(CancellationToken ct)
    {
        var folders = await FindAllAsync(ct).ConfigureAwait(false);
        var missing = ToolPackage.All.Where((_, i) => folders[i] is null).Select(p => p.Name).ToList();
        if (missing.Count > 0) throw new ClipException(ClipError.ToolsMissing, string.Join(", ", missing));
        return new(Path.Combine(folders[0]!, "yt-dlp.exe"), Path.Combine(folders[1]!, "ffmpeg.exe"),
            Path.Combine(folders[1]!, "ffprobe.exe"), Path.Combine(folders[2]!, "deno.exe"));
    }

    private Task<string?[]> FindAllAsync(CancellationToken ct) =>
        Task.WhenAll(ToolPackage.All.Select(p => FindAsync(p, ct)));

    /// <summary>Dossier contenant tous les exe du paquet : ffmpeg et ffprobe doivent venir du même build.</summary>
    private async Task<string?> FindAsync(ToolPackage package, CancellationToken ct)
    {
        foreach (var folder in _searchPath.Prepend(_toolsFolder).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!package.Executables.All(e => File.Exists(Path.Combine(folder, e)))) continue;
            var checks = await Task.WhenAll(package.Executables.Select(e => ReadVersionAsync(Path.Combine(folder, e), ct))).ConfigureAwait(false);
            if (checks.All(version => version is not null)) return folder;
        }
        return null;
    }

    /// <summary>Sortie de « --version », ou null si l'outil est inutilisable.</summary>
    private async Task<string?> ReadVersionAsync(string path, CancellationToken ct)
    {
        var file = new FileInfo(path);
        var key = (path, file.Length, file.LastWriteTimeUtc);
        if (_versions.TryGetValue(key, out var known)) return known;
        // Un échec n'est pas retenu : il peut venir d'une machine surchargée.
        var version = await RunVersionAsync(path, ct).ConfigureAwait(false);
        if (version is not null) _versions[key] = version;
        return version;
    }

    private async Task<string?> RunVersionAsync(string path, CancellationToken ct)
    {
        var name = Path.GetFileName(path).ToLowerInvariant();
        await using var folder = WorkFolder.Create(StagingFolder);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            var result = await ProcessRunner.RunAsync(new(path, [name.StartsWith("ff", StringComparison.Ordinal) ? "-version" : "--version"])
            {
                WorkingDirectory = folder.Path,
                Environment = new Dictionary<string, string>
                {
                    ["TEMP"] = folder.TempPath, ["TMP"] = folder.TempPath, ["DENO_NO_UPDATE_CHECK"] = "1",
                },
            }, limit.Token).ConfigureAwait(false);
            return result.ExitCode == 0 && ToolPackage.IsVersionUsable(name, result.Output) ? result.Output : null;
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
    }

    private async Task InstallPackageAsync(ToolPackage package, Action<double, string?> progress, CancellationToken ct)
    {
        await using var staging = WorkFolder.Create(StagingFolder);
        var download = staging.File("download");
        // « latest » peut changer entre la somme et le fichier : une seconde chance suffit.
        for (var attempt = 0; ; attempt++)
        {
            var expected = await FetchChecksumAsync(package, ct).ConfigureAwait(false);
            var actual = await DownloadAsync(package, download, progress, ct).ConfigureAwait(false);
            if (actual == expected) break;
            if (attempt == 1) throw new ClipException(ClipError.Network, $"{package.AssetName} : SHA-256 {actual}, attendu {expected}");
        }

        var ready = Directory.CreateDirectory(staging.File("ready")).FullName;
        if (package.IsArchive) Extract(download, package, ready);
        else File.Move(download, Path.Combine(ready, package.Executables[0]));

        foreach (var executable in package.Executables)
        {
            ct.ThrowIfCancellationRequested();
            if (await RunVersionAsync(Path.Combine(ready, executable), ct).ConfigureAwait(false) is null)
                throw new ClipException(ClipError.Internal, $"{executable} téléchargé mais inutilisable");
        }
        ct.ThrowIfCancellationRequested();
        foreach (var executable in package.Executables)
            Place(Path.Combine(ready, executable), Path.Combine(_toolsFolder, executable));
    }

    internal static void Extract(string archive, ToolPackage package, string destination)
    {
        using var zip = ZipFile.OpenRead(archive);
        foreach (var executable in package.Executables)
        {
            var entries = zip.Entries.Where(e => e.Name.Equals(executable, StringComparison.OrdinalIgnoreCase)).ToList();
            if (entries.Count != 1) throw new ClipException(ClipError.Internal, $"{package.AssetName} : {executable} trouvé {entries.Count} fois");
            // Le nom vient de notre liste, jamais de l'archive.
            entries[0].ExtractToFile(Path.Combine(destination, executable));
        }
    }

    /// <summary>Windows refuse d'écraser un exe en cours d'exécution, mais accepte de le renommer.</summary>
    private static void Place(string source, string target)
    {
        foreach (var old in Directory.EnumerateFiles(Path.GetDirectoryName(target)!, Path.GetFileName(target) + ".*.old"))
            TryDelete(old);
        try
        {
            File.Move(source, target, overwrite: true);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException && !Failures.IsDiskFull(e) && File.Exists(target))
        {
            var old = $"{target}.{Guid.NewGuid():N}.old";
            File.Move(target, old);
            try { File.Move(source, target); }
            catch
            {
                File.Move(old, target);
                throw;
            }
            TryDelete(old);
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private async Task<string> FetchChecksumAsync(ToolPackage package, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(StallTimeout);
        var text = await _http.GetStringAsync(package.ChecksumUrl, limit.Token).ConfigureAwait(false);
        return ToolPackage.FindSha256(text, package.AssetName)
               ?? throw new ClipException(ClipError.Internal, $"Pas de SHA-256 publié pour {package.AssetName}");
    }

    private async Task<string> DownloadAsync(ToolPackage package, string path, Action<double, string?> progress, CancellationToken ct)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stall.CancelAfter(StallTimeout);
        using var response = await _http.GetAsync(package.AssetUrl, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? package.ApproximateSize;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var input = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
        await using var output = File.Create(path);
        var buffer = new byte[1 << 17];
        long received = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, stall.Token).ConfigureAwait(false)) > 0)
        {
            stall.CancelAfter(StallTimeout);
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            received += read;
            progress((double)received / total, package.Name);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static async Task<string> HashAsync(string path, CancellationToken ct)
    {
        await using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ct).ConfigureAwait(false));
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MemeClipper");
        return client;
    }
}
