using System.Globalization;
using System.Text.RegularExpressions;

namespace MemeClipper.Core.Tools;

/// <param name="Executables">Seuls fichiers pris dans l'archive ; un seul et pas d'archive pour yt-dlp.</param>
/// <param name="ApproximateSize">Poids dans la barre de progression, avant de connaître la vraie taille.</param>
internal sealed partial record ToolPackage(
    string Name, string[] Executables, string AssetUrl, string ChecksumUrl, long ApproximateSize)
{
    public string AssetName => AssetUrl[(AssetUrl.LastIndexOf('/') + 1)..];
    public bool IsArchive => AssetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    public static ToolPackage YtDlp { get; } = new("yt-dlp", ["yt-dlp.exe"],
        "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe",
        "https://github.com/yt-dlp/yt-dlp/releases/latest/download/SHA2-256SUMS", 24_000_000);

    public static ToolPackage FFmpeg { get; } = new("ffmpeg", ["ffmpeg.exe", "ffprobe.exe"],
        "https://github.com/yt-dlp/FFmpeg-Builds/releases/latest/download/ffmpeg-master-latest-win64-gpl.zip",
        "https://github.com/yt-dlp/FFmpeg-Builds/releases/latest/download/checksums.sha256", 206_000_000);

    public static ToolPackage Deno { get; } = new("deno", ["deno.exe"],
        "https://github.com/denoland/deno/releases/latest/download/deno-x86_64-pc-windows-msvc.zip",
        "https://github.com/denoland/deno/releases/latest/download/deno-x86_64-pc-windows-msvc.zip.sha256sum", 44_000_000);

    public static IReadOnlyList<ToolPackage> All { get; } = [YtDlp, FFmpeg, Deno];

    /// <summary>Refuse les versions trop vieilles : elles seraient trouvées dans le PATH puis échoueraient plus tard.</summary>
    public static bool IsVersionUsable(string executable, string versionOutput)
    {
        switch (executable)
        {
            case "yt-dlp.exe":
                // --js-runtimes date de la 2025.11.12.
                return YtDlpVersion().Match(versionOutput) is { Success: true } date
                       && string.CompareOrdinal(date.Value, "2025.11.12") >= 0;
            case "deno.exe":
                return DenoVersion().Match(versionOutput) is { Success: true } deno && int.Parse(deno.Groups[1].Value) >= 2;
            default:
                if (executable == "ffmpeg.exe" && !versionOutput.Contains("--enable-libx264", StringComparison.Ordinal)) return false;
                var release = FFmpegVersion().Match(versionOutput);
                // Les builds de développement (N-12345-g…) n'ont pas de numéro et sont récents.
                return versionOutput.Contains(" version ", StringComparison.Ordinal)
                       && (!release.Success || int.Parse(release.Groups[1].Value) >= 7);
        }
    }

    /// <summary>La version de yt-dlp est sa date de sortie.</summary>
    public static bool IsDownloaderOutdated(string versionOutput, DateTime today) =>
        YtDlpVersion().Match(versionOutput) is { Success: true } date
        && DateTime.TryParseExact(date.Value, "yyyy.MM.dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var released)
        && today - released > TimeSpan.FromDays(30);

    /// <summary>Lit « hash  nom » ou la sortie de Get-FileHash (deno).</summary>
    public static string? FindSha256(string text, string assetName)
    {
        foreach (var line in text.Split('\n'))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[1].TrimStart('*') == assetName && Sha256().IsMatch(parts[0]))
                return parts[0].ToLowerInvariant();
        }
        var single = Sha256().Matches(text);
        return single.Count == 1 && text.Contains(assetName, StringComparison.Ordinal)
               && text.Contains("SHA256", StringComparison.OrdinalIgnoreCase)
            ? single[0].Value.ToLowerInvariant()
            : null;
    }

    [GeneratedRegex(@"^\d{4}\.\d{2}\.\d{2}", RegexOptions.Multiline)]
    private static partial Regex YtDlpVersion();

    [GeneratedRegex(@"^deno (\d{1,4})\.", RegexOptions.Multiline)]
    private static partial Regex DenoVersion();

    [GeneratedRegex(@" version n?(\d{1,4})\.")]
    private static partial Regex FFmpegVersion();

    [GeneratedRegex(@"\b[0-9a-fA-F]{64}\b")]
    private static partial Regex Sha256();
}
