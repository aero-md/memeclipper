using MemeClipper.Core.Sources;

namespace MemeClipper.Core.Tests;

public class LinkParserTests
{
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=jNQXAC9IVRw", "https://www.youtube.com/watch?v=jNQXAC9IVRw")]
    [InlineData("  http://youtube.com/watch?list=PL123&v=jNQXAC9IVRw&index=4&t=3s ", "https://www.youtube.com/watch?v=jNQXAC9IVRw")]
    [InlineData("https://youtu.be/jNQXAC9IVRw?si=abc", "https://www.youtube.com/watch?v=jNQXAC9IVRw")]
    [InlineData("https://m.youtube.com/shorts/jNQXAC9IVRw?feature=share", "https://www.youtube.com/watch?v=jNQXAC9IVRw")]
    [InlineData("https://twitter.com/SpaceX/status/1845442658397049011?s=20", "https://x.com/i/status/1845442658397049011")]
    [InlineData("https://x.com/SpaceX/status/1845442658397049011/video/2", "https://x.com/i/status/1845442658397049011/video/2")]
    [InlineData("https://x.com/i/web/status/1845442658397049011", "https://x.com/i/status/1845442658397049011")]
    [InlineData("https://www.instagram.com/reel/Cabc_-12345/?igsh=x", "https://www.instagram.com/reel/Cabc_-12345/")]
    [InlineData("https://instagram.com/reels/Cabc_-12345", "https://www.instagram.com/reel/Cabc_-12345/")]
    [InlineData("https://www.instagram.com/some.user/p/Cabc_-12345/", "https://www.instagram.com/p/Cabc_-12345/")]
    [InlineData("https://www.instagram.com/stories/some.user/3141592653589793238/", "https://www.instagram.com/stories/some.user/3141592653589793238/")]
    [InlineData("https://www.instagram.com/stories/some.user", "https://www.instagram.com/stories/some.user/")]
    [InlineData("https://www.twitch.tv/videos/2967420678?t=1h2m3s", "https://www.twitch.tv/videos/2967420678")]
    [InlineData("https://m.twitch.tv/videos/2967420678/", "https://www.twitch.tv/videos/2967420678")]
    [InlineData("https://www.tiktok.com/@some.user_1/video/6742501081818877190?is_from_webapp=1", "https://www.tiktok.com/@some.user_1/video/6742501081818877190")]
    [InlineData("http://vm.tiktok.com/ZMhdWxvaW", "https://vm.tiktok.com/ZMhdWxvaW/")]
    [InlineData("https://www.tiktok.com/t/ZTabcdefg/", "https://www.tiktok.com/t/ZTabcdefg/")]
    public void Accepts_supported_links(string input, string expected) => Assert.Equal(expected, LinkParser.Parse(input).Url);

    [Fact]
    public void Photo_slideshow_has_no_video() => Assert.Equal(ClipError.NoVideo,
        Assert.Throws<ClipException>(() => LinkParser.Parse("https://www.tiktok.com/@a/photo/6742501081818877190")).Code);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("--exec calc")]
    [InlineData("youtube.com/watch?v=jNQXAC9IVRw")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("ftp://youtube.com/watch?v=jNQXAC9IVRw")]
    [InlineData("https://youtube.com.evil.example/watch?v=jNQXAC9IVRw")]
    [InlineData("https://youtube.com@evil.example/watch?v=jNQXAC9IVRw")]
    [InlineData("https://user:pw@youtube.com/watch?v=jNQXAC9IVRw")]
    [InlineData("https://youtube.com:8080/watch?v=jNQXAC9IVRw")]
    [InlineData("https://www.youtube.com/watch?v=short")]
    [InlineData("https://www.youtube.com/playlist?list=PL123")]
    [InlineData("https://www.youtube.com/@jawed")]
    [InlineData("https://x.com/SpaceX")]
    [InlineData("https://x.com/i/spaces/1abc")]
    [InlineData("https://www.instagram.com/some.user/")]
    [InlineData("https://www.instagram.com/stories/highlights/")]
    [InlineData("https://vimeo.com/1234")]
    [InlineData("https://www.twitch.tv/gamesdonequick")]
    [InlineData("https://www.twitch.tv/gamesdonequick/clip/Abc")]
    [InlineData("https://clips.twitch.tv/Abc")]
    [InlineData("https://www.tiktok.com/@some.user")]
    [InlineData("https://vm.tiktok.com.evil.example/ZMhdWxvaW")]
    public void Refuses_everything_else(string? input) =>
        Assert.Equal(ClipError.UnsupportedUrl, Assert.Throws<ClipException>(() => LinkParser.Parse(input)).Code);
}
