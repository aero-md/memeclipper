using System.Globalization;

namespace MemeClipper.App.Editing;

public static class TimeText
{
    /// <summary>« 1:02.48 », ou « 1:01:02.48 » au-delà d'une heure. Tronqué, pour ne jamais afficher plus que la durée.</summary>
    public static string Precise(double seconds)
    {
        // La petite marge évite qu'un 2,28 stocké 2,2799999 s'affiche 2,27.
        var hundredths = (long)Math.Floor(Math.Max(0, seconds) * 100 + 0.01);
        var s = hundredths / 100;
        var tail = $"{s % 60:00}.{hundredths % 100:00}";
        return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{tail}" : $"{s / 60}:{tail}";
    }

    public static string Short(double seconds)
    {
        var s = (long)Math.Round(Math.Max(0, seconds));
        return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
    }

    /// <summary>« 0,5× »</summary>
    public static string Speed(double speed) => speed.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',') + "×";

    /// <summary>Accepte « 62.5 », « 1:02,5 » et « 1:01:02 ».</summary>
    public static bool TryParse(string? text, out double seconds)
    {
        seconds = 0;
        var parts = (text ?? "").Trim().Replace(',', '.').Split(':');
        if (parts.Length > 3) return false;
        for (var i = 0; i < parts.Length; i++)
        {
            var style = i == parts.Length - 1 ? NumberStyles.AllowDecimalPoint : NumberStyles.None;
            if (!double.TryParse(parts[i], style, CultureInfo.InvariantCulture, out var v)) return false;
            if (i > 0 && v >= 60) return false;
            seconds = seconds * 60 + v;
        }
        return double.IsFinite(seconds) && seconds < 1_000_000;
    }
}
