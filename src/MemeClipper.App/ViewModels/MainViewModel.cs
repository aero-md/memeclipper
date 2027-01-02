using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MemeClipper.App.Captions;
using MemeClipper.App.Services;
using MemeClipper.Core;

namespace MemeClipper.App.ViewModels;

/// <summary>Enchaîne les écrans. Page est l'écran en cours, Overlay le panneau posé par-dessus.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly Desktop _desktop;
    private readonly HomeViewModel _home;
    private readonly CancellationTokenSource _lifetime = new();
    private Task<bool> _toolsReady = Task.FromResult(true);
    private bool _closing;

    public MainViewModel(AppServices services, Desktop desktop)
    {
        _services = services;
        _desktop = desktop;
        BandFiles.Sweep();
        services.Engine.Cookies = services.Settings.Current.Cookies;
        _home = new(services.Engine, services.Tools, desktop, OpenEditor, () => OpenSettings(retry: true), OpenSetup);
        Page = services.Settings.Current.DisclaimerAccepted ? _home : new DisclaimerViewModel(AcceptDisclaimer);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoBack), nameof(CanOpenSettings), nameof(Title))]
    [NotifyCanExecuteChangedFor(nameof(GoBackCommand), nameof(OpenSettingsPanelCommand))]
    public partial object? Page { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoBackCommand), nameof(OpenSettingsPanelCommand))]
    public partial object? Overlay { get; private set; }

    public bool CanGoBack => Page is EditorViewModel;
    public bool CanOpenSettings => Page is EditorViewModel or HomeViewModel;
    public string Title => Page is EditorViewModel editor ? editor.Source.Title : "";

    /// <summary>La vérification lance les outils et peut prendre une seconde : l'accueil n'attend pas après elle.</summary>
    public async Task StartAsync()
    {
        _toolsReady = CheckToolsAsync();
        if (_services.Settings.Current.DisclaimerAccepted) await RequireToolsAsync();
    }

    public async Task CloseAsync()
    {
        _closing = true;
        _lifetime.Cancel();
        Overlay = null;
        // Avant de retirer l'écran : ce nettoyage doit être connu quand on attend la fin des travaux.
        (Page as EditorViewModel)?.Gif.Close();
        Page = null;
        await Operation.StopAllAsync(TimeSpan.FromSeconds(5));
    }

    private async Task<bool> CheckToolsAsync()
    {
        try { return await _services.Tools.IsReadyAsync(_lifetime.Token); }
        catch (Exception) { return false; }
    }

    private async Task RequireToolsAsync()
    {
        var ready = await _toolsReady;
        if (_closing || Page is SetupViewModel) return;
        if (ready)
        {
            Operation.Track(RefreshDownloaderAsync());
            return;
        }
        _home.Operation.Cancel();
        OpenSetup();
    }

    /// <summary>En silence : sans réseau, l'ancien yt-dlp reste, et les écrans d'erreur proposent la mise à jour.</summary>
    private async Task RefreshDownloaderAsync()
    {
        try
        {
            if (await _services.Tools.IsDownloaderOutdatedAsync(_lifetime.Token))
                await _services.Tools.UpdateDownloaderAsync(null, _lifetime.Token);
        }
        catch (Exception) { }
    }

    private async void AcceptDisclaimer()
    {
        _services.Settings.Update(s => s with { DisclaimerAccepted = true });
        Page = _home;
        await RequireToolsAsync();
    }

    private void OpenSetup()
    {
        if (_closing || Page is SetupViewModel) return;
        var next = Page;
        Overlay = null;
        Page = new SetupViewModel(_services.Tools, _desktop, () =>
        {
            if (_closing) return;
            // Les outils sont là : l'erreur qui a mené ici n'a plus lieu d'être.
            if (_home.Operation.Error?.OffersInstall == true) _home.Operation.Error = null;
            Page = next;
        });
    }

    private void OpenEditor(SourceVideo source, PreviewMedia preview)
    {
        if (_closing) return;
        Overlay = null;
        Page = new EditorViewModel(source, preview, _services, _desktop,
            overlay => { if (!_closing) Overlay = overlay; }, () => OpenSettings(retry: false), OpenSetup);
    }

    // La barre de titre reste visible sous un panneau : elle ne doit pas quitter un export en cours.
    private bool GoBackAllowed => CanGoBack && Overlay is null;
    private bool SettingsAllowed => CanOpenSettings && Overlay is null;

    [RelayCommand(CanExecute = nameof(GoBackAllowed))]
    private void GoBack()
    {
        _home.Reset();
        Page = _home;
    }

    [RelayCommand(CanExecute = nameof(SettingsAllowed))]
    private void OpenSettingsPanel() => OpenSettings(retry: false);

    private void OpenSettings(bool retry)
    {
        if (_closing) return;
        Overlay = new SettingsViewModel(_services, _desktop, () => Overlay = null, retry ? () =>
        {
            Overlay = null;
            _home.OpenCommand.Execute(null);
        } : null);
    }
}

public sealed partial class DisclaimerViewModel(Action accept) : ObservableObject
{
    [RelayCommand] private void Accept() => accept();
}

public sealed partial class SetupViewModel(IToolchain tools, Desktop desktop, Action done) : ObservableObject
{
    public Operation Operation { get; } = new();

    [RelayCommand] private Task CopyDetailsAsync() => desktop.CopyTextAsync(Operation.Error?.Details ?? "");

    [RelayCommand]
    public async Task InstallAsync()
    {
        if (await Operation.RunAsync("Installation des outils", tools.InstallAsync)) done();
    }
}
