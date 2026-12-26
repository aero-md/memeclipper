using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace MemeClipper.App.ViewModels;

/// <summary>Une question avant d'agir. Answer se termine à la réponse.</summary>
public sealed partial class ConfirmViewModel(string title, string message, string? warning, string accept) : ObservableObject
{
    private readonly TaskCompletionSource<bool> _answer = new();

    public string Title { get; } = title;
    public string Message { get; } = message;
    public string? Warning { get; } = warning;
    public string AcceptLabel { get; } = accept;
    public Task<bool> Answer => _answer.Task;

    [RelayCommand] private void Accept() => _answer.TrySetResult(true);
    [RelayCommand] public void Cancel() => _answer.TrySetResult(false);
}
