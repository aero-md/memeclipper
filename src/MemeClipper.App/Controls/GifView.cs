using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using MemeClipper.App.Gif;

namespace MemeClipper.App.Controls;

/// <summary>Joue un GIF en boucle, au pixel près ou réduit pour tenir. S'arrête quand la fenêtre est réduite.</summary>
public sealed class GifView : Control
{
    private const double ClickSlop = 4;

    public static readonly StyledProperty<GifClip?> MovieProperty = AvaloniaProperty.Register<GifView, GifClip?>(nameof(Movie));
    public static readonly StyledProperty<GifClock?> ClockProperty = AvaloniaProperty.Register<GifView, GifClock?>(nameof(Clock));
    public static readonly StyledProperty<bool> IsRunningProperty = AvaloniaProperty.Register<GifView, bool>(nameof(IsRunning));
    /// <summary>Pixels d'écran par pixel du GIF ; 0 = réduit pour tenir en entier.</summary>
    public static readonly StyledProperty<double> ZoomProperty = AvaloniaProperty.Register<GifView, double>(nameof(Zoom), 1);
    /// <summary>Décalage de l'image quand elle dépasse, partagé entre deux vues comparées.</summary>
    public static readonly StyledProperty<Vector> PanProperty =
        AvaloniaProperty.Register<GifView, Vector>(nameof(Pan), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<IBrush?> FocusBrushProperty = AvaloniaProperty.Register<GifView, IBrush?>(nameof(FocusBrush));

    private static readonly Cursor PanCursor = new(StandardCursorType.SizeAll);

    private CancellationTokenSource? _loop;
    private WriteableBitmap? _bitmap;
    private Window? _window;
    private Point _pressed;
    private Vector _origin;
    private bool _dragging;

    static GifView()
    {
        AffectsRender<GifView>(ZoomProperty, PanProperty, FocusBrushProperty);
        FocusableProperty.OverrideDefaultValue<GifView>(true);
        ClipToBoundsProperty.OverrideDefaultValue<GifView>(true);
    }

    public event Action? Clicked;

    public GifClip? Movie { get => GetValue(MovieProperty); set => SetValue(MovieProperty, value); }
    public GifClock? Clock { get => GetValue(ClockProperty); set => SetValue(ClockProperty, value); }
    public bool IsRunning { get => GetValue(IsRunningProperty); set => SetValue(IsRunningProperty, value); }
    public double Zoom { get => GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }
    public Vector Pan { get => GetValue(PanProperty); set => SetValue(PanProperty, value); }
    public IBrush? FocusBrush { get => GetValue(FocusBrushProperty); set => SetValue(FocusBrushProperty, value); }

    private double Scaling => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    protected override AutomationPeer OnCreateAutomationPeer() => new ControlAutomationPeer(this);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is not null) _window.PropertyChanged += OnWindowChanged;
        Restart();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_window is not null) _window.PropertyChanged -= OnWindowChanged;
        _window = null;
        Restart();
        Release();
    }

    private void OnWindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty) Restart();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MovieProperty && Movie is null) Release();
        if (change.Property == MovieProperty || change.Property == ClockProperty || change.Property == IsRunningProperty) Restart();
    }

    private void Release()
    {
        _bitmap?.Dispose();
        _bitmap = null;
        InvalidateVisual();
    }

    private void Restart()
    {
        _loop?.Cancel();
        _loop = null;
        if (_window is null || _window.WindowState == WindowState.Minimized || !IsRunning || Movie is not { } clip || Clock is not { } clock) return;
        _loop = new();
        _ = PlayAsync(clip, clock, _loop.Token);
    }

    private async Task PlayAsync(GifClip clip, GifClock clock, CancellationToken stop)
    {
        try
        {
            var shown = -1;
            while (true)
            {
                var index = clip.IndexAt(clock.Now);
                // L'image suivante est décodée d'avance, puis attend son heure.
                if (index == shown) index = (index + 1) % clip.Count;
                if (index == shown) return;
                if (!await Task.Run(() => clip.Decode(index), stop)) return;
                if (shown >= 0 && clip.IndexAt(clock.Now) == shown)
                {
                    var wait = (clip.StartOf(index) - clock.Now + clock.Loop) % clock.Loop;
                    await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(wait, 0.001, 1)), stop);
                    // Réveil en avance, ou GIF plus court que la boucle : on patiente encore.
                    if (clip.IndexAt(clock.Now) == shown) continue;
                }
                stop.ThrowIfCancellationRequested();
                if (!Present(clip)) return;
                shown = index;
            }
        }
        catch (OperationCanceledException) { }
    }

    private bool Present(GifClip clip)
    {
        if (_bitmap?.PixelSize != clip.Size)
        {
            _bitmap?.Dispose();
            _bitmap = new(clip.Size, new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        }
        using (var pixels = _bitmap.Lock())
            if (!clip.CopyTo(pixels.Address, pixels.RowBytes)) return false;
        InvalidateVisual();
        return true;
    }

    private Size ShownSize(PixelSize pixels)
    {
        var real = pixels.ToSize(Scaling);
        return real * (Zoom > 0 ? Zoom : Math.Min(1, Math.Min(Bounds.Width / real.Width, Bounds.Height / real.Height)));
    }

    private Vector Limit(Vector pan, Size shown)
    {
        var (x, y) = (Math.Max(0, (shown.Width - Bounds.Width) / 2), Math.Max(0, (shown.Height - Bounds.Height) / 2));
        return new(Math.Clamp(pan.X, -x, x), Math.Clamp(pan.Y, -y, y));
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        if (_bitmap is not { } bitmap) return;
        var (size, scaling) = (ShownSize(bitmap.PixelSize), Scaling);
        var pan = Limit(Pan, size);
        // Calé sur les pixels de l'écran : une taille réelle floue ne montrerait rien.
        double Snap(double v) => Math.Round(v * scaling) / scaling;
        var target = new Rect(new(Snap((Bounds.Width - size.Width) / 2 + pan.X), Snap((Bounds.Height - size.Height) / 2 + pan.Y)), size);
        var mode = Zoom > 0 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality;
        using (context.PushRenderOptions(new() { BitmapInterpolationMode = mode })) context.DrawImage(bitmap, target);
        if (IsFocused) context.DrawRectangle(null, new Pen(FocusBrush, 2), target.Intersect(new(Bounds.Size)).Deflate(1));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        (_pressed, _dragging) = (e.GetPosition(this), false);
        _origin = _bitmap is { } bitmap ? Limit(Pan, ShownSize(bitmap.PixelSize)) : default;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_bitmap is not { } bitmap) return;
        var size = ShownSize(bitmap.PixelSize);
        Cursor = size.Width > Bounds.Width + 1 || size.Height > Bounds.Height + 1 ? PanCursor : null;
        if (e.Pointer.Captured != this) return;
        var delta = e.GetPosition(this) - _pressed;
        if (!_dragging && Math.Abs(delta.X) + Math.Abs(delta.Y) < ClickSlop) return;
        _dragging = true;
        Pan = Limit(_origin + (Vector)delta, size);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured != this) return;
        e.Pointer.Capture(null);
        if (!_dragging) Clicked?.Invoke();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyModifiers != KeyModifiers.None || _bitmap is not { } bitmap) return;
        if (e.Key == Key.Enter && Clicked is { } clicked)
        {
            clicked();
            e.Handled = true;
            return;
        }
        Vector step = e.Key switch
        {
            Key.Left => new(40, 0), Key.Right => new(-40, 0), Key.Up => new(0, 40), Key.Down => new(0, -40), _ => default,
        };
        if (step == default) return;
        Pan = Limit(Pan + step, ShownSize(bitmap.PixelSize));
        e.Handled = true;
    }

    protected override void OnGotFocus(FocusChangedEventArgs e) { base.OnGotFocus(e); InvalidateVisual(); }
    protected override void OnLostFocus(FocusChangedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }
}
