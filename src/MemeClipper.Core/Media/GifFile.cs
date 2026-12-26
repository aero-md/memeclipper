using System.Buffers.Binary;

namespace MemeClipper.Core.Media;

/// <summary>Ce qu'un GIF annonce vraiment, relu bloc par bloc sans décoder les images.</summary>
/// <param name="Loops">0 = boucle infinie, null = joué une seule fois.</param>
/// <param name="LastDelayAt">Position du délai de la dernière image, 0 s'il n'y en a pas.</param>
/// <param name="FirstFrameEnd">Octets jusqu'à la fin de la première image, en-tête compris.</param>
internal sealed record GifFile(int Width, int Height, int Frames, TimeSpan Duration, int? Loops, long FirstFrameEnd, long LastDelayAt, long Size)
{
    public static GifFile Read(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        using var reader = new BinaryReader(file);
        try
        {
            if (!reader.ReadBytes(6).AsSpan().StartsWith("GIF8"u8)) throw Broken();
            int width = reader.ReadUInt16(), height = reader.ReadUInt16();
            SkipPalette(reader.ReadByte());
            file.Seek(2, SeekOrigin.Current);

            int frames = 0;
            int? loops = null;
            long centiseconds = 0, first = 0, lastDelay = 0;
            while (true)
            {
                switch (reader.ReadByte())
                {
                    case 0x3B:
                        return new(width, height, frames, TimeSpan.FromMilliseconds(centiseconds * 10), loops, first, lastDelay, file.Length);
                    case 0x2C:
                        file.Seek(8, SeekOrigin.Current);
                        var flags = reader.ReadByte();
                        if ((flags & 0x80) != 0) file.Seek(3 << ((flags & 7) + 1), SeekOrigin.Current);
                        file.Seek(1, SeekOrigin.Current);
                        SkipBlocks();
                        if (frames++ == 0) first = file.Position;
                        break;
                    case 0x21:
                        var label = reader.ReadByte();
                        var block = reader.ReadBytes(reader.ReadByte());
                        if (label == 0xF9)
                        {
                            centiseconds += BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(1));
                            lastDelay = file.Position - block.Length + 1;
                        }
                        if (label == 0xFF && block.AsSpan().SequenceEqual("NETSCAPE2.0"u8))
                        {
                            var data = reader.ReadBytes(reader.ReadByte());
                            loops = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(1));
                        }
                        SkipBlocks();
                        break;
                    default: throw Broken();
                }
            }

            void SkipPalette(byte flags)
            {
                // Couleur de fond et rapport de pixels passent avant la palette globale.
                if ((flags & 0x80) == 0) return;
                file.Seek(3 << ((flags & 7) + 1), SeekOrigin.Current);
            }

            void SkipBlocks()
            {
                while (reader.ReadByte() is var length and > 0) file.Seek(length, SeekOrigin.Current);
            }
        }
        catch (Exception e) when (e is EndOfStreamException or ArgumentOutOfRangeException) { throw Broken(); }
    }

    /// <summary>
    /// Un nombre entier d'images tombe rarement sur la durée voulue : la dernière prend la différence,
    /// sinon une boucle courte à basse cadence gagnerait ou perdrait jusqu'à un dixième de seconde.
    /// </summary>
    public static GifFile Finish(string path, TimeSpan duration)
    {
        var gif = Read(path);
        var missing = (int)Math.Round((duration - gif.Duration).TotalMilliseconds / 10);
        if (missing == 0 || gif.LastDelayAt == 0) return gif;
        using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        Span<byte> bytes = stackalloc byte[2];
        file.Position = gif.LastDelayAt;
        file.ReadExactly(bytes);
        int before = BinaryPrimitives.ReadUInt16LittleEndian(bytes);
        // En dessous de 2 centièmes, les navigateurs ralentissent l'image à un dixième de seconde.
        var after = Math.Clamp(before + missing, 2, ushort.MaxValue);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)after);
        file.Position = gif.LastDelayAt;
        file.Write(bytes);
        return gif with { Duration = gif.Duration + TimeSpan.FromMilliseconds((after - before) * 10) };
    }

    private static ClipException Broken() => new(ClipError.Internal, "GIF illisible");
}
