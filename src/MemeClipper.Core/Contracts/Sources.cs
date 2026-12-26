namespace MemeClipper.Core;

public enum SourcePlatform { YouTube, Twitter, Instagram, TikTok, Twitch }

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

/// <summary>Aperçu prêt à lire : copie locale légère, ou flux distant pour les longues vidéos.</summary>
/// <param name="Path">Fichier local, ou adresse https quand Remote n'est pas null.</param>
/// <param name="Width">Dimensions affichées (rotation et pixels non carrés pris en compte).</param>
/// <param name="Remote">null pour un fichier local.</param>
public sealed record PreviewMedia(string Path, TimeSpan Duration, int Width, int Height, bool HasAudio, RemoteStream? Remote = null);

/// <summary>De quoi ouvrir un flux distant. Les adresses sont signées et contiennent l'IP : jamais journalisées, affichées ni enregistrées.</summary>
/// <param name="AudioUrl">Piste audio séparée, à la même origine de temps ; null si le son est dans Path.</param>
/// <param name="Headers">En-têtes HTTP à envoyer pour les deux adresses.</param>
/// <param name="ExpiresAt">Au-delà, rappeler PreparePreviewAsync ; null si inconnu.</param>
public sealed record RemoteStream(string? AudioUrl, IReadOnlyDictionary<string, string> Headers, DateTimeOffset? ExpiresAt);

public enum CookieSourceKind { None, Browser, File }

/// <param name="Value">Nom yt-dlp du navigateur (« firefox », « edge »…) ou chemin du cookies.txt.</param>
public sealed record CookieSource(CookieSourceKind Kind, string? Value)
{
    public static CookieSource None { get; } = new(CookieSourceKind.None, null);
}