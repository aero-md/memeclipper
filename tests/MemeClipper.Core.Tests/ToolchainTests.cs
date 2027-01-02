using System.IO.Compression;
using System.Net;
using MemeClipper.Core.Processes;
using MemeClipper.Core.Tools;

namespace MemeClipper.Core.Tests;

public class ToolchainTests
{
    private const string Hash = "a450f28de01bcad49005eb4a1963883e871c19a0a1f642292882e5d079f3482d";

    [Fact]
    public void Reads_both_checksum_layouts()
    {
        Assert.Equal(Hash, ToolPackage.FindSha256($"{new string('0', 64)}  yt-dlp\n{Hash}  yt-dlp.exe\n", "yt-dlp.exe"));
        Assert.Equal(Hash, ToolPackage.FindSha256($"\r\nAlgorithm : SHA256\r\nHash      : {Hash.ToUpperInvariant()}\r\nPath      : C:\\a\\deno.zip\r\n", "deno.zip"));
        Assert.Null(ToolPackage.FindSha256($"{Hash}  yt-dlp_x86.exe", "yt-dlp.exe"));
    }

    [Theory]
    [InlineData("yt-dlp.exe", "2026.08.19", true)]
    [InlineData("yt-dlp.exe", "2025.06.30", false)]
    [InlineData("deno.exe", "deno 2.9.10 (stable)", true)]
    [InlineData("deno.exe", "deno 1.46.3", false)]
    [InlineData("ffmpeg.exe", "ffmpeg version N-125875-g5d4d3bdc61 Copyright\nconfiguration: --enable-libx264", true)]
    [InlineData("ffmpeg.exe", "ffmpeg version 8.0-full_build Copyright\nconfiguration: --enable-libx264", true)]
    [InlineData("ffmpeg.exe", "ffmpeg version 4.4 Copyright\nconfiguration: --enable-libx264", false)]
    [InlineData("ffmpeg.exe", "ffmpeg version 8.0 Copyright\nconfiguration: --disable-gpl", false)]
    public void Refuses_outdated_tools(string executable, string output, bool usable) =>
        Assert.Equal(usable, ToolPackage.IsVersionUsable(executable, output));

    [Theory]
    [InlineData("2026.08.19", true)]
    [InlineData("2026.12.02\r\n", true)]
    [InlineData("2026.12.03\r\n", false)]
    [InlineData("2026.12.12.232323", false)]
    [InlineData("2027.01.05", false)]
    [InlineData("n'importe quoi", false)]
    public void Spots_a_downloader_older_than_a_month(string output, bool outdated) =>
        Assert.Equal(outdated, ToolPackage.IsDownloaderOutdated(output, new DateTime(2027, 1, 2)));

    [Fact]
    public async Task Missing_downloader_is_not_outdated()
    {
        using var temp = new TempFolder();
        Assert.False(await new Toolchain(temp.Path, "").IsDownloaderOutdatedAsync(default));
    }

    [Fact]
    public async Task Extracts_only_expected_files_whatever_their_path()
    {
        using var temp = new TempFolder();
        var archive = temp.File("a.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            foreach (var name in new[] { "../../ffmpeg.exe", "build/bin/ffprobe.exe", "build/bin/ffplay.exe", "../evil.dll" })
                await using (var entry = zip.CreateEntry(name).Open()) entry.WriteByte(1);
        var destination = Directory.CreateDirectory(temp.File("out")).FullName;
        Toolchain.Extract(archive, ToolPackage.FFmpeg, destination);
        Assert.Equal(["ffmpeg.exe", "ffprobe.exe"], Directory.GetFiles(temp.Path, "*.*", SearchOption.AllDirectories)
            .Select(Path.GetFileName).Where(n => n != "a.zip").Order());
    }

    [Fact]
    public async Task Corrupted_download_installs_nothing()
    {
        using var temp = new TempFolder();
        using var http = new HttpClient(new Canned(url => url.EndsWith("SUMS") ? $"{Hash}  yt-dlp.exe" : "pas le bon contenu"));
        var toolchain = new Toolchain(temp.Path, "", http);
        Assert.False(await toolchain.IsReadyAsync(default));
        var error = await Assert.ThrowsAsync<ClipException>(() => toolchain.UpdateDownloaderAsync(null, default));
        Assert.Equal(ClipError.Network, error.Code);
        Assert.Empty(Directory.GetFiles(temp.Path, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Broken_executable_in_path_is_not_ready()
    {
        using var temp = new TempFolder();
        foreach (var name in new[] { "yt-dlp", "ffmpeg", "ffprobe", "deno" }) await File.WriteAllTextAsync(temp.File(name + ".exe"), "non");
        Assert.False(await new Toolchain(temp.File("tools"), temp.Path).IsReadyAsync(default));
    }

    [Fact]
    public async Task Cancellation_kills_grandchildren()
    {
        using var cancel = new CancellationTokenSource(1500);
        var before = System.Diagnostics.Process.GetProcessesByName("PING").Select(p => p.Id).ToHashSet();
        var run = ProcessRunner.RunAsync(new(Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/c", "ping -n 60 127.0.0.1"]), cancel.Token);
        await Task.Delay(700);
        Assert.Contains(System.Diagnostics.Process.GetProcessesByName("PING"), p => !before.Contains(p.Id));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.DoesNotContain(System.Diagnostics.Process.GetProcessesByName("PING"), p => !before.Contains(p.Id));
    }

    private sealed class Canned(Func<string, string> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer(request.RequestUri!.ToString())) });
    }
}
