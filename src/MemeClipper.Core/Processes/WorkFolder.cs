namespace MemeClipper.Core.Processes;

/// <summary>Dossier de travail jetable. Le verrou permet de reconnaître ceux laissés par un crash.</summary>
internal sealed class WorkFolder : IAsyncDisposable
{
    private const string LockName = ".lock";
    private readonly FileStream _lock;

    public string Path { get; }

    /// <summary>TEMP des outils : yt-dlp y déballe son exécutable et l'y laisse quand on le tue.</summary>
    public string TempPath { get; }

    private WorkFolder(string path)
    {
        Path = path;
        TempPath = Directory.CreateDirectory(System.IO.Path.Combine(path, "tmp")).FullName;
        _lock = new FileStream(File(LockName), FileMode.Create, FileAccess.Write, FileShare.None);
    }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public static WorkFolder Create(string parent)
    {
        Directory.CreateDirectory(parent);
        PurgeAbandoned(parent);
        return new(System.IO.Path.Combine(parent, Guid.NewGuid().ToString("N")));
    }

    public static bool TryDelete(string path)
    {
        try
        {
            System.IO.File.Delete(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static void PurgeAbandoned(string parent)
    {
        foreach (var folder in Directory.EnumerateDirectories(parent))
        {
            // Une autre instance peut être entre la création du dossier et celle du verrou.
            if (!Guid.TryParseExact(System.IO.Path.GetFileName(folder), "N", out _)
                || DateTime.UtcNow - Directory.GetCreationTimeUtc(folder) < TimeSpan.FromMinutes(1)) continue;
            try
            {
                System.IO.File.Delete(System.IO.Path.Combine(folder, LockName));
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _lock.DisposeAsync().ConfigureAwait(false);
        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                Directory.Delete(Path, recursive: true);
                return;
            }
            catch (DirectoryNotFoundException) { return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // L'antivirus garde parfois un exe quelques instants ; au pire, purgé au prochain lancement.
                await Task.Delay(100).ConfigureAwait(false);
            }
        }
    }
}
