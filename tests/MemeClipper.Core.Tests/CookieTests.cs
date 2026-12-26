using MemeClipper.Core.Sources;

namespace MemeClipper.Core.Tests;

public class CookieTests
{
    [Fact]
    public void File_is_copied_then_removed_and_the_original_is_untouched()
    {
        using var temp = new TempFolder();
        var original = temp.File("cookies.txt");
        File.WriteAllText(original, "# Netscape HTTP Cookie File");
        var work = Directory.CreateDirectory(temp.File("work")).FullName;
        string copy;
        using (var cookies = CookieArguments.Create(new(CookieSourceKind.File, original), work))
        {
            Assert.Equal("--cookies", cookies.Arguments[0]);
            copy = cookies.Arguments[1];
            Assert.NotEqual(original, copy);
            File.WriteAllText(copy, "réécrit par yt-dlp");
        }
        Assert.False(File.Exists(copy));
        Assert.Equal("# Netscape HTTP Cookie File", File.ReadAllText(original));
    }

    [Theory]
    [InlineData(CookieSourceKind.File, "Z:\\absent.txt")]
    [InlineData(CookieSourceKind.File, null)]
    [InlineData(CookieSourceKind.Browser, "netscape")]
    [InlineData(CookieSourceKind.Browser, null)]
    public void Unreadable_sources(CookieSourceKind kind, string? value)
    {
        using var temp = new TempFolder();
        Assert.Equal(ClipError.CookiesUnreadable, Assert.Throws<ClipException>(() => CookieArguments.Create(new(kind, value), temp.Path)).Code);
        Assert.Empty(Directory.GetFiles(temp.Path));
    }

    [Fact]
    public void Browser_name_is_passed_through()
    {
        using var temp = new TempFolder();
        using var cookies = CookieArguments.Create(new(CookieSourceKind.Browser, "firefox"), temp.Path);
        Assert.Equal(["--cookies-from-browser", "firefox"], cookies.Arguments);
    }
}
