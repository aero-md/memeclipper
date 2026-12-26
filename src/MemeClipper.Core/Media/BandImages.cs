using System.Buffers.Binary;
using System.Security.Cryptography;

namespace MemeClipper.Core.Media;

/// <param name="Path">Copie dans le dossier de travail, nommée d'après son contenu.</param>
internal sealed record BandImage(string Path, double HeightRatio);

/// <summary>Bandes vérifiées et copiées : l'interface peut réécrire ses PNG dès que l'appel est parti.</summary>
internal sealed record BandImages(BandImage? Top, BandImage? Bottom)
{
    private const long MaxBytes = 64 << 20;
    private static ReadOnlySpan<byte> Signature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    public static BandImages None { get; } = new(null, null);

    public IEnumerable<BandImage> All => new[] { Top, Bottom }.OfType<BandImage>();

    public static async Task<BandImages> LoadAsync(CaptionBands? bands, string folder, CancellationToken ct) => bands is null
        ? None
        : new(await LoadAsync(bands.Top, folder, ct).ConfigureAwait(false), await LoadAsync(bands.Bottom, folder, ct).ConfigureAwait(false));

    private static async Task<BandImage?> LoadAsync(CaptionBand? band, string folder, CancellationToken ct)
    {
        if (band is null) return null;
        if (!(band.HeightRatio is >= 0.05 and <= 1)) throw Invalid("hauteur hors bornes");
        byte[] bytes;
        try
        {
            if (new FileInfo(band.ImagePath).Length > MaxBytes) throw Invalid("image trop lourde");
            bytes = await File.ReadAllBytesAsync(band.ImagePath, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new ClipException(ClipError.Internal, "bande : image introuvable ou illisible", e);
        }
        if (!IsCompletePng(bytes)) throw Invalid("PNG illisible");

        var path = Path.Combine(folder, $"band-{Convert.ToHexStringLower(SHA256.HashData(bytes))[..32]}.png");
        if (File.Exists(path)) return new(path, band.HeightRatio);
        var temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        await File.WriteAllBytesAsync(temporary, bytes, ct).ConfigureAwait(false);
        try { File.Move(temporary, path); }
        // Un autre rendu vient de poser la même image.
        catch (IOException) when (File.Exists(path)) { File.Delete(temporary); }
        return new(path, band.HeightRatio);
    }

    /// <summary>Un PNG tronqué ne se verrait qu'après le téléchargement, avec un message d'ffmpeg.</summary>
    private static bool IsCompletePng(ReadOnlySpan<byte> bytes)
    {
        if (!bytes.StartsWith(Signature)) return false;
        for (var rest = bytes[8..]; rest.Length >= 12;)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(rest);
            if (rest.Slice(4, 4).SequenceEqual("IEND"u8)) return true;
            if (length > rest.Length - 12) return false;
            rest = rest[(int)(length + 12)..];
        }
        return false;
    }

    private static ClipException Invalid(string details) => new(ClipError.Internal, "bande : " + details);
}
