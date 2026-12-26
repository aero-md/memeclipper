namespace MemeClipper.Core.Tools;

internal sealed record ToolPaths(string YtDlp, string FFmpeg, string FFprobe, string Deno);

/// <summary>Ce que le moteur attend d'une toolchain en plus du contrat public.</summary>
internal interface IToolLocator
{
    /// <exception cref="ClipException">ToolsMissing si un outil manque.</exception>
    Task<ToolPaths> LocateAsync(CancellationToken ct);
}
