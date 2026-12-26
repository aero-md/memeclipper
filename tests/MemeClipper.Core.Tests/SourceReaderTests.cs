using MemeClipper.Core.Sources;

namespace MemeClipper.Core.Tests;

public class SourceReaderTests
{
    private static readonly ParsedLink YouTube = LinkParser.Parse("https://youtu.be/jNQXAC9IVRw");
    private static readonly ParsedLink Post = LinkParser.Parse("https://x.com/a/status/123");

    private static string Entry(string id, string extra = "") => $$"""
        {"id":"{{id}}","title":"T {{id}}","uploader":"U","duration":12.5,"thumbnail":"https://i/x.jpg",{{extra}}
         "formats":[
          {"format_id":"sb0","ext":"mhtml","vcodec":"none","acodec":"none","width":48,"height":27},
          {"format_id":"140","vcodec":"none","acodec":"mp4a.40.2"},
          {"format_id":"134","vcodec":"avc1","acodec":"none","width":640,"height":360},
          {"format_id":"243","vcodec":"vp9","acodec":"none","width":640,"height":360},
          {"format_id":"137","vcodec":"avc1","acodec":"none","width":1920,"height":1080}]}
        """;

    [Fact]
    public void Reads_a_single_video()
    {
        var video = Assert.Single(SourceReader.Read(Entry("jNQXAC9IVRw"), YouTube));
        Assert.Equal("youtube-jNQXAC9IVRw", video.Id);
        Assert.Null(video.PlaylistIndex);
        Assert.Equal(TimeSpan.FromSeconds(12.5), video.Duration);
        Assert.Equal((1920, 1080, true), (video.Width, video.Height, video.HasAudio));
        Assert.Equal([1080, 360], video.AvailableHeights);
    }

    [Fact]
    public void Reads_a_post_with_several_videos_and_a_photo()
    {
        var json = $$"""{"_type":"playlist","id":"123","entries":[{{Entry("a", "\"playlist_index\":1,")}},null,{"id":"photo","formats":[]},{{Entry("b")}}]}""";
        var videos = SourceReader.Read(json, Post);
        Assert.Equal(["twitter-123-a", "twitter-123-b"], videos.Select(v => v.Id));
        Assert.Equal([1, 4], videos.Select(v => v.PlaylistIndex));
    }

    [Theory]
    [InlineData("\"is_live\":true,")]
    [InlineData("\"live_status\":\"is_upcoming\",")]
    public void Refuses_live(string extra) => Assert.Equal(ClipError.LiveNotSupported,
        Assert.Throws<ClipException>(() => SourceReader.Read(Entry("jNQXAC9IVRw", extra), YouTube)).Code);

    [Theory]
    [InlineData("""{"id":"x","formats":[]}""")]
    [InlineData("""{"_type":"playlist","entries":[]}""")]
    [InlineData("""{"id":"x","formats":[{"vcodec":"none","acodec":"mp3"}]}""")]
    public void No_video(string json) =>
        Assert.Equal(ClipError.NoVideo, Assert.Throws<ClipException>(() => SourceReader.Read(json, Post)).Code);

    [Fact]
    public void Silent_and_unknown_audio()
    {
        const string silent = """{"id":"x","formats":[{"vcodec":"avc1","acodec":"none","width":2,"height":2}]}""";
        Assert.False(SourceReader.Read(silent, Post)[0].HasAudio);
        // Muet ou codec non annoncé : seul « none » est une certitude.
        Assert.True(SourceReader.Read(silent.Replace("\"acodec\":\"none\",", ""), Post)[0].HasAudio);
    }

    [Fact]
    public void Story_is_found_again_by_its_own_id()
    {
        var story = LinkParser.Parse("https://www.instagram.com/stories/some.user/");
        Assert.Equal("a", SourceReader.StoryEntryId(SourceReader.Read(Entry("a"), story)[0]));
        Assert.Null(SourceReader.StoryEntryId(SourceReader.Read(Entry("a"), Post)[0]));
    }
}
