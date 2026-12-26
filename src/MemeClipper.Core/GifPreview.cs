using System.Security.Cryptography;
using System.Text;
using MemeClipper.Core.Media;
using MemeClipper.Core.Processes;

namespace MemeClipper.Core;

/// <summary>Garde l'extrait dans son propre dossier de travail : la fermeture, ou la purge après un crash, supprime tout d'un coup.</summary>
/// <param name="longerTotal">Durée du montage entier, ou null si l'extrait le couvre.</param>
internal sealed class GifPreview(GifRenderer renderer, IReadOnlyList<SegmentCut> cuts, WorkFolder folder,
    TimeSpan? longerTotal, Func<string, long> freeSpace) : IGifPreview
{
    /// <summary>Au-delà, les images prêtes ne sont pas gardées : trop de disque pour un simple aperçu.</summary>
    private const long MaxReadyBytes = 1L << 30;

    /// <summary>Limite du contrat : l'interface lit chaque GIF dès réception.</summary>
    private const int KeptRenders = 4;

    private sealed class ReadyPictures(string path)
    {
        public string Path { get; } = path;
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public bool Written { get; set; }
        public int Users { get; set; }
    }

    private readonly CancellationTokenSource _lifetime = new();
    private readonly Lock _lock = new();
    private readonly HashSet<Task> _running = [];
    private readonly Dictionary<string, ReadyPictures> _ready = [];
    // Du plus ancien au plus récemment rendu à l'appelant.
    private readonly List<(string Key, GifPreviewResult Result)> _renders = [];
    private string? _latest;
    private Task? _closing;

    public TimeSpan ExcerptDuration { get; } = TimeSpan.FromSeconds(cuts.Sum(c => (long)c.Frames) / cuts[0].Part.Info.Rate.Value);

    public TimeSpan TotalDuration => longerTotal is { } total && total > ExcerptDuration ? total : ExcerptDuration;

    public async Task<GifPreviewResult> RenderAsync(GifSettings settings, FrameSettings frame, CaptionBands bands, CancellationToken ct)
    {
        CancellationTokenSource stop;
        Task<GifPreviewResult> render;
        lock (_lock)
        {
            if (_closing is not null) throw new OperationCanceledException("aperçu fermé");
            stop = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
            var token = stop.Token;
            render = Failures.GuardAsync(() => RenderCoreAsync(settings, frame, bands, token), token);
            _running.Add(render);
        }
        try { return await render.ConfigureAwait(false); }
        finally
        {
            lock (_lock) _running.Remove(render);
            stop.Dispose();
        }
    }

    private async Task<GifPreviewResult> RenderCoreAsync(GifSettings settings, FrameSettings frame, CaptionBands bands, CancellationToken ct)
    {
        GifPlan.Validate(settings);
        renderer.CheckEncoder(settings.Encoder);
        var images = await BandImages.LoadAsync(bands, folder.Path, ct).ConfigureAwait(false);
        var pictures = GifPictures.Create(cuts, frame, settings, images);
        // Le graphe décrit toute l'image : cadre, largeur, cadence et bandes (nommées d'après leur contenu).
        var key = $"{settings.Encoder}|{settings.Compression}|{pictures.Filter}";
        if (Recall(key) is { } known) return known;

        var output = folder.File($"apercu-{Guid.NewGuid():N}.gif");
        try
        {
            var room = freeSpace(folder.Path) - DiskGuard.Reserve;
            if (room < 0) throw new ClipException(ClipError.DiskFull);
            var gif = await (pictures.Shape.RawBytes > Math.Min(MaxReadyBytes, room)
                ? renderer.RenderAsync(pictures, settings, output, folder.Path, _ => { }, ct)
                : RenderFromReadyAsync(pictures, settings, output, ct)).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var total = longerTotal is null ? gif.Size : GifPlan.Extrapolate(gif, TotalDuration);
            var result = new GifPreviewResult(output, gif.Size, total, gif.Width, gif.Height, pictures.Shape.Rate.Value);
            Remember(key, result);
            return result;
        }
        catch
        {
            WorkFolder.TryDelete(output);
            throw;
        }
    }

    /// <summary>Un réglage déjà rendu redevient le plus récent : il ne faut pas l'effacer pendant que l'interface le lit.</summary>
    private GifPreviewResult? Recall(string key)
    {
        lock (_lock)
        {
            var index = _renders.FindIndex(r => r.Key == key);
            if (index < 0) return null;
            var render = _renders[index];
            _renders.RemoveAt(index);
            if (!File.Exists(render.Result.Path)) return null;
            _renders.Add(render);
            return render.Result;
        }
    }

    private void Remember(string key, GifPreviewResult result)
    {
        lock (_lock)
        {
            _renders.Add((key, result));
            // Un fichier encore ouvert ne se laisse pas supprimer : il partira au rendu suivant.
            foreach (var old in _renders.SkipLast(KeptRenders).ToList())
                if (WorkFolder.TryDelete(old.Result.Path)) _renders.Remove(old);
        }
    }

    /// <summary>Quand seuls l'encodeur ou la compression bougent, les images déjà cadrées resservent.</summary>
    private async Task<GifFile> RenderFromReadyAsync(GifPictures pictures, GifSettings settings, string output, CancellationToken ct)
    {
        var entry = Rent(pictures.Filter);
        try
        {
            await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (!entry.Written)
                {
                    await renderer.WritePicturesAsync(pictures, entry.Path, folder.Path, ct).ConfigureAwait(false);
                    entry.Written = true;
                }
            }
            finally { entry.Gate.Release(); }
            return await renderer.RenderAsync(pictures with { Ready = entry.Path }, settings, output, folder.Path, _ => { }, ct).ConfigureAwait(false);
        }
        finally { Return(entry); }
    }

    private ReadyPictures Rent(string filter)
    {
        lock (_lock)
        {
            _latest = filter;
            if (!_ready.TryGetValue(filter, out var entry))
                _ready[filter] = entry = new(folder.File($"images-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(filter)))[..32]}.y4m"));
            entry.Users++;
            Trim();
            return entry;
        }
    }

    private void Return(ReadyPictures entry)
    {
        lock (_lock)
        {
            entry.Users--;
            Trim();
        }
    }

    /// <summary>Ne garde que les dernières images demandées et celles en cours de lecture.</summary>
    private void Trim()
    {
        foreach (var (filter, entry) in _ready.Where(p => p.Value.Users == 0 && (p.Key != _latest || !p.Value.Written)).ToList())
            if (WorkFolder.TryDelete(entry.Path)) _ready.Remove(filter);
    }

    public ValueTask DisposeAsync()
    {
        lock (_lock) return new(_closing ??= CloseAsync([.. _running]));
    }

    private async Task CloseAsync(Task[] running)
    {
        await _lifetime.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(running).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await folder.DisposeAsync().ConfigureAwait(false);
        _lifetime.Dispose();
    }
}
