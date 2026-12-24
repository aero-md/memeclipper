using System.Text.RegularExpressions;

namespace MemeClip.Core.Sources;

/// <param name="Url">Lien reconstruit à partir des seuls identifiants reconnus.</param>
/// <param name="Key">Identifiant du post, préfixe de SourceVideo.Id.</param>
/// <param name="IsStory">Les stories expirent : leur position change, on les retrouve par identifiant.</param>
internal sealed record ParsedLink(SourcePlatform Platform, string Url, string Key, bool IsStory = false);

internal static partial class LinkParser
{
    public static ParsedLink Parse(string? text)
    {
        if (!Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") || !uri.IsDefaultPort || uri.UserInfo.Length > 0)
            throw Unsupported();

        var host = uri.Host.ToLowerInvariant();
        var path = uri.AbsolutePath;
        return host switch
        {
            "youtu.be" or "www.youtu.be" => YouTube(ShortLink().Match(path)),
            "youtube.com" or "www.youtube.com" or "m.youtube.com" or "music.youtube.com" =>
                path.TrimEnd('/') == "/watch" ? YouTube(WatchId().Match(uri.Query)) : YouTube(Shorts().Match(path)),
            "x.com" or "www.x.com" or "mobile.x.com" or "twitter.com" or "www.twitter.com" or "mobile.twitter.com" or "m.twitter.com" =>
                Twitter(Post().Match(path)),
            "instagram.com" or "www.instagram.com" or "m.instagram.com" => Instagram(path),
            _ => throw Unsupported(),
        };
    }

    private static ParsedLink YouTube(Match match)
    {
        var id = Required(match, "id");
        return new(SourcePlatform.YouTube, $"https://www.youtube.com/watch?v={id}", id);
    }

    private static ParsedLink Twitter(Match match)
    {
        var id = Required(match, "id");
        var video = match.Groups["video"] is { Success: true } v ? $"/video/{v.Value}" : "";
        return new(SourcePlatform.Twitter, $"https://x.com/i/status/{id}{video}", id);
    }

    private static ParsedLink Instagram(string path)
    {
        if (InstagramPost().Match(path) is { Success: true } post)
        {
            var kind = post.Groups["kind"].Value == "reels" ? "reel" : post.Groups["kind"].Value;
            return new(SourcePlatform.Instagram, $"https://www.instagram.com/{kind}/{post.Groups["id"].Value}/", post.Groups["id"].Value);
        }
        var story = Story().Match(path);
        var user = Required(story, "user");
        var id = story.Groups["id"].Value;
        if (user == "highlights" && id.Length == 0) throw Unsupported();
        return new(SourcePlatform.Instagram, $"https://www.instagram.com/stories/{user}/{(id.Length > 0 ? id + "/" : "")}", "story", IsStory: true);
    }

    private static string Required(Match match, string group) => match.Success ? match.Groups[group].Value : throw Unsupported();

    private static ClipException Unsupported() => new(ClipError.UnsupportedUrl);

    [GeneratedRegex(@"^/(?<id>[A-Za-z0-9_-]{11})/?$")]
    private static partial Regex ShortLink();

    [GeneratedRegex(@"[?&]v=(?<id>[A-Za-z0-9_-]{11})(?:&|$)")]
    private static partial Regex WatchId();

    [GeneratedRegex(@"^/shorts/(?<id>[A-Za-z0-9_-]{11})/?$")]
    private static partial Regex Shorts();

    [GeneratedRegex(@"^/(?:i/web/|[A-Za-z0-9_]+/)status(?:es)?/(?<id>[0-9]{1,20})(?:/video/(?<video>[0-9]{1,2})|/photo/[0-9]{1,2})?/?$")]
    private static partial Regex Post();

    [GeneratedRegex(@"^/(?:[A-Za-z0-9_.]+/)?(?<kind>p|reel|reels|tv)/(?<id>[A-Za-z0-9_-]{5,64})/?$")]
    private static partial Regex InstagramPost();

    [GeneratedRegex(@"^/stories/(?<user>[A-Za-z0-9_.]+)(?:/(?<id>[0-9]{1,25}))?/?$")]
    private static partial Regex Story();
}
