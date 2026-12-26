using Avalonia;
using SkiaSharp;

namespace MemeClipper.App.Gif;

/// <summary>
/// GIF décodé image par image au fil de la lecture. Seule l'image en cours est en mémoire :
/// dix secondes décodées d'avance pèseraient des centaines de Mo.
/// </summary>
public sealed class GifClip : IDisposable
{
    private readonly Lock _gate = new();
    private readonly SKData _data;
    private readonly SKCodec _codec;
    private readonly SKCodecFrameInfo[] _frames;
    private readonly double[] _starts;
    private readonly SKBitmap _canvas;
    private int _current = -1;
    private bool _disposed;

    private GifClip(byte[] file)
    {
        // Copié en mémoire : le moteur reste libre d'effacer son fichier.
        _data = SKData.CreateCopy(file);
        _codec = SKCodec.Create(_data) ?? throw new InvalidDataException("GIF illisible");
        _frames = _codec.FrameInfo;
        if (_frames.Length == 0) _frames = [new() { RequiredFrame = -1, Duration = 100 }];
        _canvas = new(new SKImageInfo(_codec.Info.Width, _codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        Size = new(_codec.Info.Width, _codec.Info.Height);
        _starts = new double[_frames.Length];
        for (var i = 0; i < _frames.Length; i++)
        {
            _starts[i] = Duration;
            // Comme les navigateurs : une durée absurde vaut un dixième de seconde.
            Duration += _frames[i].Duration <= 10 ? 0.1 : _frames[i].Duration / 1000d;
        }
    }

    public PixelSize Size { get; }
    public double Duration { get; }
    public int Count => _frames.Length;

    public static Task<GifClip> OpenAsync(string path, CancellationToken ct) =>
        Task.Run(async () => new GifClip(await File.ReadAllBytesAsync(path, ct)), ct);

    public double StartOf(int index) => _starts[index];

    public int IndexAt(double time)
    {
        var i = Array.BinarySearch(_starts, time);
        return Math.Clamp(i >= 0 ? i : ~i - 1, 0, Count - 1);
    }

    /// <summary>Amène l'image demandée en mémoire. Appelable hors du thread de l'interface.</summary>
    public bool Decode(int index)
    {
        lock (_gate)
        {
            if (_disposed) return false;
            if (index == _current) return true;
            for (var i = index > _current ? _current + 1 : 0; i <= index; i++)
            {
                // L'image précédente est déjà là, sauf si elle devait s'effacer : Skia repart alors de plus loin.
                var continues = i > 0 && _frames[i].RequiredFrame >= 0
                    && _frames[i - 1].DisposalMethod != SKCodecAnimationDisposalMethod.RestorePrevious;
                _codec.GetPixels(_canvas.Info, _canvas.GetPixels(), continues ? new(i, i - 1) : new(i));
            }
            _current = index;
            return true;
        }
    }

    public unsafe bool CopyTo(nint target, int rowBytes)
    {
        lock (_gate)
        {
            if (_disposed) return false;
            var source = (byte*)_canvas.GetPixels();
            for (var y = 0; y < Size.Height; y++)
                Buffer.MemoryCopy(source + y * _canvas.RowBytes, (byte*)target + y * rowBytes, rowBytes, _canvas.RowBytes);
            return true;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _canvas.Dispose();
            _codec.Dispose();
            _data.Dispose();
        }
    }
}
