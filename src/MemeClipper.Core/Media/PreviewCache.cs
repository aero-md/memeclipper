using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MemeClipper.Core.Media;

/// <summary>Aperçus déjà téléchargés. La fiche .json, écrite en dernier, atteste que le média est complet.</summary>
internal sealed class PreviewCache(string folder, long maxBytes)
{
    private sealed record Entry(string File, long Size, long DurationTicks, int Width, int Height, bool HasAudio);

    // Haché : les identifiants sont sensibles à la casse, pas les noms de fichiers Windows.
    private string CardPath(string id) =>
        Path.Combine(folder, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..32] + ".json");

    public PreviewMedia? Find(string id)
    {
        var card = CardPath(id);
        try
        {
            if (!File.Exists(card) || JsonSerializer.Deserialize<Entry>(File.ReadAllText(card)) is not { } entry) return null;
            var media = new FileInfo(Path.Combine(folder, Path.GetFileName(entry.File)));
            if (!media.Exists || media.Length != entry.Size) return null;
            File.SetLastWriteTimeUtc(card, DateTime.UtcNow);
            return new(media.FullName, TimeSpan.FromTicks(entry.DurationTicks), entry.Width, entry.Height, entry.HasAudio);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public PreviewMedia Store(string id, string file, MediaInfo info)
    {
        Directory.CreateDirectory(folder);
        var card = CardPath(id);
        var target = Path.ChangeExtension(card, Path.GetExtension(file));
        // L'ancien fichier est peut-être encore ouvert dans le lecteur.
        if (!TryDelete(target))
            target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(card)}-{Guid.NewGuid():N}{Path.GetExtension(file)}");
        File.Move(file, target);
        var media = new PreviewMedia(target, TimeSpan.FromSeconds(info.Duration),
            (int)Math.Round(info.DisplayWidth), (int)Math.Round(info.DisplayHeight), info.HasAudio);
        var temporary = card + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new Entry(Path.GetFileName(target), new FileInfo(target).Length,
            media.Duration.Ticks, media.Width, media.Height, media.HasAudio)));
        File.Move(temporary, card, overwrite: true);
        Trim(card);
        return media;
    }

    /// <summary>Supprime les moins récemment utilisés, jamais celui qu'on vient de ranger.</summary>
    private void Trim(string keep)
    {
        var groups = new DirectoryInfo(folder).EnumerateFiles()
            .GroupBy(f => Path.GetFileNameWithoutExtension(f.Name)[..Math.Min(32, Path.GetFileNameWithoutExtension(f.Name).Length)])
            .Select(g => (Files: g.ToList(), Used: g.Max(f => f.LastWriteTimeUtc), Size: g.Sum(f => f.Length),
                Keep: Path.GetFileName(keep).StartsWith(g.Key, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(g => g.Keep).ThenByDescending(g => g.Used).ToList();
        long total = 0;
        foreach (var group in groups)
        {
            total += group.Size;
            if (group.Keep || total <= maxBytes) continue;
            // La fiche d'abord : un média sans fiche est simplement ignoré.
            foreach (var file in group.Files.OrderByDescending(f => f.Extension == ".json"))
                TryDelete(file.FullName);
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
