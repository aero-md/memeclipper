namespace MemeClipper.App.Editing;

public static class SizeText
{
    public static string Of(long bytes) => bytes switch
    {
        < 1_000_000 => $"{Math.Max(1, bytes / 1000)} ko",
        < 1_000_000_000 => $"{bytes / 1e6:0.0} Mo",
        _ => $"{bytes / 1e9:0.0} Go",
    };
}
