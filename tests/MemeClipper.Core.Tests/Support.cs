using System.Globalization;
using MemeClipper.Core.Media;
using MemeClipper.Core.Processes;
using MemeClipper.Core.Sources;
using MemeClipper.Core.Tools;

namespace MemeClipper.Core.Tests;

internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("memeclip-test-").FullName;
    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try { Directory.Delete(Path, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

internal sealed class Recorder : IProgress<WorkProgress>
{
    public List<WorkProgress> Reports { get; } = [];
    public Action<WorkProgress>? OnReport { get; init; }

    public void Report(WorkProgress value)
    {
        lock (Reports) Reports.Add(value);
        OnReport?.Invoke(value);
    }
}

/// <summary>Outils du PATH, sans jamais toucher au dossier réel de l'appli.</summary>
internal static class Tools
{
    private static readonly TempFolder Folder = new();
    public static Toolchain Toolchain { get; } = new(Folder.Path, Environment.GetEnvironmentVariable("PATH")!);

    static Tools() => AppDomain.CurrentDomain.ProcessExit += (_, _) => Folder.Dispose();

    public static Task<ToolPaths> LocateAsync() => ((IToolLocator)Toolchain).LocateAsync(default);

    public static async Task FFmpegAsync(params string[] arguments)
    {
        var result = await ProcessRunner.RunAsync(new((await LocateAsync()).FFmpeg, ["-v", "error", "-nostdin", "-y", .. arguments]), default);
        Assert.True(result.ExitCode == 0, result.ErrorTail);
    }
}

/// <summary>Imite yt-dlp avec un fichier local : mêmes options ffmpeg pour les extraits, mêmes horodatages.</summary>
internal sealed class LocalDownloader(string file) : IDownloader
{
    public int SectionCalls { get; private set; }
    public int WholeCalls { get; private set; }

    /// <summary>Simule un extrait qui a perdu l'heure de la source.</summary>
    public bool LosesTimestamps { get; init; }

    public Task<IReadOnlyList<SourceVideo>> ReadAsync(ParsedLink link, WorkFolder folder, CancellationToken ct) => throw new NotSupportedException();

    public RemoteCandidate? Remote { get; init; }
    public int PreviewHeight { get; private set; }

    public Task<RemoteCandidate?> FindRemoteAsync(SourceVideo source, WorkFolder folder, CancellationToken ct) => Task.FromResult(Remote);

    public Task<string> FetchPreviewAsync(SourceVideo source, int maxHeight, WorkFolder folder, Action<double, string?> progress, CancellationToken ct) =>
        FetchWholeAsync(source, PreviewHeight = maxHeight, true, folder, progress, ct);

    public Task<string> FetchWholeAsync(SourceVideo source, int? height, bool sound, WorkFolder folder, Action<double, string?> progress, CancellationToken ct)
    {
        WholeCalls++;
        var copy = folder.File("whole" + Path.GetExtension(file));
        File.Copy(file, copy);
        progress(1, null);
        return Task.FromResult(copy);
    }

    public async Task<IReadOnlyList<string>> FetchSectionsAsync(SourceVideo source, IReadOnlyList<FetchWindow> windows, int? height, bool sound, bool preferHls,
        WorkFolder folder, Action<double, string?> progress, CancellationToken ct)
    {
        SectionCalls++;
        var files = new List<string>();
        foreach (var window in windows)
        {
            var output = folder.File($"part{SectionCalls}-{window.Start}.mkv");
            string[] length = window.End is { } end ? ["-t", (end - window.Start).ToString(CultureInfo.InvariantCulture)] : [];
            string[] clock = LosesTimestamps ? [] : ["-copyts", "-start_at_zero"];
            await Tools.FFmpegAsync(["-ss", window.Start.ToString(CultureInfo.InvariantCulture), .. length, "-i", file, "-c", "copy", .. clock, output]);
            files.Add(output);
            progress((double)files.Count / windows.Count, null);
        }
        return files;
    }
}
