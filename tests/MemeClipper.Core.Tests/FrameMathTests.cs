using MemeClipper.Core;

namespace MemeClipper.Core.Tests;

public class FrameMathTests
{
    [Fact]
    public void Vertical_crop_of_wide_source_keeps_full_height()
    {
        var r = FrameMath.VisibleRect(new(OutputAspect.Vertical9x16, FitMode.Crop, 1, 0.5), 1920, 1080);
        Assert.Equal(new FrameRect(1920 - 607.5, 0, 607.5, 1080), r);
    }

    [Fact]
    public void Stretch_keeps_whole_image() =>
        Assert.Equal(new FrameRect(0, 0, 1920, 1080),
            FrameMath.VisibleRect(new(OutputAspect.Square1x1, FitMode.Stretch), 1920, 1080));
}