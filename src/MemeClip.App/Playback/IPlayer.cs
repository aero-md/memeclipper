namespace MemeClip.App.Playback;

/// <summary>Ce que l'éditeur attend du lecteur. Tout se passe sur le thread de l'interface.</summary>
public interface IPlayer
{
    event Action? MediaLoaded;
    event Action<string>? MediaFailed;
    event Action? PositionChanged;
    event Action? PausedChanged;
    event Action? Ended;

    double Position { get; }
    bool IsPaused { get; }

    /// <summary>Durée d'une image, en secondes.</summary>
    double FrameDuration { get; }

    void Load(string path);
    void Play();
    void Pause();
    void Step(int direction);

    /// <param name="exact">false pendant un glissé (image clé, rapide), true au relâchement.</param>
    void Seek(double seconds, bool exact);

    /// <param name="gain">Gain linéaire de 0 à 3, comme dans le contrat d'export.</param>
    void SetGain(double gain);
    void SetMuted(bool muted);
}
