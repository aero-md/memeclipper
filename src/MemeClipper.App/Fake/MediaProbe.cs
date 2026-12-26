using MemeClipper.App.Playback;

namespace MemeClipper.App.Fake;

/// <summary>Durée et dimensions d'un fichier local, lues par mpv sans image ni son. Réservé au faux moteur.</summary>
internal static class MediaProbe
{
    public sealed record Info(TimeSpan Duration, int Width, int Height, bool HasAudio);

    public static unsafe Info? Read(string path)
    {
        var mpv = Mpv.mpv_create();
        try
        {
            foreach (var (name, value) in new[] { ("vo", "null"), ("ao", "null"), ("config", "no"), ("ytdl", "no"), ("load-scripts", "no"), ("pause", "yes") })
                Mpv.Check(Mpv.mpv_set_option_string(mpv, name, value), name);
            Mpv.Check(Mpv.mpv_initialize(mpv), "initialize");
            _ = Mpv.Command(mpv, 0, "loadfile", path);
            while (true)
            {
                var e = Mpv.mpv_wait_event(mpv, 10);
                if (e->Id is Mpv.EventNone or Mpv.EventEndFile) return null;
                if (e->Id == Mpv.EventPlaybackRestart) break;
            }
            return new(TimeSpan.FromSeconds(Number(mpv, "duration")), (int)Number(mpv, "dwidth"), (int)Number(mpv, "dheight"),
                Number(mpv, "audio-params/channel-count") > 0);
        }
        finally { Mpv.mpv_terminate_destroy(mpv); }
    }

    private static double Number(nint mpv, string name) =>
        Mpv.mpv_get_property(mpv, name, Mpv.FormatDouble, out var v) >= 0 ? v : 0;
}
