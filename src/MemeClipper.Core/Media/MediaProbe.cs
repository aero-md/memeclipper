using System.Globalization;
using System.Text.Json;
using MemeClipper.Core.Processes;

namespace MemeClipper.Core.Media;

/// <param name="Start">Horodatage du début du fichier, point zéro de « ffmpeg -ss ».</param>
/// <param name="VideoIndex">Index absolu du flux, -1 si absent. Une pochette n'est pas une vidéo.</param>
/// <param name="Matrix">Matrice de couleur annoncée, au nom ffmpeg ; null si la vidéo n'en dit rien.</param>
/// <param name="StoredWidth">Dimensions après rotation mais avant correction des pixels non carrés.</param>
internal sealed record MediaInfo(
    double Start, double Duration, int VideoIndex, int AudioIndex,
    int StoredWidth, int StoredHeight, double PixelRatio, FrameRate Rate, int Channels = 2, string? Matrix = null)
{
    public bool HasVideo => VideoIndex >= 0;
    public bool HasAudio => AudioIndex >= 0;
    public double DisplayWidth => StoredWidth * PixelRatio;
    public double DisplayHeight => StoredHeight;
}

internal readonly record struct FrameRate(int Numerator, int Denominator)
{
    public double Value => (double)Numerator / Denominator;
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Numerator}/{Denominator}");
}

/// <summary>Fichier local dont on connaît la place dans la vidéo source.</summary>
/// <param name="Origin">Temps source correspondant au début du fichier.</param>
/// <param name="FrameTimes">Temps source des images, croissants.</param>
/// <param name="End">Fin de la dernière image, en temps source.</param>
internal sealed record MediaPart(string Path, MediaInfo Info, double Origin, double[] FrameTimes, double End, bool StartsOnKeyframe);

internal sealed class MediaProbe(string ffprobe)
{
    private const string InfoEntries =
        "format=start_time,duration:stream=index,codec_type,channels,width,height,sample_aspect_ratio,r_frame_rate,avg_frame_rate,color_space"
        + ":stream_disposition=attached_pic:stream_side_data=rotation";

    public async Task<MediaInfo> InspectAsync(string path, CancellationToken ct)
    {
        var json = await RunAsync(
            ["-v", "error", "-show_entries", InfoEntries, "-of", "json", "-i", path], ct).ConfigureAwait(false);
        return Parse(json);
    }

    /// <summary>Ouvre un flux distant et y saute au milieu : un flux qui s'ouvre sans se laisser parcourir ne sert à rien ici.</summary>
    public async Task<MediaInfo?> InspectRemoteAsync(string url, IReadOnlyDictionary<string, string> headers, TimeSpan duration, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            var json = await RunAsync(
                ["-v", "error", "-rw_timeout", "10000000", "-headers", string.Concat(headers.Select(h => $"{h.Key}: {h.Value}\r\n")),
                 "-read_intervals", string.Create(CultureInfo.InvariantCulture, $"{duration.TotalSeconds / 2:0}%+#20"),
                 "-show_entries", InfoEntries + ":packet=pts_time", "-of", "json", "-i", url], limit.Token).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("packets", out var packets) && packets.GetArrayLength() > 0 ? Parse(json) : null;
        }
        catch (ClipException e) when (e.Code == ClipError.Internal) { return null; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
    }

    /// <summary>Vidéo prise en entier : lister les images d'un fichier de plusieurs heures ne servirait à rien.</summary>
    public async Task<MediaPart> InspectWholeAsync(string path, CancellationToken ct)
    {
        var info = await InspectAsync(path, ct).ConfigureAwait(false);
        if (!info.HasVideo) throw new ClipException(ClipError.NoVideo);
        return info.Duration > 0
            ? new(path, info, 0, [0], info.Duration, true)
            : await InspectPartAsync(path, keepsSourceTime: false, ct).ConfigureAwait(false);
    }

    /// <param name="keepsSourceTime">true si les horodatages du fichier sont ceux de la source (extrait), false s'il repart de zéro.</param>
    public async Task<MediaPart> InspectPartAsync(string path, bool keepsSourceTime, CancellationToken ct)
    {
        var info = await InspectAsync(path, ct).ConfigureAwait(false);
        if (!info.HasVideo) throw new ClipException(ClipError.NoVideo);
        var frames = new List<(double Time, double Duration, bool Key)>();
        await RunAsync(
            ["-v", "error", "-select_streams", info.VideoIndex.ToString(CultureInfo.InvariantCulture),
             "-show_entries", "packet=pts_time,duration_time,flags", "-of", "compact=p=0", "-i", path], ct,
            line => { if (ParsePacket(line) is { } frame) frames.Add(frame); }).ConfigureAwait(false);
        var origin = keepsSourceTime ? info.Start : 0;
        if (frames.Count == 0) throw new ClipException(ClipError.NoVideo);
        var startsOnKeyframe = frames[0].Key;
        frames.Sort((a, b) => a.Time.CompareTo(b.Time));
        var last = frames[^1];
        var shift = origin - info.Start;
        return new(path, info, origin, [.. frames.Select(f => f.Time + shift)],
            last.Time + shift + (last.Duration > 0 ? last.Duration : 1 / info.Rate.Value), startsOnKeyframe);
    }

    internal static MediaInfo Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        JsonElement? video = null, audio = null;
        foreach (var stream in root.TryGetProperty("streams", out var all) ? all.EnumerateArray() : default)
        {
            var type = Text(stream, "codec_type");
            if (type == "audio") audio ??= stream;
            else if (type == "video" && !(stream.TryGetProperty("disposition", out var d)
                                          && d.TryGetProperty("attached_pic", out var cover) && cover.GetInt32() == 1))
                video ??= stream;
        }

        root.TryGetProperty("format", out var format);
        double start = Seconds(format, "start_time") ?? 0, duration = Seconds(format, "duration") ?? 0;
        var audioIndex = audio?.GetProperty("index").GetInt32() ?? -1;
        var channels = audio is { } sound && sound.TryGetProperty("channels", out var count) ? count.GetInt32() : 2;
        if (video is not { } v) return new(start, duration, -1, audioIndex, 0, 0, 1, new(30, 1));

        int width = v.GetProperty("width").GetInt32(), height = v.GetProperty("height").GetInt32();
        var pixel = Ratio(Text(v, "sample_aspect_ratio"), ':') is { } sar ? (double)sar.Item1 / sar.Item2 : 1;
        if (v.TryGetProperty("side_data_list", out var sides)
            && sides.EnumerateArray().Any(s => s.TryGetProperty("rotation", out var r) && Math.Abs(r.GetDouble()) % 180 is > 45 and < 135))
            (width, height, pixel) = (height, width, 1 / pixel);
        return new(start, duration, v.GetProperty("index").GetInt32(), audioIndex, width, height, pixel,
            ChooseRate(Ratio(Text(v, "r_frame_rate"), '/'), Ratio(Text(v, "avg_frame_rate"), '/')), channels,
            Text(v, "color_space") is { } matrix and not ("unknown" or "reserved") ? matrix : null);
    }

    /// <summary>r_frame_rate est exact sur une cadence fixe, mais délirant (90000…) sur une cadence variable.</summary>
    internal static FrameRate ChooseRate((int, int)? real, (int, int)? average)
    {
        var mean = average is { } a ? (double)a.Item1 / a.Item2 : 0;
        if (real is { } r && (double)r.Item1 / r.Item2 is var value and >= 1 and <= 60.5 && (mean <= 0 || value <= mean * 2.1))
            return new(r.Item1, r.Item2);
        if (mean <= 0) return new(30, 1);
        return mean > 60 ? new(60, 1) : new((int)Math.Round(Math.Max(1, mean) * 1000), 1000);
    }

    private static (double Time, double Duration, bool Key)? ParsePacket(string line)
    {
        double? time = null;
        double duration = 0;
        var flags = "";
        foreach (var field in line.Trim().Split('|'))
        {
            var cut = field.IndexOf('=');
            if (cut < 0) continue;
            var value = field[(cut + 1)..];
            switch (field[..cut])
            {
                case "pts_time": time = Parse(value); break;
                case "duration_time": duration = Parse(value) ?? 0; break;
                case "flags": flags = value; break;
            }
        }
        // D : image jamais affichée.
        return time is { } t && !flags.Contains('D') ? (t, duration, flags.Contains('K')) : null;

        static double? Parse(string s) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private async Task<string> RunAsync(string[] arguments, CancellationToken ct, Action<string>? onLine = null)
    {
        var result = await ProcessRunner.RunAsync(new(ffprobe, arguments) { OnOutputLine = onLine }, ct).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.Output : throw Failures.FromEncoder(result.ErrorTail);
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? Seconds(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object
        && double.TryParse(Text(e, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static (int, int)? Ratio(string? text, char separator) =>
        text?.Split(separator) is [var n, var d] && int.TryParse(n, CultureInfo.InvariantCulture, out var a)
        && int.TryParse(d, CultureInfo.InvariantCulture, out var b) && a > 0 && b > 0 ? (a, b) : null;
}
