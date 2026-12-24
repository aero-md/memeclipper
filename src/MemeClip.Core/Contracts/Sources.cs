namespace MemeClip.Core;

public enum SourcePlatform { YouTube, Twitter, Instagram }

/// <summary>Une vidéo trouvée derrière un lien. Un post ou une story peut en contenir plusieurs.</summary>
/// <param name="Id">Unique et stable pour (lien, position) ; sert de clé de cache.</param>
/// <param name="PlaylistIndex">Position (à partir de 1) quand le lien contient plusieurs vidéos, sinon null.</param>
/// <param name="Width">0 si inconnu avant l'aperçu.</param>
/// <param name="AvailableHeights">Hauteurs proposées par la plateforme, décroissantes ; vide si inconnues.</param>
public sealed record SourceVideo(
    string Id,
    SourcePlatform Platform,
    string Url,
    int? PlaylistIndex,
    string Title,
    string? Author,
    TimeSpan Duration,
    int Width,
    int Height,
    bool HasAudio,
    string? ThumbnailUrl,
    IReadOnlyList<int> AvailableHeights);

/// <summary>Copie locale légère, prête à lire. Durée et dimensions mesurées sur le fichier.</summary>
/// <param name="Width">Dimensions affichées (rotation et pixels non carrés pris en compte).</param>
public sealed record PreviewMedia(string Path, TimeSpan Duration, int Width, int Height, bool HasAudio);

public enum CookieSourceKind { None, Browser, File }

/// <param name="Value">Nom yt-dlp du navigateur (« firefox », « edge »…) ou chemin du cookies.txt.</param>
public sealed record CookieSource(CookieSourceKind Kind, string? Value)
{
    public static CookieSource None { get; } = new(CookieSourceKind.None, null);
}