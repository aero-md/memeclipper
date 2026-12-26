using System.Net;
using MemeClipper.Core.Media;
using MemeClipper.Core.Sources;

namespace MemeClipper.Core.Tests;

public class RemoteTests
{
    [Fact]
    public void Reads_separate_tracks_headers_and_earliest_expiry()
    {
        var found = RemoteReader.Read("""
            {"requested_formats":[
              {"url":"https://m.googlevideo.com/x/expire/1798148417/ip/1/i.m3u8","http_headers":{"User-Agent":"UA","Cookie":"secret=1","X":"a\r\nCookie: b"}},
              {"url":"https://m.googlevideo.com/y?expire=1798148000&a=1"}]}
            """)!;
        Assert.EndsWith("i.m3u8", found.VideoUrl);
        Assert.Contains("/y?", found.Stream.AudioUrl);
        Assert.Equal(["User-Agent"], found.Stream.Headers.Keys);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1798148000), found.Stream.ExpiresAt);
    }

    [Fact]
    public void Reads_a_single_track_even_inside_a_post()
    {
        var found = RemoteReader.Read("""{"entries":[{"url":"https://d2.cloudfront.net/a/index-dvr.m3u8"}]}""")!;
        Assert.Null(found.Stream.AudioUrl);
        Assert.Null(found.Stream.ExpiresAt);
        Assert.Null(RemoteReader.Read("""{"url":"http://clair.example/a.m3u8"}"""));
        Assert.Null(RemoteReader.Read("null"));
    }

    [Theory]
    [InlineData(20, 4096, 100_000, 480)]
    [InlineData(218, 4096, 100_000, 480)]
    [InlineData(449, 4096, 100_000, 360)] // 7 h 29 : 480p dépasserait le cache
    [InlineData(449, 4096, 3000, 160)]
    [InlineData(1440, 4096, 100_000, 160)]
    public void Local_copy_fits_the_cache_and_the_disk(int minutes, long cacheMb, long freeMb, int expected) =>
        Assert.Equal(expected, PreviewBudget.ChooseHeight(TimeSpan.FromMinutes(minutes), cacheMb << 20, freeMb << 20));

    [Fact]
    public void Full_disk_is_announced_before_downloading() => Assert.Equal(ClipError.DiskFull,
        Assert.Throws<ClipException>(() => PreviewBudget.ChooseHeight(TimeSpan.FromMinutes(449), 4L << 30, 1L << 30)).Code);

    private static Task<ParsedLink> FollowAsync(Func<string, string?> redirect, List<string> asked)
    {
        var http = new HttpClient(new Redirects(redirect, asked));
        return new ShortLinkResolver(http).ResolveAsync(LinkParser.Parse("https://vm.tiktok.com/ZMhdWxvaW/"), default);
    }

    [Fact]
    public async Task Short_link_is_followed_to_the_canonical_address()
    {
        List<string> asked = [];
        var link = await FollowAsync(url => url.Contains("vm.") ? "https://m.tiktok.com/hop?x=1" : "https://www.tiktok.com/@a.b/video/123?_r=1", asked);
        Assert.Equal("https://www.tiktok.com/@a.b/video/123", link.Url);
        Assert.False(link.IsShort);
        Assert.Equal(2, asked.Count);
    }

    [Theory]
    [InlineData("https://evil.example/@a/video/123", ClipError.UnsupportedUrl)]
    [InlineData("https://tiktok.com.evil.example/", ClipError.UnsupportedUrl)]
    [InlineData("http://www.tiktok.com/@a/video/123", ClipError.UnsupportedUrl)]
    [InlineData("https://www.tiktok.com/@a/photo/123", ClipError.NoVideo)]
    [InlineData("https://www.tiktok.com/loop", ClipError.Unavailable)]
    public async Task Short_link_never_leaves_tiktok(string target, ClipError expected)
    {
        List<string> asked = [];
        Assert.Equal(expected, (await Assert.ThrowsAsync<ClipException>(() => FollowAsync(_ => target, asked))).Code);
        Assert.All(asked, url => Assert.EndsWith(".tiktok.com", new Uri(url).Host));
    }

    [Fact]
    public async Task Unreadable_stream_falls_back_to_a_local_copy()
    {
        using var temp = new TempFolder();
        var file = temp.File("v.mp4");
        await Tools.FFmpegAsync("-f", "lavfi", "-i", "testsrc2=s=64x64:r=30:d=2", "-c:v", "libx264", file);
        var downloader = new LocalDownloader(file)
        {
            Remote = new("https://127.0.0.1:9/absent.m3u8", new(null, new Dictionary<string, string>(), null)),
        };
        var source = new SourceVideo("youtube-x", SourcePlatform.YouTube, "https://youtu.be/jNQXAC9IVRw", null, "t", null,
            TimeSpan.FromHours(7.5), 64, 64, false, null, [64]);
        var preview = await new ClipEngine(Tools.Toolchain, temp.File("cache"), (_, _) => downloader).PreparePreviewAsync(source, null, default);
        Assert.Null(preview.Remote);
        Assert.True(File.Exists(preview.Path));
    }

    private sealed class Redirects(Func<string, string?> target, List<string> asked) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            asked.Add(request.RequestUri!.ToString());
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            if (target(request.RequestUri.ToString()) is { } url) response.Headers.Location = new(url);
            return Task.FromResult(response);
        }
    }
}
