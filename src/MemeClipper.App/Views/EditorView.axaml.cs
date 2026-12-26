using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MemeClipper.App.Controls;
using MemeClipper.App.ViewModels;

namespace MemeClipper.App.Views;

public static class Converters
{
    public static readonly IValueConverter InstallLabel = new FuncValueConverter<object?, string>(e => e is null ? "Installer" : "Réessayer");
}

public partial class EditorView : UserControl
{
    private EditorViewModel? _vm;

    public EditorView()
    {
        InitializeComponent();
        Frieze.Scrubbed += (time, exact) => _vm?.Scrub(time, exact);
        PositionBox.Committed += time => _vm?.Scrub(time, true);
        StartBox.Committed += time => _vm?.TypeStart(time);
        EndBox.Committed += time => _vm?.TypeEnd(time);
        Crop.Clicked += () => _vm?.TogglePlay();
        Crop.Moved += (x, y) =>
        {
            if (_vm is null) return;
            _vm.CropX = x;
            _vm.CropY = y;
        };
        Wire(TopBand, TopCaption, vm => vm.Captions.Top);
        Wire(BottomBand, BottomCaption, vm => vm.Captions.Bottom);
        AddHandler(KeyDownEvent, OnAnyKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnAnyPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private void Wire(CaptionView band, CaptionEditor editor, Func<EditorViewModel, CaptionViewModel> caption)
    {
        band.EdgeDragged += y =>
        {
            if (_vm is not null)
                caption(_vm).HeightPercent = Math.Round(100 * Stage.BandAt(band.IsTop, y, CaptionViewModel.MinHeight / 100, CaptionViewModel.MaxHeight / 100));
        };
        band.Nudged += step =>
        {
            if (_vm is not null) caption(_vm).HeightPercent = Math.Clamp(caption(_vm).HeightPercent + step, CaptionViewModel.MinHeight, CaptionViewModel.MaxHeight);
        };
        // L'onglet doit être affiché avant que son champ puisse prendre le focus.
        band.Clicked += () =>
        {
            CaptionTab.IsSelected = true;
            Dispatcher.UIThread.Post(editor.Edit, DispatcherPriority.Background);
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not EditorViewModel vm || vm == _vm) return;
        _vm = vm;
        vm.CutPlaced += Frieze.RevealSelection;
        vm.Attach(Video);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_vm is { } vm)
        {
            vm.CutPlaced -= Frieze.RevealSelection;
            vm.Detach();
        }
        _vm = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (e.Source == this) Frieze.Focus();
    }

    // Un temps validé rend la main aux raccourcis : taper 1:32:10, Entrée, puis I.
    private void OnAnyKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.Source is Visual source && source.FindAncestorOfType<TimeBox>(includeSelf: true) is not null) Frieze.Focus();
    }

    // Après un clic sur un bouton, Espace doit lancer la lecture et non recliquer. Au clavier, le focus reste où il est.
    private void OnAnyPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<TextBox>(includeSelf: true) is null)
            Dispatcher.UIThread.Post(() => { if (_vm is not null) Frieze.Focus(); }, DispatcherPriority.Input);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _vm is not { } vm) return;
        if (e.Key == Key.Escape && e.Source is TextBox)
        {
            Frieze.Focus();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.E && e.KeyModifiers == KeyModifiers.Control)
        {
            if (vm.ExportCommand.CanExecute(null)) vm.ExportCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (e.Source is TextBox || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)) return;

        var second = e.KeyModifiers == KeyModifiers.Shift;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Space: vm.TogglePlay(); break;
            case Key.R: vm.TogglePlayResult(); break;
            case Key.Left when second: vm.SeekBy(-1); break;
            case Key.Right when second: vm.SeekBy(1); break;
            case Key.Left: vm.StepFrame(-1); break;
            case Key.Right: vm.StepFrame(1); break;
            case Key.Up: vm.SeekToBound(-1); break;
            case Key.Down: vm.SeekToBound(1); break;
            case Key.Home: vm.Scrub(0, true); break;
            case Key.End: vm.Scrub(vm.Duration, true); break;
            case Key.I: vm.MarkStart(); break;
            case Key.O: vm.MarkEnd(); break;
            case Key.N: vm.AddCut(); break;
            case Key.F: vm.AddFreeze(); break;
            case Key.Delete: vm.RemoveCut(); break;
            case Key.M: vm.ToggleMute(); break;
            case Key.Add or Key.OemPlus: Frieze.ZoomIn(); break;
            case Key.Subtract or Key.OemMinus: Frieze.ZoomOut(); break;
            // « - » sur un clavier français, sans pavé numérique.
            case Key.D6 when e.KeySymbol == "-": Frieze.ZoomOut(); break;
            default: e.Handled = false; break;
        }
    }

    private void ZoomIn(object? sender, RoutedEventArgs e) => Frieze.ZoomIn();
    private void ZoomOut(object? sender, RoutedEventArgs e) => Frieze.ZoomOut();
    private void ShowAll(object? sender, RoutedEventArgs e) => Frieze.ShowAll();
    private void ShowSelection(object? sender, RoutedEventArgs e) => Frieze.ShowSelection();
}
