using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using MemeClipper.App.Editing;
using MemeClipper.Core;

namespace MemeClipper.App.Controls;

/// <summary>
/// Frise de la vidéo : passages à deux poignées, tête de lecture, zoom à la molette.
/// La tête est un visuel à part, pour ne pas redessiner la frise à chaque image lue.
/// </summary>
public sealed class Timeline : Control
{
    private const double RulerHeight = 24;
    private const double OverviewHeight = 14;
    private const double HandleWidth = 9;
    private const double Grip = 8;
    private const double DragSlop = 3;

    public static readonly StyledProperty<CutList?> CutsProperty = AvaloniaProperty.Register<Timeline, CutList?>(nameof(Cuts));
    public static readonly StyledProperty<double> PositionProperty = AvaloniaProperty.Register<Timeline, double>(nameof(Position));
    public static readonly StyledProperty<bool> FollowsProperty = AvaloniaProperty.Register<Timeline, bool>(nameof(Follows));
    public static readonly StyledProperty<double> FrameDurationProperty = AvaloniaProperty.Register<Timeline, double>(nameof(FrameDuration), 1 / 30d);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = AvaloniaProperty.Register<Timeline, FontFamily>(nameof(FontFamily), FontFamily.Default);
    public static readonly StyledProperty<IBrush?> AccentProperty = AvaloniaProperty.Register<Timeline, IBrush?>(nameof(Accent));
    public static readonly StyledProperty<IBrush?> RailProperty = AvaloniaProperty.Register<Timeline, IBrush?>(nameof(Rail));
    public static readonly StyledProperty<IBrush?> TickProperty = AvaloniaProperty.Register<Timeline, IBrush?>(nameof(Tick));
    public static readonly StyledProperty<IBrush?> LabelProperty = AvaloniaProperty.Register<Timeline, IBrush?>(nameof(Label));
    public static readonly StyledProperty<IBrush?> HeadProperty = AvaloniaProperty.Register<Timeline, IBrush?>(nameof(Head));
    public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<Timeline, IBrush?>(nameof(Ink));

    private static readonly (double Major, int Minor)[] Steps =
    [
        (0.1, 2), (0.2, 2), (0.5, 5), (1, 5), (2, 4), (5, 5), (10, 5), (15, 3), (30, 3), (60, 4), (120, 4),
        (300, 5), (600, 5), (900, 3), (1800, 3), (3600, 4), (7200, 4),
    ];

    private static readonly Cursor EdgeCursor = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor BodyCursor = new(StandardCursorType.Hand);

    private enum Zone { Scrub, Start, End, Body, Overview }

    private readonly PlayHead _head;
    private double _viewStart;
    private double _viewLength;
    private Zone _zone;
    private int _index = -1;
    private Point _pressed;
    private double _grabOffset;
    private bool _moved;

    static Timeline()
    {
        AffectsRender<Timeline>(AccentProperty, RailProperty, TickProperty, LabelProperty, InkProperty, FontFamilyProperty);
        FocusableProperty.OverrideDefaultValue<Timeline>(true);
    }

    public Timeline()
    {
        _head = new(this) { IsHitTestVisible = false };
        VisualChildren.Add(_head);
        LogicalChildren.Add(_head);
    }

    /// <summary>Temps demandé ; false pendant un glissé, true au relâchement.</summary>
    public event Action<double, bool>? Scrubbed;

    public CutList? Cuts { get => GetValue(CutsProperty); set => SetValue(CutsProperty, value); }
    public double Position { get => GetValue(PositionProperty); set => SetValue(PositionProperty, value); }
    /// <summary>Fait défiler la frise quand la tête sort de la vue (en lecture).</summary>
    public bool Follows { get => GetValue(FollowsProperty); set => SetValue(FollowsProperty, value); }
    public double FrameDuration { get => GetValue(FrameDurationProperty); set => SetValue(FrameDurationProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }
    public IBrush? Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public IBrush? Rail { get => GetValue(RailProperty); set => SetValue(RailProperty, value); }
    public IBrush? Tick { get => GetValue(TickProperty); set => SetValue(TickProperty, value); }
    public IBrush? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public IBrush? Head { get => GetValue(HeadProperty); set => SetValue(HeadProperty, value); }
    public IBrush? Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }

    private double Duration => Math.Max(0.001, Cuts?.Duration.TotalSeconds ?? 1);
    private double MinView => Math.Min(Duration, 1);
    private Rect Track => new(0, RulerHeight, Bounds.Width, Math.Max(20, Bounds.Height - RulerHeight - OverviewHeight));
    private bool IsZoomed => _viewLength < Duration - 0.001;

    private double ToX(double seconds) => (seconds - _viewStart) / _viewLength * Bounds.Width;
    private double ToTime(double x) => Math.Clamp(_viewStart + x / Math.Max(1, Bounds.Width) * _viewLength, 0, Duration);

    // Vue

    public void ZoomIn() => Zoom(0.5, Position);
    public void ZoomOut() => Zoom(2, Position);
    public void ShowAll() => SetView(0, Duration);

    public void ShowSelection()
    {
        if (Cuts?.SelectedItem is not { } item) return;
        var length = Math.Max(item.Duration.TotalSeconds * 1.4, MinView);
        SetView((item.Start.TotalSeconds + item.End.TotalSeconds - length) / 2, length);
    }

    /// <summary>Zoome sur le passage choisi s'il est trop petit pour être attrapé (30 s sur 3 h font 3 pixels).</summary>
    public void RevealSelection()
    {
        if (Cuts?.SelectedItem is not { } item) return;
        var (a, b) = (ToX(item.Start.TotalSeconds), ToX(item.End.TotalSeconds));
        if (b - a < 48 || a < 0 || b > Bounds.Width) SetView(item.Start.TotalSeconds - item.Duration.TotalSeconds, item.Duration.TotalSeconds * 3);
    }

    private void Zoom(double factor, double anchor)
    {
        // Ancre hors de la vue : on zoome autour du centre, sans saut.
        if (anchor < _viewStart || anchor > _viewStart + _viewLength) anchor = _viewStart + _viewLength / 2;
        var length = Math.Clamp(_viewLength * factor, MinView, Duration);
        SetView(anchor - (anchor - _viewStart) * length / _viewLength, length);
    }

    private void SetView(double start, double length)
    {
        _viewLength = Math.Clamp(length, MinView, Duration);
        _viewStart = Math.Clamp(start, 0, Duration - _viewLength);
        InvalidateVisual();
        _head.InvalidateVisual();
    }

    private void Reveal(double seconds, double lead)
    {
        if (seconds < _viewStart || seconds > _viewStart + _viewLength) SetView(seconds - _viewLength * lead, _viewLength);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CutsProperty)
        {
            if (change.OldValue is CutList old) old.Changed -= OnCutsChanged;
            if (change.NewValue is CutList cuts) cuts.Changed += OnCutsChanged;
            ShowAll();
        }
        else if (change.Property == PositionProperty)
        {
            if (_index < 0 && _zone != Zone.Overview && !_moved) Reveal(Position, Follows ? 0.05 : 0.5);
            _head.InvalidateVisual();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (Cuts is { } cuts) cuts.Changed -= OnCutsChanged;
    }

    private void OnCutsChanged()
    {
        if (_viewStart + _viewLength > Duration) SetView(_viewStart, _viewLength);
        else InvalidateVisual();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ControlAutomationPeer(this);

    protected override Size ArrangeOverride(Size size)
    {
        _head.Arrange(new(size));
        return size;
    }

    // Souris

    private (Zone Zone, int Index) HitTest(Point p)
    {
        if (p.Y >= Track.Bottom) return (IsZoomed ? Zone.Overview : Zone.Scrub, -1);
        if (p.Y < Track.Top || Cuts is not { } cuts) return (Zone.Scrub, -1);

        // La poignée la plus proche gagne ; à égalité, celle du passage sélectionné.
        var best = (Zone: Zone.Scrub, Index: -1);
        var distance = double.MaxValue;
        for (var i = 0; i < cuts.Items.Count; i++)
        {
            var (a, b) = (ToX(cuts.Items[i].Start.TotalSeconds), ToX(cuts.Items[i].End.TotalSeconds));
            var bias = i == cuts.Selected ? 0.5 : 0;
            Try(Zone.Start, i, a, p.X >= a ? HandleWidth + 1 : Grip, bias);
            Try(Zone.End, i, b, p.X <= b ? HandleWidth + 1 : Grip, bias);
        }
        if (best.Index >= 0) return best;
        for (var i = 0; i < cuts.Items.Count; i++)
            if (p.X >= ToX(cuts.Items[i].Start.TotalSeconds) && p.X <= ToX(cuts.Items[i].End.TotalSeconds)) return (Zone.Body, i);
        return best;

        void Try(Zone zone, int index, double edge, double reach, double bias)
        {
            var d = Math.Abs(p.X - edge) - bias;
            if (Math.Abs(p.X - edge) > reach || d >= distance) return;
            (best, distance) = ((zone, index), d);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Cuts is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressed = e.GetPosition(this);
        _moved = false;
        (_zone, _index) = HitTest(_pressed);
        if (_index >= 0)
        {
            Cuts.Select(_index);
            var item = Cuts.Items[_index];
            _grabOffset = ToX((_zone == Zone.End ? item.End : item.Start).TotalSeconds) - _pressed.X;
        }
        else if (_zone == Zone.Overview) PanTo(_pressed.X);
        else Scrubbed?.Invoke(ToTime(_pressed.X), true);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (e.Pointer.Captured != this || Cuts is null)
        {
            Cursor = HitTest(p).Zone switch { Zone.Start or Zone.End => EdgeCursor, Zone.Body => BodyCursor, _ => null };
            return;
        }
        if (!_moved && Math.Abs(p.X - _pressed.X) < DragSlop) return;
        _moved = true;
        if (_zone == Zone.Overview) { PanTo(p.X); return; }

        // Tirer au-delà du bord fait défiler la frise.
        if (p.X < 0) SetView(_viewStart + p.X / Bounds.Width * _viewLength * 0.2, _viewLength);
        else if (p.X > Bounds.Width) SetView(_viewStart + (p.X - Bounds.Width) / Bounds.Width * _viewLength * 0.2, _viewLength);
        Drag(p.X, exact: false);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured != this) return;
        if (_zone != Zone.Overview)
        {
            if (_moved) Drag(e.GetPosition(this).X, exact: true);
            else if (_zone == Zone.Body) Scrubbed?.Invoke(ToTime(_pressed.X), true);
        }
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        (_zone, _index, _moved) = (Zone.Scrub, -1, false);
    }

    private void Drag(double x, bool exact)
    {
        // Le passage a pu être supprimé au clavier pendant le glissé.
        if (_index >= Cuts!.Items.Count) return;
        var time = TimeSpan.FromSeconds(_index >= 0 ? _viewStart + (x + _grabOffset) / Bounds.Width * _viewLength : ToTime(x));
        switch (_zone)
        {
            case Zone.Start:
                Cuts.SetStart(_index, time);
                Scrubbed?.Invoke(Cuts.Items[_index].Start.TotalSeconds, exact);
                break;
            case Zone.End:
                Cuts.SetEnd(_index, time);
                // La dernière image gardée, pas la première coupée.
                Scrubbed?.Invoke(Cuts.Items[_index].End.TotalSeconds - FrameDuration, exact);
                break;
            case Zone.Body:
                Cuts.Move(_index, time);
                Scrubbed?.Invoke(Cuts.Items[_index].Start.TotalSeconds, exact);
                break;
            default:
                Scrubbed?.Invoke(time.TotalSeconds, exact);
                break;
        }
    }

    private void PanTo(double x) => SetView(x / Bounds.Width * Duration - _viewLength / 2, _viewLength);

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var (dx, dy) = (e.Delta.X, e.Delta.Y);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || dx != 0)
            SetView(_viewStart - (dx != 0 ? dx : dy) * _viewLength * 0.12, _viewLength);
        else Zoom(Math.Pow(Duration > 1800 ? 0.65 : 0.8, dy), ToTime(e.GetPosition(this).X));
        e.Handled = true;
    }

    // Dessin

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        if (Cuts is not { } cuts || Bounds.Width < 1) return;
        DrawRuler(context);

        var track = Track;
        context.DrawRectangle(Rail, null, track, 3, 3);
        using (context.PushClip(track.Inflate(new Thickness(0, 2))))
            for (var i = 0; i < cuts.Items.Count; i++)
                DrawCut(context, track, cuts.Items[i], i == cuts.Selected);
        // Aucun passage : toute la vidéo part, la frise entière se teinte. Pas de poignées, il n'y a rien à tirer.
        if (cuts.Items.Count == 0 && Accent is { } accent)
        {
            using (context.PushOpacity(0.14)) context.DrawRectangle(accent, null, track, 3, 3);
            using (context.PushOpacity(0.55)) context.DrawRectangle(null, new Pen(accent, 1.5, new DashStyle([4, 4], 0)), track.Deflate(0.75), 3, 3);
        }
        if (IsZoomed) DrawOverview(context, cuts);
    }

    private void DrawRuler(DrawingContext context)
    {
        var perSecond = Bounds.Width / _viewLength;
        var (major, minor) = Steps.FirstOrDefault(s => s.Major * perSecond >= 84, Steps[^1]);
        var pen = new Pen(Tick, 1);
        var typeface = new Typeface(FontFamily);
        // Compté en petites graduations entières, pour ne pas cumuler d'erreur d'arrondi.
        var small = major / minor;
        for (var n = (long)Math.Floor(_viewStart / small); n * small <= Math.Min(Duration, _viewStart + _viewLength); n++)
        {
            var x = Math.Round(ToX(n * small)) + 0.5;
            var isMajor = n % minor == 0;
            context.DrawLine(pen, new(x, RulerHeight - (isMajor ? 9 : 5)), new(x, RulerHeight - 2));
            if (!isMajor) continue;
            var label = major < 1 ? TimeText.Precise(n * small)[..^1] : TimeText.Short(n * small);
            var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 11, Label);
            var left = x - text.Width / 2;
            // Aux bords, l'étiquette reste entière.
            if (x >= 0) context.DrawText(text, new(Math.Clamp(left, 0, Math.Max(0, Bounds.Width - text.Width)), 0));
        }
    }

    private void DrawCut(DrawingContext context, Rect track, ClipSegment cut, bool selected)
    {
        var (a, b) = (ToX(cut.Start.TotalSeconds), ToX(cut.End.TotalSeconds));
        if (b < 0 || a > Bounds.Width || Accent is not { } accent) return;
        var rect = new Rect(a, track.Top, Math.Max(2, b - a), track.Height);
        using (context.PushOpacity(selected ? 0.3 : 0.14)) context.DrawRectangle(accent, null, rect, 3, 3);
        using (context.PushOpacity(selected ? 1 : 0.55))
        {
            context.DrawRectangle(null, new Pen(accent, 1.5), rect.Deflate(0.75), 3, 3);
            // Sur un passage minuscule, les poignées se partagent la place.
            var w = Math.Min(HandleWidth, rect.Width / 2);
            DrawHandle(context, accent, new(rect.Left, rect.Top, w, rect.Height), new CornerRadius(3, 0, 0, 3));
            DrawHandle(context, accent, new(rect.Right - w, rect.Top, w, rect.Height), new CornerRadius(0, 3, 3, 0));
        }
        using (context.PushOpacity(selected ? 1 : 0.55)) DrawTiming(context, rect, cut);
    }

    /// <summary>Un trait et un losange par freeze, et la vitesse si elle n'est pas normale.</summary>
    private void DrawTiming(DrawingContext context, Rect rect, ClipSegment cut)
    {
        foreach (var freeze in cut.ActiveFreezes)
        {
            var (x, y) = (Math.Round(ToX(freeze.At.TotalSeconds)) + 0.5, rect.Center.Y);
            context.DrawLine(new Pen(Head, 1.5), new(x, rect.Top + 3), new(x, rect.Bottom - 3));
            var mark = new StreamGeometry();
            using (var g = mark.Open())
            {
                g.BeginFigure(new(x, y - 5), true);
                g.LineTo(new(x + 5, y));
                g.LineTo(new(x, y + 5));
                g.LineTo(new(x - 5, y));
                g.EndFigure(true);
            }
            context.DrawGeometry(Head, null, mark);
        }
        if (cut.Speed == 1) return;
        var text = new FormattedText(TimeText.Speed(cut.Speed), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily), 12, Head);
        // Collée au bord visible du passage ; absente s'il est trop étroit.
        var left = Math.Max(rect.Left, 0) + HandleWidth + 6;
        if (left + text.Width + HandleWidth + 4 <= rect.Right) context.DrawText(text, new(left, rect.Top + 4));
    }

    private void DrawHandle(DrawingContext context, IBrush accent, Rect rect, CornerRadius corners)
    {
        context.DrawRectangle(accent, null, new RoundedRect(rect, corners));
        if (rect.Width < HandleWidth) return;
        var x = rect.Center.X;
        context.DrawLine(new Pen(Ink, 1.5, lineCap: PenLineCap.Round), new(x, rect.Center.Y - 6), new(x, rect.Center.Y + 6));
    }

    private void DrawOverview(DrawingContext context, CutList cuts)
    {
        var y = Bounds.Height - 5;
        double X(double t) => t / Duration * Bounds.Width;
        context.DrawRectangle(Rail, null, new Rect(0, y, Bounds.Width, 4), 2, 2);
        context.DrawRectangle(Tick, null, new Rect(X(_viewStart), y, Math.Max(12, X(_viewLength)), 4), 2, 2);
        foreach (var cut in cuts.Items)
            context.FillRectangle(Accent!, new(X(cut.Start.TotalSeconds), y + 1, Math.Max(2, X(cut.Duration.TotalSeconds)), 2));
    }

    private sealed class PlayHead(Timeline owner) : Control
    {
        public override void Render(DrawingContext context)
        {
            var x = Math.Round(owner.ToX(owner.Position)) + 0.5;
            if (x < -6 || x > Bounds.Width + 6 || owner.Head is not { } brush) return;
            x = Math.Clamp(x, 1, Math.Max(1, Bounds.Width - 1));
            var (top, bottom) = (RulerHeight - 6, owner.Track.Bottom + 3);
            context.DrawLine(new Pen(brush, 2), new(x, top), new(x, bottom));
            var cap = new StreamGeometry();
            using (var g = cap.Open())
            {
                g.BeginFigure(new(x - 6, top - 5), true);
                g.LineTo(new(x + 6, top - 5));
                g.LineTo(new(x + 6, top));
                g.LineTo(new(x, top + 6));
                g.LineTo(new(x - 6, top));
                g.EndFigure(true);
            }
            context.DrawGeometry(brush, null, cap);
        }
    }
}
