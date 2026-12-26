namespace MemeClipper.Core.Sources;

/// <summary>Arguments de cookies pour un seul lancement de yt-dlp.</summary>
internal sealed class CookieArguments : IDisposable
{
    private static readonly string[] Browsers =
        ["brave", "chrome", "chromium", "edge", "firefox", "opera", "safari", "vivaldi", "whale"];

    private readonly string? _copy;

    public IReadOnlyList<string> Arguments { get; }

    private CookieArguments(IReadOnlyList<string> arguments, string? copy = null) => (Arguments, _copy) = (arguments, copy);

    public static CookieArguments Create(CookieSource source, string workFolder)
    {
        switch (source.Kind)
        {
            case CookieSourceKind.None:
                return new([]);
            case CookieSourceKind.Browser:
                var name = source.Value?.Split(':', '+')[0].Trim().ToLowerInvariant();
                if (!Browsers.Contains(name)) throw new ClipException(ClipError.CookiesUnreadable, "navigateur inconnu");
                return new(["--cookies-from-browser", source.Value!.Trim()]);
            default:
                // yt-dlp réécrit le fichier reçu : il travaille sur une copie, supprimée dès la fin du processus.
                var copy = Path.Combine(workFolder, Guid.NewGuid().ToString("N") + ".cookies");
                try
                {
                    File.WriteAllBytes(copy, File.ReadAllBytes(source.Value ?? ""));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    File.Delete(copy);
                    throw new ClipException(Failures.IsDiskFull(e) ? ClipError.DiskFull : ClipError.CookiesUnreadable, e.Message, e);
                }
                return new(["--cookies", copy], copy);
        }
    }

    public void Dispose()
    {
        if (_copy is null) return;
        try { File.Delete(_copy); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // le dossier de travail est supprimé ensuite
    }
}
