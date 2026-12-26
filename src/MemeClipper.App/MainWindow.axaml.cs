using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using MemeClipper.App.Fake;
using MemeClipper.App.Services;
using MemeClipper.App.ViewModels;

namespace MemeClipper.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly FakeOptions _fake;
    private bool _readyToClose;
    private bool _closing;

    public MainWindow() : this([]) { }

    public MainWindow(string[] args)
    {
        InitializeComponent();
        _fake = FakeOptions.Parse(args);
        // Essais automatiques : la fenêtre ne prend pas le clavier à celui qui travaille à côté.
        ShowActivated = !_fake.Background;
        DataContext = _vm = new(AppServices.Create(args), new Desktop(this));
        _vm.PropertyChanged += OnViewModelChanged;
        MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        MaximizeButton.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        CloseButton.Click += (_, _) => Close();
    }

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        FitToScreen();
        if (_fake.Dpi is { } dpi) DpiSimulator.Apply(this, dpi);
        await _vm.StartAsync();
    }

    /// <summary>Sur un petit écran ou à 200 %, la taille par défaut peut dépasser le bureau.</summary>
    private void FitToScreen()
    {
        if (Screens.ScreenFromWindow(this) is not { } screen) return;
        var area = screen.WorkingArea.Size.ToSize(screen.Scaling);
        if (Width <= area.Width && Height <= area.Height) return;
        (MinWidth, MinHeight) = (Math.Min(MinWidth, area.Width), Math.Min(MinHeight, area.Height));
        (Width, Height) = (Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        Position = screen.WorkingArea.Position;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Le panneau ouvert prend le focus, puis le rend à l'écran en se fermant.
        if (e.PropertyName is nameof(MainViewModel.Overlay) or nameof(MainViewModel.Page))
            Dispatcher.UIThread.Post(FocusContent, DispatcherPriority.Loaded);
    }

    private void FocusContent()
    {
        if (_closing) return;
        var host = _vm.Overlay is null ? PageHost : OverlayHost;
        if (host.Presenter?.Child is IInputElement view) view.Focus();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty && MaximizeIcon is not null)
            MaximizeIcon.Data = (Geometry?)this.FindResource(WindowState == WindowState.Maximized ? "Icon.Restore" : "Icon.Maximize");
        if (change.Property == OffScreenMarginProperty && Root is not null) Root.Margin = OffScreenMargin;
    }

    /// <summary>La fenêtre disparaît tout de suite ; le moteur finit de s'arrêter derrière.</summary>
    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_readyToClose) return;
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        // Retire l'éditeur pendant que la fenêtre est vivante : le lecteur se libère avec son contexte graphique.
        var stopped = _vm.CloseAsync();
        UpdateLayout();
        Hide();
        await stopped;
        _readyToClose = true;
        // Hors de l'événement en cours, même si tout s'est arrêté sans attendre.
        Dispatcher.UIThread.Post(Close);
    }
}
