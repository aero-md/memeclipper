using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MemeClipper.App.Services;

public static partial class FileNames
{
    private const int MaxLength = 80;

    /// <summary>Nom de fichier Windows valide tiré d'un titre, sans extension.</summary>
    public static string FromTitle(string title)
    {
        var clean = new StringBuilder();
        var invalid = Path.GetInvalidFileNameChars();
        foreach (var rune in title.EnumerateRunes())
        {
            var bad = rune.IsBmp && invalid.Contains((char)rune.Value)
                || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned;
            clean.Append(bad ? " " : rune.ToString());
        }

        var name = Spaces().Replace(clean.ToString(), " ").Trim(' ', '.');
        if (name.Length > MaxLength)
        {
            var cut = char.IsHighSurrogate(name[MaxLength - 1]) ? MaxLength - 1 : MaxLength;
            name = name[..cut].TrimEnd(' ', '.');
        }
        if (name.Length == 0) return "clip";
        return Reserved().IsMatch(name) ? "_" + name : name;
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase)] private static partial Regex Reserved();
}
