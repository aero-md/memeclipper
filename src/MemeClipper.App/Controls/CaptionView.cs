using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using MemeClipper.App.Captions;

namespace MemeClipper.App.Controls;

/// <summary>Bande de légende sur l'aperçu. Son bord côté image se tire pour changer la hauteur.</summary>
public sealed class CaptionView : Control
{
    private const double Grip = 8;

    public static readonly StyledProperty<CaptionLayout?> LayoutProperty = AvaloniaProperty.Register<CaptionView, CaptionLayout?>(nameof(Layout));
    public static readonly StyledProperty<bool> IsTopProperty = AvaloniaProperty.Register<CaptionView, bool>(nameof(IsTop));
    public static readonly StyledProperty<IBrush?> GripBrushProperty = AvaloniaProperty.Register<CaptionView, IBrush?>(nameof(GripBrush));

    private static readonly Cursor EdgeCursor = new(StandardCursorType.SizeNorthSouth);
    private static readonly Cursor TextCursor = new(StandardCursorType.Ibeam);

    private bool _overEdge;
    private bool _dragging;

    static CaptionView()
    {
        AffectsRender<CaptionView>(LayoutProperty, IsTopProperty, GripBrushProperty);
        FocusableProperty.OverrideDefaultValue<CaptionView>(true);
    }

    /// <summary>Bord tiré jusqu'à cette hauteur, dans le repère du parent.</summary>
    public event Action<double>? EdgeDragged;
    /// <summary>Hauteur changée au clavier, en pour cent.</summary>
    public event Action<double>? Nudged;
    public event Action? Clicked;

    public CaptionLayout? Layout { get => GetValue(LayoutProperty); set => SetValue(LayoutProperty, value); }
    public bool IsTop { get => GetValue(IsTopProperty); set => SetValue(IsTopProperty, value); }
    public IBrush? GripBrush { get => GetValue(GripBrushProperty); set => SetValue(GripBrushProperty, value); }

    protected override AutomationPeer OnCreateAutomationPeer() => new ControlAutomationPeer(this);

    public override void Render(DrawingContext context)
    {
        var all = new Rect(Bounds.Size);
        Layout?.Draw(context, all);
        if (IsFocused) context.DrawRectangle(null, new Pen(GripBrush, 2), all.Deflate(1));
        if (!_overEdge && !_dragging) return;
        var y = IsTop ? all.Bottom - 1.5 : 1.5;
        context.DrawLine(new Pen(GripBrush, 3), new(0, y), new(all.Width, y));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = IsOverEdge(e);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging) EdgeDragged?.Invoke(e.GetPosition((Visual)Parent!).Y);
        else ShowEdge(IsOverEdge(e));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured != this) return;
        var clicked = !_dragging && new Rect(Bounds.Size).Contains(e.GetPosition(this));
        e.Pointer.Capture(null);
        if (clicked) Clicked?.Invoke();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = false;
        ShowEdge(false);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (!_dragging) ShowEdge(false);
    }

    protected override void OnGotFocus(FocusChangedEventArgs e) { base.OnGotFocus(e); InvalidateVisual(); }
    protected override void OnLostFocus(FocusChangedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyModifiers != KeyModifiers.None) return;
        switch (e.Key)
        {
            // Le bord suit la flèche : descendre agrandit la bande du haut et réduit celle du bas.
            case Key.Up: Nudged?.Invoke(IsTop ? -1 : 1); break;
            case Key.Down: Nudged?.Invoke(IsTop ? 1 : -1); break;
            case Key.Enter: Clicked?.Invoke(); break;
            default: return;
        }
        e.Handled = true;
    }

    private bool IsOverEdge(PointerEventArgs e)
    {
        var y = e.GetPosition(this).Y;
        return IsTop ? y >= Bounds.Height - Grip : y <= Grip;
    }

    private void ShowEdge(bool over)
    {
        Cursor = over ? EdgeCursor : TextCursor;
        if (over == _overEdge) return;
        _overEdge = over;
        InvalidateVisual();
    }
}
