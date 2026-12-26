using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using MemeClipper.App.ViewModels;

namespace MemeClipper.App.Views;

public partial class HomeView : UserControl
{
    private HomeViewModel? _vm;

    public HomeView()
    {
        InitializeComponent();
        // Avant le champ de texte, pour ouvrir directement un lien collé dedans.
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        Focusable = true;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Unsubscribe();
        _vm = DataContext as HomeViewModel;
        if (_vm is null) return;
        _vm.PropertyChanged += OnChanged;
        _vm.Operation.PropertyChanged += OnChanged;
        ShowState();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Unsubscribe();
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (e.Source == this) UrlBox.Focus();
    }

    private void Unsubscribe()
    {
        if (_vm is null) return;
        _vm.PropertyChanged -= OnChanged;
        _vm.Operation.PropertyChanged -= OnChanged;
        _vm = null;
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Operation.IsRunning) or nameof(Operation.Error) or nameof(HomeViewModel.Choices)) ShowState();
    }

    // Sous le champ, une seule chose à la fois : progression, erreur, choix, ou l'aide.
    private void ShowState()
    {
        var running = _vm!.Operation.IsRunning;
        var error = !running && _vm.Operation.Error is not null;
        Error.IsVisible = error;
        ChoicePanel.IsVisible = !running && !error && _vm.HasChoices;
        Hint.IsVisible = !running && !error && !_vm.HasChoices;
    }

    private async void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _vm?.Operation.IsRunning == true)
        {
            e.Handled = true;
            _vm.Operation.Cancel();
            return;
        }
        if (e.Key != Key.V || e.KeyModifiers != KeyModifiers.Control || _vm is null) return;
        e.Handled = true;
        if (await _vm.PasteAsync() || _vm is null || _vm.Operation.IsRunning) return;
        UrlBox.Focus();
        UrlBox.Paste();
    }
}
