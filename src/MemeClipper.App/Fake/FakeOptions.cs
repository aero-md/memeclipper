using System.Globalization;

namespace MemeClipper.App.Fake;

/// <summary>
/// Options du faux moteur :
/// --fake [vidéo] [--no-sound] [--data dossier] [--tools-missing] [--tools-fail] [--fast] [--dpi 144] [--remote http://127.0.0.1:port] [--background]
/// </summary>
public sealed record FakeOptions(
    bool Enabled, string? VideoPath, bool Silent, string DataDirectory, bool ToolsMissing, bool ToolsFail, bool Fast, int? Dpi, string? RemoteServer, bool Background)
{
    public static FakeOptions Parse(string[] args)
    {
        string? After(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[i + 1] : null;
        }

        var enabled = args.Contains("--fake");
        return new(enabled, After("--fake"), args.Contains("--no-sound"),
            After("--data") ?? Path.Combine(Path.GetTempPath(), "MemeClipper-fake"),
            args.Contains("--tools-missing"), args.Contains("--tools-fail"), args.Contains("--fast"),
            enabled && int.TryParse(After("--dpi"), CultureInfo.InvariantCulture, out var dpi) ? dpi : null, After("--remote"),
            args.Contains("--background"));
    }
}
