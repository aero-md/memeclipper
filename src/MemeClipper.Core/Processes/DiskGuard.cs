namespace MemeClipper.Core.Processes;

/// <summary>
/// Surveille la place libre pendant une opération longue et l'arrête avant que le disque soit plein :
/// un disque système rempli gêne tout l'ordinateur, pas seulement l'appli.
/// </summary>
internal sealed class DiskGuard : IAsyncDisposable
{
    public const long Reserve = 200L << 20;
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(200);
    // Trop tôt, le débit moyen ne dit rien de la suite.
    private const double TrustedFraction = 0.02;

    private readonly string[] _folders;
    private readonly Func<string, long> _free;
    private readonly CancellationTokenSource _stop;
    private readonly CancellationTokenSource _ended = new();
    private readonly Task _watching;
    private volatile string? _shortage;

    private DiskGuard(string[] folders, Func<string, long> free, CancellationToken ct)
    {
        (_folders, _free, _stop) = (folders, free, CancellationTokenSource.CreateLinkedTokenSource(ct));
        _watching = WatchAsync();
    }

    public CancellationToken Token => _stop.Token;

    /// <summary>Place libre pour l'utilisateur. Un partage réseau n'a pas de DriveInfo : on ne peut alors rien prévoir.</summary>
    public static long FreeSpace(string folder)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return long.MaxValue; }
    }

    public static async Task<T> RunAsync<T>(string[] folders, Func<string, long> free, Func<DiskGuard, Task<T>> work, CancellationToken ct)
    {
        await using var guard = new DiskGuard(folders, free, ct);
        try
        {
            guard.Check();
            guard.Token.ThrowIfCancellationRequested();
            return await work(guard).ConfigureAwait(false);
        }
        catch (Exception e) when (guard._shortage is { } shortage && !ct.IsCancellationRequested)
        {
            throw new ClipException(ClipError.DiskFull, shortage, e);
        }
    }

    /// <summary>Annonce ce qu'il reste à écrire, dès qu'on sait l'estimer.</summary>
    public void Expect(string folder, long bytes)
    {
        var free = _free(folder);
        if (bytes > 0 && free != long.MaxValue && bytes > free - Reserve) Stop(free, $", {bytes >> 20} Mo nécessaires");
    }

    /// <summary>Poids final d'après ce qui est déjà écrit.</summary>
    public void ExpectOutput(string file, double fraction)
    {
        if (fraction is < TrustedFraction or >= 1 || _shortage is not null) return;
        var written = new FileInfo(file);
        if (written.Exists) Expect(written.DirectoryName!, (long)(written.Length * (1 / fraction - 1)));
    }

    private void Check()
    {
        foreach (var folder in _folders)
            if (_free(folder) is var free && free < Reserve) Stop(free, "");
    }

    private void Stop(long free, string detail)
    {
        _shortage ??= $"{free >> 20} Mo libres{detail}";
        _stop.Cancel();
    }

    private async Task WatchAsync()
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(_ended.Token).ConfigureAwait(false)) Check();
        }
        catch (OperationCanceledException) { }
    }

    public async ValueTask DisposeAsync()
    {
        await _ended.CancelAsync().ConfigureAwait(false);
        await _watching.ConfigureAwait(false);
        _ended.Dispose();
        _stop.Dispose();
    }
}
