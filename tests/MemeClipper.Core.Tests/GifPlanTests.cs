using MemeClipper.Core.Media;
using MemeClipper.Core.Sources;

namespace MemeClipper.Core.Tests;

public class GifPlanTests
{
    private static readonly FrameSettings Original = new(OutputAspect.Original, FitMode.Crop);

    private static ClipSegment Segment(double start, double end) => new(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end));

    private static SourceVideo Source(double seconds = 600) => new("i", SourcePlatform.YouTube, "u", null, "t", null, TimeSpan.FromSeconds(seconds),
        3840, 2160, true, null, [2160, 1080, 720, 480, 360]);

    [Fact]
    public void Every_compression_level_changes_the_encoder_settings()
    {
        Assert.Equal(101, Enumerable.Range(0, 101).Select(c => string.Join(' ', GifPlan.GifskiArguments(c))).Distinct().Count());
        Assert.Equal(101, Enumerable.Range(0, 101).Select(GifPlan.PaletteOptions).Distinct().Count());
        Assert.Equal(["--quality", "100", "--lossy-quality", "100", "--motion-quality", "100"], GifPlan.GifskiArguments(0));
        Assert.Equal(["--quality", "5", "--lossy-quality", "100", "--motion-quality", "1"], GifPlan.GifskiArguments(100));
        Assert.StartsWith("max_colors=256:", GifPlan.PaletteOptions(0).Palette);
        Assert.StartsWith("max_colors=16:", GifPlan.PaletteOptions(100).Palette);
    }

    [Theory]
    [InlineData(OutputAspect.Original, 400, false, 360)]
    [InlineData(OutputAspect.Original, 1000, false, 720)]
    [InlineData(OutputAspect.Original, 400, true, 1080)]
    [InlineData(OutputAspect.Vertical9x16, 400, false, 720)]
    [InlineData(OutputAspect.Vertical9x16, 1000, true, 2160)]
    [InlineData(OutputAspect.Original, 3840, false, 2160)]
    public void Fetches_only_the_useful_height(OutputAspect aspect, int width, bool matchesPreview, int expected) =>
        Assert.Equal(expected, GifPlan.HeightToFetch(Source(), new(aspect, FitMode.Crop), width, matchesPreview));

    [Fact]
    public void Excerpt_is_the_first_ten_seconds_of_the_montage()
    {
        var (segments, complete) = GifPlan.TakeExcerpt([Segment(50, 54), Segment(10, 14), Segment(100, 130), Segment(0, 1)]);
        Assert.Equal([Segment(50, 54), Segment(10, 14), Segment(100, 102)], segments);
        Assert.False(complete);
        Assert.True(GifPlan.TakeExcerpt([Segment(3, 9), Segment(20, 24)]).Complete);
        Assert.Equal(TimeSpan.FromSeconds(15), GifPlan.Total(Source(20), [Segment(0, 10), Segment(15, 30)]));
        Assert.Equal(TimeSpan.FromSeconds(20), GifPlan.Total(Source(20), []));
    }

    [Theory]
    [InlineData(-1, 15, 400)]
    [InlineData(101, 15, 400)]
    [InlineData(50, 4, 400)]
    [InlineData(50, 51, 400)]
    [InlineData(50, 15, 0)]
    public void Refuses_settings_out_of_range(int compression, int fps, int width) =>
        Assert.Throws<ClipException>(() => GifPlan.Validate(new(GifEncoder.Gifski, compression, fps, width)));

    [Theory]
    [InlineData("@memeclip|1000|1000000|avc1|none|https", null)] // trop tôt
    [InlineData("@memeclip|250000|1000000|avc1|none|https", 1750000L)] // puis réunion avec le son
    [InlineData("@memeclip|250000|1000000|avc1|mp4a|https", 750000L)]
    [InlineData("@memeclip|250000|1000000|avc1|mp4a|m3u8_native", 1750000L)]
    [InlineData("@memeclip|250000|1000000|none|opus|https", 750000L)]
    [InlineData("[download] autre chose", null)]
    public void Knows_how_much_is_left_to_write(string line, long? expected) => Assert.Equal(expected, Downloader.BytesToCome(line));
}
