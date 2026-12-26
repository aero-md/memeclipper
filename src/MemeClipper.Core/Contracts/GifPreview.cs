namespace MemeClipper.Core;

/// <summary>
/// Aperçu GIF en direct : les images de l'extrait sont préparées une fois à l'ouverture,
/// puis chaque réglage relance seulement l'encodage. Le GIF montré est un vrai GIF, pas une simulation.
/// </summary>
public interface IGifPreview : IAsyncDisposable
{
    /// <summary>Durée de l'extrait : les 10 premières secondes du montage au plus.</summary>
    TimeSpan ExcerptDuration { get; }

    TimeSpan TotalDuration { get; }

    /// <summary>
    /// Encode l'extrait. Appels simultanés permis (comparaison des deux encodeurs) ; l'annulation est rapide,
    /// l'interface annule le rendu en cours dès qu'un réglage bouge.
    /// </summary>
    Task<GifPreviewResult> RenderAsync(GifSettings settings, FrameSettings frame, CaptionBands bands, CancellationToken ct);
}

/// <param name="Path">Fichier temporaire à lire dès réception : le moteur ne garde que les 4 derniers rendus, puis rien après la fermeture.</param>
/// <param name="EstimatedTotalBytes">Poids du montage entier : exact si l'extrait le couvre, sinon extrapolé.</param>
public sealed record GifPreviewResult(string Path, long SizeBytes, long EstimatedTotalBytes, int Width, int Height, double Fps);