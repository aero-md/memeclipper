using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MemeClipper.App.Services;
using MemeClipper.Core;

namespace MemeClipper.App.ViewModels;

public sealed record CookieChoice(string Label, CookieSourceKind Kind, string? Browser = null, string? Hint = null);

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly Desktop _desktop;
    private readonly Action _close;
    private readonly Action? _retry;

    public SettingsViewModel(AppServices services, Desktop desktop, Action close, Action? retry)
    {
        (_services, _desktop, _close, _retry) = (services, desktop, close, retry);
        var current = services.Settings.Current;
        CookiesFile = current.CookieKind == CookieSourceKind.File ? current.CookieValue : null;
        Selected = Choices.FirstOrDefault(c => c.Kind == current.CookieKind
            && (c.Kind != CookieSourceKind.Browser || c.Browser == current.CookieValue)) ?? Choices[0];
    }

    public Operation Update { get; } = new();

    public IReadOnlyList<CookieChoice> Choices { get; } =
    [
        new("Aucune", CookieSourceKind.None),
        new("Firefox", CookieSourceKind.Browser, "firefox", "le plus fiable"),
        new("Edge", CookieSourceKind.Browser, "edge", "bloque souvent"),
        new("Chrome", CookieSourceKind.Browser, "chrome", "bloque souvent"),
        new("Brave", CookieSourceKind.Browser, "brave", "bloque souvent"),
        new("Opera", CookieSourceKind.Browser, "opera", "bloque souvent"),
        new("Vivaldi", CookieSourceKind.Browser, "vivaldi", "bloque souvent"),
        new("Fichier cookies.txt", CookieSourceKind.File),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesFile))]
    public partial CookieChoice Selected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CookiesFileName))]
    public partial string? CookiesFile { get; private set; }

    [ObservableProperty]
    public partial bool IsUpdated { get; private set; }

    public bool UsesFile => Selected.Kind == CookieSourceKind.File;
    public string CookiesFileName => CookiesFile is null ? "Aucun fichier choisi" : Path.GetFileName(CookiesFile);
    public bool CanRetry => _retry is not null;

    partial void OnSelectedChanged(CookieChoice value) => Apply();

    [RelayCommand]
    private async Task PickFileAsync()
    {
        if (await _desktop.PickCookiesFileAsync() is not { } path) return;
        CookiesFile = path;
        Apply();
    }

    [RelayCommand]
    private async Task UpdateDownloaderAsync()
    {
        IsUpdated = false;
        IsUpdated = await Update.RunAsync("Mise à jour de yt-dlp", _services.Tools.UpdateDownloaderAsync);
    }

    [RelayCommand] private Task CopyDetailsAsync() => _desktop.CopyTextAsync(Update.Error?.Details ?? "");

    [RelayCommand]
    public void Close()
    {
        Update.Cancel();
        _close();
    }

    [RelayCommand]
    private void Retry()
    {
        Update.Cancel();
        _retry?.Invoke();
    }

    private void Apply()
    {
        var value = Selected.Kind == CookieSourceKind.File ? CookiesFile : Selected.Browser;
        var current = _services.Settings.Current;
        if (current.CookieKind == Selected.Kind && current.CookieValue == value) return;
        _services.Settings.Update(s => s with { CookieKind = Selected.Kind, CookieValue = value });
        _services.Engine.Cookies = _services.Settings.Current.Cookies;
    }
}
