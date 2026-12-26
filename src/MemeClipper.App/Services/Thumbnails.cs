using Avalonia.Media.Imaging;

namespace MemeClipper.App.Services;

/// <summary>Miniatures du choix entre plusieurs vidéos. Un échec n'est pas une erreur : la case reste vide.</summary>
public static class Thumbnails
{
    private const int MaxBytes = 8 * 1024 * 1024;
    private static readonly Lazy<HttpClient> Http = new(() => new()
    {
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = MaxBytes,
    });

    public static async Task<Bitmap?> LoadAsync(string? url, int width, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        try
        {
            byte[] bytes;
            if (uri.IsFile) bytes = await File.ReadAllBytesAsync(uri.LocalPath, ct);
            else if (uri.Scheme == Uri.UriSchemeHttps) bytes = await Http.Value.GetByteArrayAsync(uri, ct);
            else return null;
            return await Task.Run(() => Bitmap.DecodeToWidth(new MemoryStream(bytes), width), ct);
        }
        catch (Exception) { return null; }
    }
}
