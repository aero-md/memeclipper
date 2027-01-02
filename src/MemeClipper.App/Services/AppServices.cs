using MemeClipper.App.Fake;
using MemeClipper.App.Playback;
using MemeClipper.Core;

namespace MemeClipper.App.Services;

/// <summary>Tout ce que l'interface reçoit de l'extérieur.</summary>
public sealed record AppServices(IClipEngine Engine, IToolchain Tools, SettingsStore Settings)
{
    /// <summary>LE point de branchement du moteur : rien d'autre dans l'appli ne construit de service.</summary>
    public static AppServices Create(string[] args)
    {
        var options = FakeOptions.Parse(args);
        VideoView.Silent = options.Silent;
        if (options.Enabled)
        {
            var fake = new FakeToolchain(options);
            return new(new FakeClipEngine(options, fake), fake, new SettingsStore(options.DataDirectory));
        }

        var tools = new Toolchain();
        return new(new ClipEngine(tools), tools, new SettingsStore(SettingsStore.DefaultDirectory));
    }
}
