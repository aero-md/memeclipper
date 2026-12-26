using System.Text.Json;
using System.Text.Json.Serialization;
using MemeClipper.Core;

namespace MemeClipper.App.Services;

public enum OutputFormat { Mp4, Gif }

public sealed record AppSettings
{
    public bool DisclaimerAccepted { get; init; }
    public CookieSourceKind CookieKind { get; init; }
    public string? CookieValue { get; init; }
    public string? LastFolder { get; init; }
    public OutputFormat Format { get; init; }
    public GifEncoder GifEncoder { get; init; }
    // null : jamais réglé, ou fichier d'une version précédente.
    public int? GifCompression { get; init; }
    public int? GifFps { get; init; }
    public int? GifWidth { get; init; }

    [JsonIgnore]
    public CookieSource Cookies => CookieKind == CookieSourceKind.None || string.IsNullOrWhiteSpace(CookieValue)
        ? CookieSource.None
        : new(CookieKind, CookieValue);
}

[JsonSerializable(typeof(AppSettings))]
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
internal sealed partial class SettingsJson : JsonSerializerContext;

public sealed class SettingsStore
{
    private readonly string _file;

    public SettingsStore(string directory)
    {
        _file = Path.Combine(directory, "settings.json");
        Current = Read();
    }

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MemeClipper");

    public AppSettings Current { get; private set; }

    /// <summary>Un disque plein ou un dossier protégé ne doit pas bloquer l'appli : le réglage vaut alors pour la session.</summary>
    public void Update(Func<AppSettings, AppSettings> change)
    {
        Current = change(Current);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = _file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Current, SettingsJson.Default.AppSettings));
            File.Move(temp, _file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private AppSettings Read()
    {
        try { return JsonSerializer.Deserialize(File.ReadAllText(_file), SettingsJson.Default.AppSettings) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }
}
