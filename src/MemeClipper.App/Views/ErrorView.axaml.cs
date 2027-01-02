using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace MemeClipper.App.Views;

/// <summary>Une phrase claire, l'action qui peut aider, et la sortie technique repliée.</summary>
public partial class ErrorView : UserControl
{
    public static readonly StyledProperty<ICommand?> LoginCommandProperty = AvaloniaProperty.Register<ErrorView, ICommand?>(nameof(LoginCommand));
    public static readonly StyledProperty<ICommand?> InstallCommandProperty = AvaloniaProperty.Register<ErrorView, ICommand?>(nameof(InstallCommand));
    public static readonly StyledProperty<ICommand?> UpdateCommandProperty = AvaloniaProperty.Register<ErrorView, ICommand?>(nameof(UpdateCommand));
    public static readonly StyledProperty<ICommand?> RetryCommandProperty = AvaloniaProperty.Register<ErrorView, ICommand?>(nameof(RetryCommand));
    public static readonly StyledProperty<ICommand?> CopyCommandProperty = AvaloniaProperty.Register<ErrorView, ICommand?>(nameof(CopyCommand));

    public ErrorView() => InitializeComponent();

    public ICommand? LoginCommand { get => GetValue(LoginCommandProperty); set => SetValue(LoginCommandProperty, value); }
    public ICommand? InstallCommand { get => GetValue(InstallCommandProperty); set => SetValue(InstallCommandProperty, value); }
    public ICommand? UpdateCommand { get => GetValue(UpdateCommandProperty); set => SetValue(UpdateCommandProperty, value); }
    public ICommand? RetryCommand { get => GetValue(RetryCommandProperty); set => SetValue(RetryCommandProperty, value); }
    public ICommand? CopyCommand { get => GetValue(CopyCommandProperty); set => SetValue(CopyCommandProperty, value); }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Show(false);
    }

    private void ToggleDetails(object? sender, RoutedEventArgs e) => Show(!DetailsPane.IsVisible);

    private void Show(bool details)
    {
        DetailsPane.IsVisible = details;
        Toggle.Content = details ? "Masquer les détails" : "Détails";
    }
}
