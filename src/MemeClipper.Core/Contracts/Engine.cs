namespace MemeClipper.Core;

public enum WorkStage { InstallingTools, Downloading, Encoding, Finalizing }

/// <param name="Fraction">De 0 à 1 sur l'ensemble de l'opération, jamais décroissant ; null si indéterminé.</param>
/// <param name="Detail">Texte technique court et facultatif (« 12 Mo / 40 Mo », nom d'outil). Pas une phrase d'interface.</param>
public sealed record WorkProgress(WorkStage Stage, double? Fraction, string? Detail = null);

public interface IClipEngine
{
    CookieSource Cookies { get; set; }

    /// <summary>Lit les métadonnées, sans télécharger. Rend au moins une vidéo ou lève ClipException.</summary>
    Task<IReadOnlyList<SourceVideo>> ResolveAsync(string url, CancellationToken ct);

    /// <summary>Prépare l'aperçu : copie légère (téléchargée ou reprise du cache), ou flux distant si la vidéo est longue.</summary>
    /// <param name="allowRemote">false : l'interface n'a pas pu lire le flux, il faut une copie locale.</param>
    Task<PreviewMedia> PreparePreviewAsync(SourceVideo source, IProgress<WorkProgress>? progress, CancellationToken ct, bool allowRemote = true);

    /// <summary>Récupère les passages en bonne qualité et produit le MP4. Rien ne reste à OutputPath en cas d'échec ou d'annulation.</summary>
    Task<ExportResult> ExportAsync(ExportRequest request, IProgress<WorkProgress>? progress, CancellationToken ct);

    /// <summary>Récupère l'extrait et ouvre un aperçu GIF. À rouvrir si la source ou les passages changent, pas pour un réglage.</summary>
    /// <param name="segments">Vide = toute la vidéo.</param>
    Task<IGifPreview> OpenGifPreviewAsync(SourceVideo source, IReadOnlyList<ClipSegment> segments, IProgress<WorkProgress>? progress, CancellationToken ct);
}

public interface IToolchain
{
    /// <summary>true si yt-dlp, ffmpeg, ffprobe et deno sont tous utilisables.</summary>
    Task<bool> IsReadyAsync(CancellationToken ct);

    /// <summary>Installe ce qui manque dans le dossier de l'appli, sans droits administrateur.</summary>
    Task InstallAsync(IProgress<WorkProgress>? progress, CancellationToken ct);

    /// <summary>true si le yt-dlp utilisé a plus de 30 jours : il marche encore, mais les plateformes ont pu changer.</summary>
    Task<bool> IsDownloaderOutdatedAsync(CancellationToken ct);

    /// <summary>Met à jour yt-dlp (les plateformes changent souvent).</summary>
    Task UpdateDownloaderAsync(IProgress<WorkProgress>? progress, CancellationToken ct);
}

public enum ClipError
{
    UnsupportedUrl, NoVideo, LoginRequired, CookiesUnreadable, Unavailable, Blocked,
    LiveNotSupported, RateLimited, Network, ToolsMissing, DiskFull, OutputNotWritable, Internal,
}

/// <summary>Seule exception (avec OperationCanceledException) qui sort du moteur. L'interface traduit Code en phrase.</summary>
/// <param name="details">Fin de la sortie d'erreur de l'outil, pour un volet « détails ». Jamais de cookies dedans.</param>
public sealed class ClipException(ClipError code, string? details = null, Exception? inner = null)
    : Exception(details ?? code.ToString(), inner)
{
    public ClipError Code { get; } = code;
    public string? Details { get; } = details;
}