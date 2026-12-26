using System.Globalization;
using MemeClipper.Core.Media;

namespace MemeClipper.Core.Tests;

public class ExportPlanTests
{
    private static readonly FrameSettings Original = new(OutputAspect.Original, FitMode.Crop);

    private static ClipSegment Segment(double start, double end) => new(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end));

    private static MediaPart Part(double origin = 0, double seconds = 60, bool audio = true) => new("x.mkv",
        new(origin, seconds, 0, audio ? 1 : -1, 1920, 1080, 1, new(30, 1)), origin,
        [.. Enumerable.Range(0, (int)(seconds * 30)).Select(i => origin + i / 30d)], origin + seconds, true);

    [Fact]
    public void Close_and_overlapping_segments_share_a_window()
    {
        var windows = ExportPlan.Windows([Segment(100, 105), Segment(10.5, 12), Segment(14, 20.2), Segment(11, 13)], TimeSpan.FromSeconds(600));
        Assert.Equal([new(9, 22), new(99, 106)], windows);
    }

    [Fact]
    public void Window_near_the_end_is_open() =>
        Assert.Equal([new FetchWindow(549, null)], ExportPlan.Windows([Segment(550, 599)], TimeSpan.FromSeconds(600)));

    [Theory]
    [InlineData(OutputAspect.Original, FitMode.Crop, OutputQuality.Source, 1920, 1080, 1920, 1080)]
    [InlineData(OutputAspect.Original, FitMode.Stretch, OutputQuality.P720, 1920, 1080, 1280, 720)]
    [InlineData(OutputAspect.Original, FitMode.Crop, OutputQuality.P480, 1920, 1080, 854, 480)]
    [InlineData(OutputAspect.Original, FitMode.Crop, OutputQuality.P1080, 640, 360, 640, 360)]
    [InlineData(OutputAspect.Original, FitMode.Crop, OutputQuality.Source, 853, 481, 852, 480)]
    [InlineData(OutputAspect.Vertical9x16, FitMode.Crop, OutputQuality.P1080, 1920, 1080, 606, 1080)]
    [InlineData(OutputAspect.Vertical9x16, FitMode.Crop, OutputQuality.P1080, 3840, 2160, 1080, 1920)]
    [InlineData(OutputAspect.Vertical9x16, FitMode.Stretch, OutputQuality.P480, 1920, 1080, 480, 854)]
    [InlineData(OutputAspect.Wide16x9, FitMode.Stretch, OutputQuality.Source, 1080, 1920, 3412, 1920)]
    [InlineData(OutputAspect.Square1x1, FitMode.Crop, OutputQuality.P720, 1920, 1080, 720, 720)]
    [InlineData(OutputAspect.Portrait4x5, FitMode.Crop, OutputQuality.Source, 1920, 1080, 864, 1080)]
    public void Output_size(OutputAspect aspect, FitMode mode, OutputQuality quality, int w, int h, int expectedWidth, int expectedHeight) =>
        Assert.Equal((expectedWidth, expectedHeight), ExportPlan.OutputSize(new(aspect, mode), quality, w, h));

    [Theory]
    [InlineData(OutputAspect.Original, OutputQuality.P720, 720)]
    [InlineData(OutputAspect.Vertical9x16, OutputQuality.P1080, 2160)]
    [InlineData(OutputAspect.Vertical9x16, OutputQuality.P480, 1080)]
    [InlineData(OutputAspect.Original, OutputQuality.Source, null)]
    public void Fetches_no_more_than_useful(OutputAspect aspect, OutputQuality quality, int? expected)
    {
        var source = new SourceVideo("i", SourcePlatform.YouTube, "u", null, "t", null, TimeSpan.Zero, 3840, 2160, true, null, [2160, 1080, 720, 480, 360]);
        Assert.Equal(expected, ExportPlan.HeightToFetch(source, new(aspect, FitMode.Crop), quality));
    }

    [Fact]
    public void Cut_snaps_to_the_displayed_frame_and_keeps_sound_aligned()
    {
        // Extrait commençant à 95,8 s dans la source ; 100,51 tombe pendant l'image 100,5.
        var cut = ExportPlan.Cut(Segment(100.51, 102.5), Part(95.8 - 0.1 / 3), new(30, 1));
        var start = cut.Part.Origin + cut.Seek + cut.Lead;
        Assert.InRange(start, 100.51 - 1 / 30d, 100.511);
        Assert.Contains(cut.Part.FrameTimes, t => Math.Abs(t - start) < 1e-6);
        Assert.Equal(1 / 120d, cut.Lead, 6);
    }

    [Fact]
    public void Segment_past_the_end_is_refused_or_shortened()
    {
        Assert.Equal(30, ExportPlan.Cut(Segment(59, 70), Part(), new(30, 1)).Frames);
        Assert.Throws<ClipException>(() => ExportPlan.Cut(Segment(61, 62), Part(), new(30, 1)));
    }

    [Fact]
    public void Filter_ignores_the_machine_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new("fr-FR");
        try
        {
            var filter = ExportPlan.Filter([ExportPlan.Cut(Segment(1.5, 2.75), Part(), new(30000, 1001))],
                new(OutputAspect.Vertical9x16, FitMode.Crop, 1, 0), OutputQuality.Source, new(30000, 1001), 1.5);
            Assert.Contains("crop=606:1080:1312:0,scale=606:1080", filter);
            Assert.Contains("fps=30000/1001", filter);
            Assert.Contains("volume=1.5:precision=float,alimiter=", filter);
            Assert.DoesNotMatch(@"\d,\d", filter);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Theory]
    [InlineData(0, true, false)]
    [InlineData(1, false, false)]
    [InlineData(1, true, true)]
    public void Audio_branch_only_when_there_is_sound(double volume, bool audio, bool expected)
    {
        var filter = ExportPlan.Filter([ExportPlan.Cut(Segment(1, 2), Part(audio: audio), new(30, 1))], Original, OutputQuality.Source, new(30, 1), volume);
        Assert.Equal(expected, filter.Contains("[a]"));
        Assert.DoesNotContain("alimiter", filter);
    }

    [Fact]
    public void Probe_reads_rotation_pixel_ratio_and_cover()
    {
        var info = MediaProbe.Parse("""
            {"streams":[
              {"index":0,"codec_type":"video","width":500,"height":500,"disposition":{"attached_pic":1}},
              {"index":1,"codec_type":"audio"},
              {"index":2,"codec_type":"video","width":1440,"height":1080,"sample_aspect_ratio":"4:3","r_frame_rate":"30000/1001",
               "avg_frame_rate":"30000/1001","side_data_list":[{"rotation":-90}]}],
             "format":{"start_time":"95.8","duration":"12.5"}}
            """);
        Assert.Equal((2, 1, 1080, 1440), (info.VideoIndex, info.AudioIndex, info.StoredWidth, info.StoredHeight));
        Assert.Equal(810, info.DisplayWidth, 3);
        Assert.Equal(new FrameRate(30000, 1001), info.Rate);
    }

    [Theory]
    [InlineData(90000, 1, 2997, 100, 29970, 1000)]
    [InlineData(120, 1, 120, 1, 60, 1)]
    [InlineData(30, 1, 294, 10, 30, 1)]
    [InlineData(15, 1, 15, 1, 15, 1)]
    public void Chooses_a_sane_frame_rate(int rn, int rd, int an, int ad, int n, int d) =>
        Assert.Equal(new FrameRate(n, d), MediaProbe.ChooseRate((rn, rd), (an, ad)));
}
