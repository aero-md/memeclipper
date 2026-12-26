using MemeClipper.Core;

namespace MemeClipper.App.Playback;

/// <summary>Ce que l'éditeur attend du lecteur. Tout se passe sur le thread de l'interface.</summary>
public interface IPlayer
{
    event Action? MediaLoaded;
    event Action<string>? MediaFailed;
    event Action? PositionChanged;
    event Action? PausedChanged;
    event Action? Ended;
    event Action? WaitingChanged;

    double Position { get; }
    bool IsPaused { get; }

    /// <summary>Durée d'une image, en secondes.</summary>
    double FrameDuration { get; }

    /// <summary>L'image demandée n'est pas encore là : ouverture, recherche ou tampon vide.</summary>
    bool IsWaiting { get; }

    /// <summary>Augmente à chaque image arrivée après une ouverture ou une recherche.</summary>
    int Arrivals { get; }

    /// <summary>Remplace la vidéo en cours, en pause à la position donnée.</summary>
    void Load(PreviewMedia media, double start);
    void Play();
    void Pause();
    void Step(int direction);

    /// <param name="exact">false pendant un glissé (image clé, rapide), true au relâchement.</param>
    void Seek(double seconds, bool exact);

    /// <param name="gain">Gain linéaire de 0 à 3, comme dans le contrat d'export.</param>
    void SetGain(double gain);
    void SetMuted(bool muted);

    /// <summary>Vitesse de lecture ; la hauteur du son ne change pas.</summary>
    void SetSpeed(double speed);

    /// <summary>Avance du son sur l'image, en temps de la vidéo. L'augmenter en lecture tient l'image jusqu'à ce que le son ait pris cette avance.</summary>
    void SetSoundLead(double seconds);
}
