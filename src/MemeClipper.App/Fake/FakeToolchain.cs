using MemeClipper.Core;

namespace MemeClipper.App.Fake;

public sealed class FakeToolchain(FakeOptions options) : IToolchain
{
    private bool _ready = !options.ToolsMissing;
    private bool _failNext = options.ToolsFail;

    public async Task<bool> IsReadyAsync(CancellationToken ct)
    {
        await Task.Delay(300, ct);
        return _ready;
    }

    public async Task InstallAsync(IProgress<WorkProgress>? progress, CancellationToken ct)
    {
        string[] tools = ["yt-dlp", "ffmpeg", "ffprobe", "deno"];
        progress?.Report(new(WorkStage.InstallingTools, null));
        for (var i = 0; i < 40; i++)
        {
            await Task.Delay(options.Fast ? 10 : 150, ct);
            progress?.Report(new(WorkStage.InstallingTools, (i + 1) / 40d, tools[i / 10]));
            if (_failNext && i == 15)
            {
                _failNext = false;
                throw new ClipException(ClipError.Network, "[faux moteur] connexion coupée pendant ffmpeg");
            }
        }
        _ready = true;
    }

    /// <summary>Une mise à jour demandée a abouti.</summary>
    public bool Updated { get; private set; }

    public Task<bool> IsDownloaderOutdatedAsync(CancellationToken ct) => Task.FromResult(false);

    public async Task UpdateDownloaderAsync(IProgress<WorkProgress>? progress, CancellationToken ct)
    {
        progress?.Report(new(WorkStage.InstallingTools, null, "yt-dlp"));
        await Task.Delay(options.Fast ? 50 : 2500, ct);
        Updated = true;
    }
}
