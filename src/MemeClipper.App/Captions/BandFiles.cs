using Avalonia;
using Avalonia.Media.Imaging;

namespace MemeClipper.App.Captions;

/// <summary>PNG des bandes, le temps que le moteur les lise.</summary>
public sealed class BandFiles : IDisposable
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "MemeClipper-bandes");
    private readonly string _folder = Path.Combine(Root, Guid.NewGuid().ToString("N"));

    /// <summary>À appeler sur le thread de l'interface : c'est lui qui sait dessiner le texte.</summary>
    public string Write(CaptionLayout layout, PixelSize size)
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".png");
        using var bitmap = new RenderTargetBitmap(size);
        using (var context = bitmap.CreateDrawingContext()) layout.Draw(context, new(0, 0, size.Width, size.Height));
        bitmap.Save(path, PngBitmapEncoderOptions.Default);
        return path;
    }

    public void Dispose() => Delete(_folder);

    /// <summary>Restes d'une session interrompue.</summary>
    public static void Sweep()
    {
        try
        {
            if (!Directory.Exists(Root)) return;
            foreach (var folder in Directory.GetDirectories(Root))
                if (Directory.GetLastWriteTimeUtc(folder) < DateTime.UtcNow.AddDays(-1)) Delete(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void Delete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
