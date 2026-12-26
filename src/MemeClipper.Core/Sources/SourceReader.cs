using System.Text.Json;

namespace MemeClipper.Core.Sources;

/// <summary>Analyse la sortie de « yt-dlp -J ».</summary>
internal static class SourceReader
{
    public static IReadOnlyList<SourceVideo> Read(string json, ParsedLink link)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new ClipException(ClipError.NoVideo);

        var videos = new List<SourceVideo>();
        var live = false;
        if (Text(root, "_type") is "playlist" or "multi_video")
        {
            var position = 0;
            foreach (var entry in Items(root, "entries"))
            {
                position++;
                if (entry.ValueKind != JsonValueKind.Object) continue;
                Add(entry, Integer(entry, "playlist_index") ?? position);
            }
        }
        else Add(root, null);

        if (videos.Count == 0) throw new ClipException(live ? ClipError.LiveNotSupported : ClipError.NoVideo);
        return videos;

        void Add(JsonElement entry, int? index)
        {
            if (entry.ValueKind != JsonValueKind.Object) return;
            if (Flag(entry, "is_live") || Text(entry, "live_status") is "is_live" or "is_upcoming" or "post_live")
                live = true;
            else if (ReadVideo(entry, index, link, Text(root, "title")) is { } video)
                videos.Add(video);
        }
    }

    private static SourceVideo? ReadVideo(JsonElement entry, int? index, ParsedLink link, string? parentTitle)
    {
        var id = Text(entry, "id");
        var formats = Items(entry, "formats").Where(f => f.ValueKind == JsonValueKind.Object && !Flag(f, "has_drm")).ToList();
        // Un codec absent veut dire « inconnu » ; seul « none » exclut.
        var pictures = formats.Where(f => Text(f, "vcodec") != "none" && Text(f, "ext") != "mhtml").ToList();
        if (id is null || pictures.Count == 0) return null;

        var largest = pictures.MaxBy(f => (long)(Integer(f, "width") ?? 0) * (Integer(f, "height") ?? 0));
        var duration = Number(entry, "duration") is { } d and > 0 ? TimeSpan.FromSeconds(d) : TimeSpan.Zero;
        var key = link.Key == id ? id : $"{link.Key}-{id}";
        return new SourceVideo(
            $"{link.Platform.ToString().ToLowerInvariant()}-{key}",
            link.Platform,
            link.Url,
            index,
            Text(entry, "title") ?? parentTitle ?? id,
            Text(entry, "uploader") ?? Text(entry, "channel") ?? Text(entry, "uploader_id"),
            duration,
            Integer(largest, "width") ?? 0,
            Integer(largest, "height") ?? 0,
            formats.Any(f => Text(f, "acodec") != "none"),
            Text(entry, "thumbnail"),
            [.. pictures.Select(f => Integer(f, "height") ?? 0).Where(h => h > 0).Distinct().OrderDescending()]);
    }

    /// <summary>Identifiant yt-dlp d'une story, retrouvé dans SourceVideo.Id.</summary>
    public static string? StoryEntryId(SourceVideo source)
    {
        const string prefix = "instagram-story-";
        if (!source.Id.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var id = source.Id[prefix.Length..];
        return id.Length > 0 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? id : null;
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    private static double? Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static int? Integer(JsonElement e, string name) => Number(e, name) is { } n and > 0 and < int.MaxValue ? (int)n : null;

    private static bool Flag(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];
}
