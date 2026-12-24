namespace MemeClip.Core.Tests;

public class FailuresTests
{
    [Theory]
    [InlineData("ERROR: [youtube] x: Video unavailable. This video has been removed by the uploader", ClipError.Unavailable)]
    [InlineData("ERROR: [youtube] x: Private video. Sign in if you've been granted access to this video", ClipError.LoginRequired)]
    [InlineData("ERROR: [youtube] x: Sign in to confirm your age. This video may be inappropriate for some users.", ClipError.LoginRequired)]
    [InlineData("ERROR: [youtube] x: Sign in to confirm you’re not a bot.", ClipError.LoginRequired)]
    [InlineData("ERROR: [youtube] x: This live event will begin in 3 hours.", ClipError.LiveNotSupported)]
    [InlineData("ERROR: [youtube] x: Premieres in 2 days", ClipError.LiveNotSupported)]
    [InlineData("ERROR: [twitter] 1: No video could be found in this tweet", ClipError.NoVideo)]
    [InlineData("ERROR: [twitter] 1: NSFW tweet requires authentication. Use --cookies, --cookies-from-browser", ClipError.LoginRequired)]
    [InlineData("ERROR: [instagram:story] You need to log in to access this content. Use --cookies-from-browser or --cookies", ClipError.LoginRequired)]
    [InlineData("ERROR: [Instagram] C: Instagram sent an empty media response. use --cookies-from-browser", ClipError.LoginRequired)]
    [InlineData("ERROR: [Instagram] C: Requested content is not available, rate-limit reached or login required. Use --cookies", ClipError.LoginRequired)]
    [InlineData("ERROR: unable to download video data: HTTP Error 429: Too Many Requests", ClipError.RateLimited)]
    [InlineData("ERROR: Unable to download webpage: [Errno 11001] getaddrinfo failed (caused by TransportError)", ClipError.Network)]
    [InlineData("ERROR: '/x/c.txt' does not look like a Netscape format cookies file", ClipError.CookiesUnreadable)]
    [InlineData("ERROR: could not find firefox cookies database in 'C:\\x'", ClipError.CookiesUnreadable)]
    [InlineData("ERROR: Could not copy Chrome cookie database. See https://github.com/yt-dlp/yt-dlp/issues/7271", ClipError.CookiesUnreadable)]
    [InlineData("ERROR: Failed to decrypt with DPAPI", ClipError.CookiesUnreadable)]
    [InlineData("ERROR: unable to write data: [Errno 28] No space left on device", ClipError.DiskFull)]
    [InlineData("ERROR: unable to download video data: HTTP Error 403: Forbidden", ClipError.Network)]
    [InlineData("ERROR: ffmpeg exited with code 1", ClipError.Internal)]
    public void Translates_downloader_errors(string stderr, ClipError expected) =>
        Assert.Equal(expected, Failures.FromDownloader("WARNING: login required somewhere\n" + stderr, hasCookies: false).Code);

    [Fact]
    public void Already_logged_in_means_unavailable() => Assert.Equal(ClipError.Unavailable,
        Failures.FromDownloader("ERROR: [Instagram] C: empty media response", hasCookies: true).Code);

    [Fact]
    public void Details_hide_signed_urls_and_cookies()
    {
        var details = Failures.FromDownloader("Input 'https://r1.googlevideo.com/v?ip=1.2.3.4&sig=abc':\nCookie: sessionid=hunter2; a=b", false).Details!;
        Assert.Contains("googlevideo.com", details);
        Assert.DoesNotContain("1.2.3.4", details);
        Assert.DoesNotContain("hunter2", details);
    }

    [Fact]
    public async Task Only_contract_exceptions_come_out()
    {
        Assert.Equal(ClipError.Internal, (await Assert.ThrowsAsync<ClipException>(() =>
            Failures.GuardAsync<int>(() => throw new InvalidOperationException("x"), default))).Code);
        Assert.Equal(ClipError.DiskFull, (await Assert.ThrowsAsync<ClipException>(() =>
            Failures.GuardAsync<int>(() => throw new IOException("plein", unchecked((int)0x80070070)), default))).Code);
        using var canceled = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Failures.GuardAsync<int>(() =>
        {
            canceled.Cancel();
            throw new IOException("tuyau cassé");
        }, canceled.Token));
    }
}
