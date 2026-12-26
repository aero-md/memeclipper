using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;

namespace MemeClipper.App.Services;

/// <summary>Accès à Windows depuis les modèles de vue : fichiers, presse-papiers, Explorateur.</summary>
public sealed class Desktop(TopLevel window)
{
    public async Task<string?> PickExportFileAsync(string suggestedName, string? folder, bool gif)
    {
        var start = folder is not null && Directory.Exists(folder)
            ? await window.StorageProvider.TryGetFolderFromPathAsync(folder)
            : await window.StorageProvider.TryGetWellKnownFolderAsync(WellKnownFolder.Videos);
        var file = await window.StorageProvider.SaveFilePickerAsync(new()
        {
            Title = gif ? "Enregistrer le GIF" : "Enregistrer le clip",
            SuggestedFileName = suggestedName,
            SuggestedStartLocation = start,
            DefaultExtension = gif ? "gif" : "mp4",
            FileTypeChoices = [gif ? new("GIF animé") { Patterns = ["*.gif"] } : new("Vidéo MP4") { Patterns = ["*.mp4"] }],
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickCookiesFileAsync()
    {
        var files = await window.StorageProvider.OpenFilePickerAsync(new()
        {
            Title = "Choisir un cookies.txt",
            FileTypeFilter = [new("Fichier de cookies") { Patterns = ["*.txt"] }],
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public async Task<string?> ReadTextAsync() =>
        window.Clipboard is { } clipboard ? await clipboard.TryGetTextAsync() : null;

    public async Task CopyTextAsync(string text)
    {
        if (window.Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
    }

    /// <summary>Copie le fichier lui-même : collé dans Discord, il part en pièce jointe.</summary>
    public async Task<bool> CopyFileAsync(string path)
    {
        if (window.Clipboard is not { } clipboard) return false;
        if (await window.StorageProvider.TryGetFileFromPathAsync(path) is not { } file) return false;
        await clipboard.SetFileAsync(file);
        // Garde le fichier collable après la fermeture de l'appli.
        await clipboard.FlushAsync();
        return true;
    }

    public static void ShowInFolder(string path) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\""))?.Dispose();
}
