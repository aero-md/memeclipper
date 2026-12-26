using System.Text.RegularExpressions;

namespace MemeClipper.Core.Sources;

/// <param name="Url">Lien reconstruit à partir des seuls identifiants reconnus.</param>
/// <param name="Key">Identifiant du post, préfixe de SourceVideo.Id.</param>
/// <param name="IsShort">Lien court : la vraie adresse reste à demander, voir ShortLinkResolver.</param>
/// <param name="IsStory">Les stories expirent : leur position change, on les retrouve par identifiant.</param>
internal sealed record ParsedLink(SourcePlatform Platform, string Url, string Key, bool IsStory = false, bool IsShort = false);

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
            "twitch.tv" or "www.twitch.tv" or "m.twitch.tv" => Twitch(TwitchVideo().Match(path)),
            "tiktok.com" or "www.tiktok.com" or "m.tiktok.com" => TikTok(path),
            "vm.tiktok.com" or "vt.tiktok.com" => TikTokShort(host, ShortCode().Match(path)),
            _ => throw Unsupported(),
        };
    }

    private static ParsedLink Twitch(Match match)
    {
        var id = Required(match, "id");
        return new(SourcePlatform.Twitch, $"https://www.twitch.tv/videos/{id}", "v" + id);
    }

    private static ParsedLink TikTok(string path)
    {
        if (ShortPath().Match(path) is { Success: true } code) return TikTokShort("www.tiktok.com/t", code);
        var match = TikTokPost().Match(path);
        var id = Required(match, "id");
        if (match.Groups["kind"].Value == "photo") throw new ClipException(ClipError.NoVideo);
        return new(SourcePlatform.TikTok, $"https://www.tiktok.com/@{match.Groups["user"].Value}/video/{id}", id);
    }

    private static ParsedLink TikTokShort(string prefix, Match match)
    {
        var code = Required(match, "code");
        return new(SourcePlatform.TikTok, $"https://{prefix}/{code}/", code, IsShort: true);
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

    [GeneratedRegex(@"^/videos/(?<id>[0-9]{1,20})/?$")]
    private static partial Regex TwitchVideo();

    // Le compte est vide dans les redirections des liens courts.
    [GeneratedRegex(@"^/@(?<user>[A-Za-z0-9_.-]*)/(?<kind>video|photo)/(?<id>[0-9]{1,25})/?$")]
    private static partial Regex TikTokPost();

    [GeneratedRegex(@"^/(?<code>[A-Za-z0-9]{5,20})/?$")]
    private static partial Regex ShortCode();

    [GeneratedRegex(@"^/t/(?<code>[A-Za-z0-9]{5,20})/?$")]
    private static partial Regex ShortPath();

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
