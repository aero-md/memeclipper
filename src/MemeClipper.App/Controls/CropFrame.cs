using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using MemeClipper.Core;

namespace MemeClipper.App.Controls;

/// <summary>Cadre de recadrage posé sur la vidéo : assombrit ce qui part, se déplace à la souris ou aux flèches.</summary>
public sealed class CropFrame : Control
{
    private const double ClickSlop = 4;

    public static readonly StyledProperty<FrameSettings?> FrameProperty = AvaloniaProperty.Register<CropFrame, FrameSettings?>(nameof(Frame));
    /// <summary>Cache complètement l'extérieur, pour voir le résultat tel quel.</summary>
    public static readonly StyledProperty<bool> HidesOutsideProperty = AvaloniaProperty.Register<CropFrame, bool>(nameof(HidesOutside));
    public static readonly StyledProperty<IBrush?> BorderBrushProperty = AvaloniaProperty.Register<CropFrame, IBrush?>(nameof(BorderBrush));
    public static readonly StyledProperty<IBrush?> OutsideBrushProperty = AvaloniaProperty.Register<CropFrame, IBrush?>(nameof(OutsideBrush));

    private static readonly IBrush Shade = new SolidColorBrush(Colors.Black, 0.66).ToImmutable();
    private static readonly IPen Thirds = new Pen(new SolidColorBrush(Colors.White, 0.4), 1).ToImmutable();
    private static readonly Cursor MoveCursor = new(StandardCursorType.SizeAll);

    private Point _pressed;
    private (double X, double Y) _origin;
    private bool _dragging;

    static CropFrame() =>
        AffectsRender<CropFrame>(FrameProperty, HidesOutsideProperty, BorderBrushProperty, OutsideBrushProperty);

    public event Action<double, double>? Moved;
    public event Action? Clicked;

    public FrameSettings? Frame { get => GetValue(FrameProperty); set => SetValue(FrameProperty, value); }
    public bool HidesOutside { get => GetValue(HidesOutsideProperty); set => SetValue(HidesOutsideProperty, value); }
    public IBrush? BorderBrush { get => GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }
    public IBrush? OutsideBrush { get => GetValue(OutsideBrushProperty); set => SetValue(OutsideBrushProperty, value); }

    private bool HasCrop => Frame is { Mode: FitMode.Crop } f && f.Aspect != OutputAspect.Original;

    private Rect Visible
    {
        get
        {
            var r = FrameMath.VisibleRect(Frame!, Bounds.Width, Bounds.Height);
            return new(r.X, r.Y, r.Width, r.Height);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != FrameProperty) return;
        Focusable = HasCrop;
        Cursor = HasCrop ? MoveCursor : null;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ControlAutomationPeer(this);

    public override void Render(DrawingContext context)
    {
        var all = new Rect(Bounds.Size);
        // Un fond transparent, mais dessiné : sans lui, la souris passerait au travers.
        context.FillRectangle(Brushes.Transparent, all);
        if (!HasCrop) return;

        var hole = Visible;
        var brush = HidesOutside ? OutsideBrush ?? Brushes.Black : Shade;
        context.FillRectangle(brush, new(0, 0, all.Width, hole.Top));
        context.FillRectangle(brush, new(0, hole.Bottom, all.Width, Math.Max(0, all.Height - hole.Bottom)));
        context.FillRectangle(brush, new(0, hole.Top, hole.Left, hole.Height));
        context.FillRectangle(brush, new(hole.Right, hole.Top, Math.Max(0, all.Width - hole.Right), hole.Height));
        if (HidesOutside) return;

        if (_dragging)
            for (var i = 1; i < 3; i++)
            {
                var x = hole.Left + hole.Width * i / 3;
                var y = hole.Top + hole.Height * i / 3;
                context.DrawLine(Thirds, new(x, hole.Top), new(x, hole.Bottom));
                context.DrawLine(Thirds, new(hole.Left, y), new(hole.Right, y));
            }
        context.DrawRectangle(null, new Pen(BorderBrush, IsFocused ? 3 : 1.5), hole.Deflate(IsFocused ? 1.5 : 0.75));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressed = e.GetPosition(this);
        _origin = (Frame?.CropX ?? 0.5, Frame?.CropY ?? 0.5);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer.Captured != this) return;
        var delta = e.GetPosition(this) - _pressed;
        if (!_dragging)
        {
            if (!HasCrop || HidesOutside || Math.Abs(delta.X) + Math.Abs(delta.Y) < ClickSlop) return;
            _dragging = true;
        }
        var hole = Visible;
        Moved?.Invoke(Shift(_origin.X, delta.X, Bounds.Width - hole.Width), Shift(_origin.Y, delta.Y, Bounds.Height - hole.Height));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured != this) return;
        var dragged = _dragging;
        e.Pointer.Capture(null);
        if (!dragged) Clicked?.Invoke();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = false;
        InvalidateVisual();
    }

    protected override void OnGotFocus(FocusChangedEventArgs e) { base.OnGotFocus(e); InvalidateVisual(); }
    protected override void OnLostFocus(FocusChangedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!HasCrop || e.KeyModifiers != KeyModifiers.None) return;
        var (x, y) = e.Key switch
        {
            Key.Left => (-8, 0), Key.Right => (8, 0), Key.Up => (0, -8), Key.Down => (0, 8), _ => (0, 0),
        };
        if ((x, y) == (0, 0)) return;
        var hole = Visible;
        Moved?.Invoke(Shift(Frame!.CropX, x, Bounds.Width - hole.Width), Shift(Frame.CropY, y, Bounds.Height - hole.Height));
        e.Handled = true;
    }

    private static double Shift(double origin, double pixels, double room) =>
        room < 1 ? origin : Math.Clamp(origin + pixels / room, 0, 1);
}
