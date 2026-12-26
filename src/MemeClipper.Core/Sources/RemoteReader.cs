using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MemeClipper.Core.Sources;

/// <summary>Adresses choisies par yt-dlp pour lire sans télécharger. Pas encore vérifiées.</summary>
internal sealed record RemoteCandidate(string VideoUrl, RemoteStream Stream);

internal static partial class RemoteReader
{
    /// <returns>null si la sélection ne se lit pas directement.</returns>
    public static RemoteCandidate? Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        // Une position dans un post à plusieurs vidéos rend une liste d'un seul élément.
        if (root.TryGetProperty("entries", out var entries))
        {
            if (entries.ValueKind != JsonValueKind.Array || entries.EnumerateArray().FirstOrDefault() is not { ValueKind: JsonValueKind.Object } only) return null;
            root = only;
        }
        var chosen = root.TryGetProperty("requested_formats", out var pair) && pair.ValueKind == JsonValueKind.Array
            ? pair.EnumerateArray().ToList() : [root];
        if (chosen.Count is 0 or > 2 || Url(chosen[0]) is not { } video) return null;
        string? audio = null;
        if (chosen.Count == 2 && (audio = Url(chosen[1])) is null) return null;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (chosen[0].TryGetProperty("http_headers", out var sent) && sent.ValueKind == JsonValueKind.Object)
            foreach (var header in sent.EnumerateObject())
                // Les cookies ne vont qu'à yt-dlp : si le flux en exige, sa vérification échouera et on fera une copie.
                if (!header.Name.Equals("Cookie", StringComparison.OrdinalIgnoreCase) && header.Value.GetString() is { } value
                    && !value.AsSpan().ContainsAny('\r', '\n'))
                    headers[header.Name] = value;

        var expiry = new[] { video, audio }.Select(Expiry).OfType<DateTimeOffset>().ToList();
        return new(video, new(audio, headers, expiry.Count > 0 ? expiry.Min() : null));
    }

    private static string? Url(JsonElement format) =>
        format.TryGetProperty("url", out var v) && v.GetString() is { } url && url.StartsWith("https://", StringComparison.Ordinal) ? url : null;

    private static DateTimeOffset? Expiry(string? url) =>
        url is not null && ExpirePattern().Match(url) is { Success: true } match
            ? DateTimeOffset.FromUnixTimeSeconds(long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)) : null;

    [GeneratedRegex(@"[?&/]expire[=/](\d{9,11})(?:[/&]|$)")]
    private static partial Regex ExpirePattern();
}
