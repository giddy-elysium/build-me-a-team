using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Clubhouse.App;
using Clubhouse.Core.Estate;

namespace Clubhouse.Desktop.Controls;

/// <summary>
/// The estate map: the 50×50 squares round the ground, top down, coloured by what the land is used for (or, with an
/// overlay, by who owns it or what it is worth), with the ground in the middle. Plots are outlined; the chosen one is
/// ringed in green. Zoom with the mouse wheel or + and −, pan by dragging or with the arrow keys; click a plot to pick
/// it. With a <see cref="EstateDrawing.Ghost"/>, a building's footprint follows the pointer, green where it can go and
/// red where it can't, and a click places it.
/// </summary>
public sealed class EstateCanvas : Control
{
    public static readonly StyledProperty<EstateDrawing?> DrawingProperty = AvaloniaProperty.Register<EstateCanvas, EstateDrawing?>(nameof(Drawing));
    public static readonly StyledProperty<int> ZoomProperty = AvaloniaProperty.Register<EstateCanvas, int>(nameof(Zoom), 1);

    public EstateDrawing? Drawing { get => GetValue(DrawingProperty); set => SetValue(DrawingProperty, value); }
    /// <summary>1 fits the whole map; 2 and 4 are closer.</summary>
    public int Zoom { get => GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }

    static EstateCanvas()
    {
        AffectsRender<EstateCanvas>(DrawingProperty, ZoomProperty);
        FocusableProperty.OverrideDefaultValue<EstateCanvas>(true);
    }

    public EstateCanvas()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        MinHeight = 360;
        ClipToBounds = true;
    }

    Vector _pan;            // the map's top-left, in squares
    Point? _down;
    Vector _panAtDown;
    bool _dragged;
    (int X, int Y)? _hover;

    /// <summary>The map takes all the room it is given (it isn't kept square), so it fills the page.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsInfinity(availableSize.Width) ? 700 : availableSize.Width;
        double h = double.IsInfinity(availableSize.Height) ? w * 0.62 : availableSize.Height;
        return new Size(w, Math.Max(MinHeight, h));
    }

    /// <summary>
    /// The size of a square on screen. At the closest fit the map covers the whole canvas along its longer side, so
    /// there is no empty space beside it; the rest of the map is a drag away along the shorter side.
    /// </summary>
    internal double Cell => Math.Max(1, Math.Max(Bounds.Width, Bounds.Height) / EstateMap.Size) * Math.Max(1, Zoom);

    /// <summary>Squares across and down that fit on the canvas.</summary>
    Vector Visible => new(Bounds.Width / Cell, Bounds.Height / Cell);

    void ClampPan()
    {
        var v = Visible;
        _pan = new Vector(Math.Clamp(_pan.X, 0, Math.Max(0, EstateMap.Size - v.X)), Math.Clamp(_pan.Y, 0, Math.Max(0, EstateMap.Size - v.Y)));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ZoomProperty)
        {
            // keep the middle of the view where it was
            double oldCell = change.OldValue is int o ? Math.Max(1, Math.Max(Bounds.Width, Bounds.Height) / EstateMap.Size) * Math.Max(1, o) : Cell;
            var before = new Vector(Bounds.Width / oldCell, Bounds.Height / oldCell);
            var middle = _pan + before / 2;
            _pan = middle - Visible / 2;
            ClampPan();
        }
    }

    /// <summary>The square under a point, or null.</summary>
    internal (int X, int Y)? SquareAt(Point p)
    {
        double c = Cell;
        int x = (int)Math.Floor(p.X / c + _pan.X), y = (int)Math.Floor(p.Y / c + _pan.Y);
        return EstateMap.InBounds(x, y) ? (x, y) : null;
    }

    // Immutable, so they can be shared by every canvas.
    static ImmutableSolidColorBrush B(uint rgb) => new(Color.FromUInt32(0xFF000000 | rgb));
    static readonly Dictionary<LandUse, ImmutableSolidColorBrush> UseFill = new()
    {
        [LandUse.Open] = B(0xd8e8bf), [LandUse.Woodland] = B(0x7fae6e), [LandUse.Water] = B(0x8ec5e8), [LandUse.Houses] = B(0xe9cfb1),
        [LandUse.Shops] = B(0xf0b37e), [LandUse.Industry] = B(0xbcb7c9), [LandUse.Park] = B(0xa6d98c), [LandUse.Road] = B(0x9b9b96),
        [LandUse.Rail] = B(0x5b5149), [LandUse.Ground] = B(0xd9d4c7),
    };
    static readonly ImmutableSolidColorBrush Pitch = B(0x3f8f4f);
    static readonly ImmutableSolidColorBrush Owned = B(0x2fa866);
    static readonly ImmutableSolidColorBrush ForSale = B(0xf2c14e);
    static readonly ImmutableSolidColorBrush NotForSale = B(0xd7d7d2);
    static readonly ImmutableSolidColorBrush GhostGood = new(Color.FromArgb(150, 0x2f, 0xa8, 0x66));
    static readonly ImmutableSolidColorBrush GhostBad = new(Color.FromArgb(150, 0xd6, 0x45, 0x45));
    static readonly ImmutablePen PlotEdge = new(new ImmutableSolidColorBrush(Color.FromArgb(110, 40, 40, 40)), 1);
    static readonly ImmutablePen Picked = new(B(0x1f9d5c), 3);
    static readonly ImmutablePen HoverEdge = new(new ImmutableSolidColorBrush(Color.FromArgb(200, 255, 255, 255)), 2);
    static readonly ImmutablePen PitchLine = new(new ImmutableSolidColorBrush(Color.FromArgb(200, 255, 255, 255)), 1.2);
    static readonly ImmutablePen RailTie = new(B(0xc9b9a6), 1);
    static readonly ImmutableSolidColorBrush BuildingFill = B(0x6b7a8f);
    static readonly ImmutablePen BuildingEdge = new(B(0x2b3442), 1.5);

    /// <summary>A heat colour for a share 0..1: pale yellow (cheap) to deep red (dear).</summary>
    static Color Heat(double v)
    {
        v = Math.Clamp(v, 0, 1);
        byte r = (byte)(250 - 60 * v), g = (byte)(235 - 175 * v), b = (byte)(160 - 110 * v);
        return Color.FromRgb(r, g, b);
    }

    public override void Render(DrawingContext context)
    {
        if (Drawing is not { } d || Bounds.Width < 10 || Bounds.Height < 10) return;
        ClampPan();
        var map = d.Map;
        double c = Cell;
        int x0 = Math.Max(0, (int)_pan.X), y0 = Math.Max(0, (int)_pan.Y);
        int x1 = Math.Min(EstateMap.Size - 1, (int)(_pan.X + Bounds.Width / c) + 1), y1 = Math.Min(EstateMap.Size - 1, (int)(_pan.Y + Bounds.Height / c) + 1);
        Rect R(double x, double y, double w = 1, double h = 1) => new((x - _pan.X) * c, (y - _pan.Y) * c, w * c, h * c);

        // values are per square, so big plots don't look dearer for their size
        double top = d.Values.Count == 0 ? 1 : Math.Max(1, d.Values.Values.Max());
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                var t = map[x, y];
                IBrush fill = UseFill[t.Use];
                if (t.Parcel >= 0 && d.Overlay != EstateOverlay.Use)
                {
                    var p = map.Parcels[t.Parcel];
                    fill = d.Overlay == EstateOverlay.Value
                        ? new ImmutableSolidColorBrush(Heat(d.Values.GetValueOrDefault(p.Id) / top))
                        : d.Owned.Contains(p.Id) ? Owned : d.ForSale.Contains(p.Id) ? ForSale : NotForSale;
                }
                context.FillRectangle(fill, R(x, y));
                if (t.Use == LandUse.Rail && c >= 6) context.DrawLine(RailTie, R(x, y).Center - new Vector(c / 3, 0), R(x, y).Center + new Vector(c / 3, 0));
            }

        // the ground: the stands round a pitch
        var (gx, gy, gw, gh) = map.Ground;
        var ground = R(gx, gy, gw, gh);
        context.FillRectangle(UseFill[LandUse.Ground], ground, (float)(c * 0.6));
        var pitch = ground.Deflate(c * 1.3);
        context.FillRectangle(Pitch, pitch);
        context.DrawRectangle(PitchLine, pitch);
        context.DrawLine(PitchLine, new Point(pitch.Center.X, pitch.Top), new Point(pitch.Center.X, pitch.Bottom));
        context.DrawEllipse(null, PitchLine, pitch.Center, pitch.Height * 0.18, pitch.Height * 0.18);

        // plot outlines, then buildings, then the chosen plot
        foreach (var p in map.Parcels)
            if (p.X + p.W >= x0 && p.X <= x1 + 1 && p.Y + p.H >= y0 && p.Y <= y1 + 1)
                context.DrawRectangle(PlotEdge, R(p.X, p.Y, p.W, p.H));
        foreach (var b in d.Buildings)
        {
            var r = R(b.X, b.Y, b.W, b.H).Deflate(c * 0.12);
            context.DrawRectangle(BuildingFill, BuildingEdge, r, c * 0.15, c * 0.15);
            if (c >= 9)
            {
                var label = new FormattedText(b.Label, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default,
                    Math.Min(12, c * 0.55), Brushes.White);
                if (label.Width < r.Width - 2) context.DrawText(label, new Point(r.Center.X - label.Width / 2, r.Center.Y - label.Height / 2));
            }
        }
        if (d.Selected is int sel && sel >= 0 && sel < map.Parcels.Count)
        {
            var p = map.Parcels[sel];
            context.DrawRectangle(Picked, R(p.X, p.Y, p.W, p.H));
        }

        // a building being placed
        if (d.Ghost is { } ghost && _hover is { } h)
        {
            var (w, hh) = ghost.Size;
            var fit = ghost.Check(h.X, h.Y);
            context.FillRectangle(fit is null ? GhostGood : GhostBad, R(h.X, h.Y, w, hh));
        }
        else if (_hover is { } hv && map.ParcelAt(hv.X, hv.Y) is { } hp)
            context.DrawRectangle(HoverEdge, R(hp.X, hp.Y, hp.W, hp.H));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        _down = e.GetPosition(this);
        _panAtDown = _pan;
        _dragged = false;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        bool click = _down is not null && !_dragged;
        _down = null;
        if (!click || Drawing is not { } d || SquareAt(e.GetPosition(this)) is not { } sq) return;
        Pick(d, sq);
        e.Handled = true;
    }

    /// <summary>A click on a square: place the building being placed there, or pick the plot.</summary>
    internal static void Pick(EstateDrawing d, (int X, int Y) sq)
    {
        if (d.Ghost is { } ghost) ghost.Place(sq.X, sq.Y);
        else if (d.Map.ParcelAt(sq.X, sq.Y) is { } p) d.Pick?.Invoke(p.Id);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        if (_down is { } down)
        {
            var moved = at - down;
            if (Math.Abs(moved.X) + Math.Abs(moved.Y) > 4) _dragged = true;
            if (_dragged)
            {
                _pan = _panAtDown - moved / Cell;
                ClampPan();
                InvalidateVisual();
            }
        }
        var sq = SquareAt(at);
        if (sq != _hover)
        {
            _hover = sq;
            InvalidateVisual();
            string? tip = sq is { } s && Drawing is { } d ? d.Ghost is { } g ? g.Check(s.X, s.Y) ?? $"Place the {g.Name.ToLowerInvariant()} here" : d.Tip(s.X, s.Y) : null;
            if (!Equals(ToolTip.GetTip(this), tip)) ToolTip.SetTip(this, tip);
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = null;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        Zoom = e.Delta.Y > 0 ? Math.Min(4, Zoom * 2) : Math.Max(1, Zoom / 2);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        double step = Math.Max(1, Math.Min(Visible.X, Visible.Y) / 8);
        switch (e.Key)
        {
            case Key.Left: _pan -= new Vector(step, 0); break;
            case Key.Right: _pan += new Vector(step, 0); break;
            case Key.Up: _pan -= new Vector(0, step); break;
            case Key.Down: _pan += new Vector(0, step); break;
            case Key.OemPlus or Key.Add: Zoom = Math.Min(4, Zoom * 2); break;
            case Key.OemMinus or Key.Subtract: Zoom = Math.Max(1, Zoom / 2); break;
            case Key.R when Drawing?.Ghost is { } g: g.Rotate(); break;
            case Key.Escape when Drawing?.Ghost is { } g: g.Cancel(); break;
            default: return;
        }
        ClampPan();
        InvalidateVisual();
        e.Handled = true;
    }
}
