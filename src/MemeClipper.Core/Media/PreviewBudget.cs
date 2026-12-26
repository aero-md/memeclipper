namespace MemeClipper.Core.Media;

/// <summary>Choisit la hauteur d'une copie locale pour qu'elle tienne dans le cache et sur le disque.</summary>
internal static class PreviewBudget
{
    // Débits larges, son compris : Twitch fait 1,44 Mbit/s en 480p, YouTube moins.
    private static readonly (int Height, double BitsPerSecond)[] Steps = [(480, 1.6e6), (360, 0.8e6), (160, 0.35e6)];
    private const long Reserve = 200L << 20;

    /// <exception cref="ClipException">DiskFull si même la plus petite qualité ne tient pas.</exception>
    public static int ChooseHeight(TimeSpan duration, long cacheBytes, long freeBytes)
    {
        foreach (var (height, rate) in Steps)
        {
            var size = duration.TotalSeconds * rate / 8;
            // Image et son sont d'abord écrits à part, puis réunis : deux fois la place.
            if (size <= cacheBytes && size * 2 + Reserve <= freeBytes) return height;
        }
        var smallest = Steps[^1];
        return duration.TotalSeconds * smallest.BitsPerSecond / 8 * 2 + Reserve <= freeBytes
            ? smallest.Height
            : throw new ClipException(ClipError.DiskFull, $"{freeBytes >> 20} Mo libres");
    }
}
