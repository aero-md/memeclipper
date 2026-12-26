namespace MemeClipper.Core;

internal static class AppFolders
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MemeClipper");
    public static string Tools => Path.Combine(Root, "tools");
    public static string Cache => Path.Combine(Root, "cache");
}
