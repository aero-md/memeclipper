using System.IO.Pipelines;
using MemeClipper.Core.Processes;

namespace MemeClipper.Core.Media;

/// <summary>D'où viennent les images du GIF : le montage, ou des images déjà prêtes (aperçu).</summary>
/// <param name="Ready">Fichier y4m contenant déjà le résultat de Filter ; null pour repartir du montage.</param>
internal sealed record GifPictures(IReadOnlyList<SegmentCut> Cuts, BandImages Bands, GifShape Shape, string Filter, string? Ready = null)
{
    /// <summary>Le fond d'une bande est noir ou blanc : ces deux couleurs doivent alors survivre à la réduction de palette.</summary>
    public bool HasBands => Bands.All.Any();

    public static GifPictures Create(IReadOnlyList<SegmentCut> cuts, FrameSettings frame, GifSettings gif, BandImages bands)
    {
        var shape = GifPlan.Shape(cuts, frame, gif, bands);
        return new(cuts, bands, shape, GifPlan.Filter(cuts, frame, shape, bands));
    }
}

internal sealed class GifRenderer(string ffmpeg, string gifski)
{
    private const int PipeBytes = 8 << 20;

    // y4m ne transporte pas la matrice : la redire évite que ffmpeg la devine d'après la taille.
    private const string Tagged = "setparams=colorspace=bt709:range=tv";
    private const string ToRgb = "scale=flags=accurate_rnd+full_chroma_int,format=bgra";

    /// <summary>gifski.exe est livré avec l'appli, il ne s'installe pas.</summary>
    public static string DefaultGifski => Path.Combine(AppContext.BaseDirectory, "gifski.exe");

    public void CheckEncoder(GifEncoder encoder)
    {
        if (encoder == GifEncoder.Gifski && !File.Exists(gifski)) throw new ClipException(ClipError.ToolsMissing, "gifski");
    }

    public async Task<GifFile> RenderAsync(GifPictures pictures, GifSettings gif, string output, string workFolder, Action<double> progress, CancellationToken ct)
    {
        CheckEncoder(gif.Encoder);
        await (gif.Encoder == GifEncoder.Gifski
            ? GifskiAsync(pictures, gif.Compression, output, workFolder, progress, ct)
            : PaletteAsync(pictures, gif.Compression, output, workFolder, progress, ct)).ConfigureAwait(false);
        return GifFile.Finish(Path.Combine(workFolder, output), pictures.Shape.Duration);
    }

    /// <summary>Écrit les images finales dans un fichier, relu ensuite par les deux encodeurs.</summary>
    public async Task WritePicturesAsync(GifPictures pictures, string path, string workFolder, CancellationToken ct)
    {
        var arguments = await PictureArgumentsAsync(pictures, workFolder, ct).ConfigureAwait(false);
        Check(await ProcessRunner.RunAsync(new(ffmpeg, [.. arguments, path]) { WorkingDirectory = workFolder }, ct).ConfigureAwait(false));
    }

    private static async Task<string[]> PictureArgumentsAsync(GifPictures pictures, string workFolder, CancellationToken ct) =>
    [
        "-hide_banner", "-nostdin", "-y", "-v", "error", "-nostats",
        .. EncoderArguments.Inputs(pictures.Cuts, pictures.Bands, pictures.Cuts[0].Part.Info.Rate, workFolder),
        .. await EncoderArguments.FilterAsync(pictures.Filter, workFolder, ct).ConfigureAwait(false),
        "-map", "[v]", "-strict", "-1", "-f", "yuv4mpegpipe",
    ];

    private async Task GifskiAsync(GifPictures pictures, int compression, string output, string workFolder, Action<double> progress, CancellationToken ct)
    {
        var shape = pictures.Shape;
        // Dimensions imposées : sinon gifski réduit de lui-même vers 800x600.
        string[] arguments =
        [
            "--quiet", "--y4m-color-override", "bt709", "--repeat", "0", "--fps", ExportPlan.N(shape.Rate.Value),
            "--width", ExportPlan.N(shape.Width), "--height", ExportPlan.N(shape.Height),
            .. GifPlan.GifskiArguments(compression),
            .. pictures.HasBands ? (string[])["--fixed-color", "000000", "--fixed-color", "FFFFFF"] : [], "--output", output, pictures.Ready ?? "-",
        ];
        if (pictures.Ready is not null)
        {
            Check(await ProcessRunner.RunAsync(new(gifski, arguments) { WorkingDirectory = workFolder }, ct).ConfigureAwait(false));
            return;
        }

        var source = await PictureArgumentsAsync(pictures, workFolder, ct).ConfigureAwait(false);
        var pipe = new Pipe(new(pauseWriterThreshold: PipeBytes, resumeWriterThreshold: PipeBytes / 2, minimumSegmentSize: 1 << 18));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var refused = false;
        var decoding = StopOnFailure(ProcessRunner.RunAsync(new(ffmpeg, [.. source, "pipe:1"])
        {
            WorkingDirectory = workFolder,
            ReadOutput = async (stream, token) =>
            {
                try
                {
                    for (long done = 0;;)
                    {
                        var read = await stream.ReadAsync(pipe.Writer.GetMemory(1 << 18), token).ConfigureAwait(false);
                        if (read == 0) break;
                        pipe.Writer.Advance(read);
                        progress((double)(done += read) / shape.RawBytes);
                        if ((await pipe.Writer.FlushAsync(token).ConfigureAwait(false)).IsCompleted)
                        {
                            refused = true;
                            break;
                        }
                    }
                }
                finally { await pipe.Writer.CompleteAsync().ConfigureAwait(false); }
            },
        }, stop.Token));
        var encoding = StopOnFailure(ProcessRunner.RunAsync(new(gifski, arguments)
        {
            WorkingDirectory = workFolder,
            WriteInput = async (stream, token) =>
            {
                try { await pipe.Reader.CopyToAsync(stream, token).ConfigureAwait(false); }
                finally { await pipe.Reader.CompleteAsync().ConfigureAwait(false); }
            },
        }, stop.Token));
        await Task.WhenAll(decoding, encoding).ConfigureAwait(false);
        // Si gifski a fermé le tuyau, l'erreur d'ffmpeg n'en est que la conséquence.
        if (!refused) Check(await decoding.ConfigureAwait(false));
        Check(await encoding.ConfigureAwait(false));

        // Un lancement raté (exe bloqué, par exemple) laisserait l'autre processus attendre pour toujours.
        async Task<ProcessResult> StopOnFailure(Task<ProcessResult> task)
        {
            try { return await task.ConfigureAwait(false); }
            catch
            {
                await stop.CancelAsync().ConfigureAwait(false);
                throw;
            }
        }
    }

    /// <summary>Deux passes : un seul graphe garderait toutes les images en mémoire le temps de calculer la palette.</summary>
    private async Task PaletteAsync(GifPictures pictures, int compression, string output, string workFolder, Action<double> progress, CancellationToken ct)
    {
        var (smooth, generate, use) = GifPlan.PaletteOptions(compression);
        var palette = $"palette-{Guid.NewGuid():N}.raw";
        var seconds = pictures.Shape.Frames / pictures.Shape.Rate.Value;
        string[] inputs = pictures.Ready is { } ready
            ? ["-i", ready]
            : [.. EncoderArguments.Inputs(pictures.Cuts, pictures.Bands, pictures.Cuts[0].Part.Info.Rate, workFolder)];
        var graph = $"{(pictures.Ready is null ? pictures.Filter + ";[v]" : "[0:v]")}{Tagged},{smooth},{ToRgb}";
        var paletteInput = pictures.Ready is null ? pictures.Cuts.Count + pictures.Bands.All.Count() : 1;
        try
        {
            // La palette ne sort qu'à la fin : c'est la copie jetée qui fait avancer « -progress ».
            await RunAsync([.. inputs], $"{graph},split[pictures][out];[pictures]palettegen={generate}[palette]",
                ["-f", "null", "-", "-map", "[palette]", "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "bgra", palette], f => progress(0.4 * f)).ConfigureAwait(false);
            if (pictures.HasBands) await PinBlackAndWhiteAsync(Path.Combine(workFolder, palette), ct).ConfigureAwait(false);
            await RunAsync([.. inputs, "-f", "rawvideo", "-pixel_format", "bgra", "-video_size", "16x16", "-i", palette], $"{graph}[pictures];[pictures][{paletteInput}:v]paletteuse={use}[out]",
                ["-loop", "0", "-f", "gif", output], f => progress(0.4 + 0.6 * f)).ConfigureAwait(false);
        }
        finally { WorkFolder.TryDelete(Path.Combine(workFolder, palette)); }

        async Task RunAsync(string[] sources, string filter, string[] target, Action<double> onProgress) =>
            Check(await ProcessRunner.RunAsync(new(ffmpeg,
            [
                .. EncoderArguments.Common, .. sources, .. await EncoderArguments.FilterAsync(filter, workFolder, ct).ConfigureAwait(false),
                "-map", "[out]", .. target,
            ])
            {
                WorkingDirectory = workFolder,
                OnOutputLine = EncoderArguments.Progress(seconds, onProgress),
            }, ct).ConfigureAwait(false));
    }

    /// <summary>palettegen fait des moyennes : avec peu de couleurs, le blanc d'une bande deviendrait un gris très clair.</summary>
    private static async Task PinBlackAndWhiteAsync(string path, CancellationToken ct)
    {
        var palette = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        foreach (byte target in (byte[])[0, 255])
        {
            var nearest = Enumerable.Range(0, palette.Length / 4).Where(i => palette[i * 4 + 3] == 255)
                .MinBy(i => palette.AsSpan(i * 4, 3).ToArray().Sum(v => (v - target) * (v - target)));
            palette.AsSpan(nearest * 4, 3).Fill(target);
        }
        await File.WriteAllBytesAsync(path, palette, ct).ConfigureAwait(false);
    }

    private static void Check(ProcessResult result)
    {
        if (result.ExitCode != 0) throw Failures.FromEncoder(result.ErrorTail);
    }
}
