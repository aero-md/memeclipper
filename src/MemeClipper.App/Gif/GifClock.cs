using System.Diagnostics;

namespace MemeClipper.App.Gif;

/// <summary>Temps commun à tous les GIF affichés : deux rendus comparés montrent toujours le même instant.</summary>
public sealed class GifClock
{
    private readonly long _origin = Stopwatch.GetTimestamp();

    /// <summary>Durée de la boucle : celle du plus long des GIF affichés.</summary>
    public double Loop { get; set; } = 1;

    public double Now => Stopwatch.GetElapsedTime(_origin).TotalSeconds % Loop;
}
