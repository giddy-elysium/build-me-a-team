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
/// overlay, by who owns it, what it is worth and so on), with the ground in the middle. Plots are outlined; the chosen
/// ones are ringed in green.
/// </summary>
/// <remarks>
/// <para>Zoom smoothly with the mouse wheel (about the pointer) or + and −, from the whole map to street level; drag to
/// pan, or use the arrow keys; Home recentres on the ground. A minimap in the corner shows where the view is: click or
/// drag in it to move there.</para>
/// <para>Click a plot to choose it. Shift-click adds a plot to the choice or takes it out; shift-drag draws a box and
/// adds every plot it touches. With a search or filter, plots that don't match are faded.</para>
/// <para>With a <see cref="EstateDrawing.Ghost"/>, a building's footprint follows the pointer, green where it can go
/// and red where it can't, and a click places it.</para>
/// </remarks>
public sealed class EstateCanvas : Control
{
    public static readonly StyledProperty<EstateDrawing?> DrawingProperty = AvaloniaProperty.Register<EstateCanvas, EstateDrawing?>(nameof(Drawing));
    public static readonly StyledProperty<double> ZoomProperty = AvaloniaProperty.Register<EstateCanvas, double>(nameof(Zoom), 1, coerce: (_, z) => Math.Clamp(z, MinZoom, MaxZoom));
    public static readonly StyledProperty<bool> ShowGridProperty = AvaloniaProperty.Register<EstateCanvas, bool>(nameof(ShowGrid));
    public static readonly StyledProperty<bool> ShowMinimapProperty = AvaloniaProperty.Register<EstateCanvas, bool>(nameof(ShowMinimap), true);

    /// <summary>The whole map fits at 1; closer up to <see cref="MaxZoom"/>.</summary>
    public const double MinZoom = 1, MaxZoom = 6;
    /// <summary>How much one notch of the wheel, or one press of + or −, zooms.</summary>
    public const double Step = 1.2;

    public EstateDrawing? Drawing { get => GetValue(DrawingProperty); set => SetValue(DrawingProperty, value); }
    /// <summary>1 fits the whole map along its longer side; up to 6 is street level.</summary>
    public double Zoom { get => GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }
    /// <summary>Draw a line round every square.</summary>
    public bool ShowGrid { get => GetValue(ShowGridProperty); set => SetValue(ShowGridProperty, value); }
    /// <summary>Draw the minimap in the bottom-right corner.</summary>
    public bool ShowMinimap { get => GetValue(ShowMinimapProperty); set => SetValue(ShowMinimapProperty, value); }

    static EstateCanvas()
    {
        AffectsRender<EstateCanvas>(DrawingProperty, ZoomProperty, ShowGridProperty, ShowMinimapProperty);
        FocusableProperty.OverrideDefaultValue<EstateCanvas>(true);
    }

    public EstateCanvas()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        MinHeight = 200;
        ClipToBounds = true;
    }

    Vector _pan;            // the map's top-left, in squares
    bool _placed;           // the view has been centred on the ground once
    Point? _down;
    Vector _panAtDown;
    bool _dragged, _boxing, _onMinimap;
    Point _at;
    (int X, int Y)? _hover;

    /// <summary>The map takes all the room it is given (it isn't kept square), so it fills the page.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsInfinity(availableSize.Width) ? 700 : availableSize.Width;
        double h = double.IsInfinity(availableSize.Height) ? w * 0.62 : availableSize.Height;
        return new Size(w, Math.Max(MinHeight, h));
    }

    /// <summary>The size of a square at zoom 1: the map covers the whole canvas along its longer side.</summary>
    double Fit => Math.Max(1, Math.Max(Bounds.Width, Bounds.Height) / EstateMap.Size);

    /// <summary>The size of a square on screen.</summary>
    internal double Cell => Fit * Zoom;

    /// <summary>Squares across and down that fit on the canvas.</summary>
    Vector Visible => new(Bounds.Width / Cell, Bounds.Height / Cell);

    /// <summary>The map square at the middle of the view.</summary>
    internal Point Centre => new(_pan.X + Visible.X / 2, _pan.Y + Visible.Y / 2);

    void ClampPan()
    {
        var v = Visible;
        _pan = new Vector(Math.Clamp(_pan.X, 0, Math.Max(0, EstateMap.Size - v.X)), Math.Clamp(_pan.Y, 0, Math.Max(0, EstateMap.Size - v.Y)));
    }

    /// <summary>Zoom by a factor, keeping the map point under <paramref name="about"/> (the middle of the view by default) where it is.</summary>
    public void ZoomBy(double factor, Point? about = null)
    {
        var at = about ?? new Point(Bounds.Width / 2, Bounds.Height / 2);
        var under = _pan + new Vector(at.X, at.Y) / Cell;
        Zoom = Math.Clamp(Zoom * factor, MinZoom, MaxZoom);
        _pan = under - new Vector(at.X, at.Y) / Cell;
        ClampPan();
        InvalidateVisual();
    }

    /// <summary>Move the view so the ground is in the middle.</summary>
    public void Recentre()
    {
        if (Drawing is not { } d) return;
        LookAt(GroundCentre(d));
    }

    static Point GroundCentre(EstateDrawing d)
    {
        var (gx, gy, gw, gh) = d.Map.Ground;
        return new Point(gx + gw / 2.0, gy + gh / 2.0);
    }

    /// <summary>Move the view so a map point is in the middle.</summary>
    public void LookAt(Point square)
    {
        Aim(square);
        InvalidateVisual();
    }

    /// <summary>Set the view's middle without asking for a redraw (as the first draw does).</summary>
    void Aim(Point square)
    {
        _pan = new Vector(square.X, square.Y) - Visible / 2;
        ClampPan();
        _placed = true;
    }

    /// <summary>The square under a point, or null.</summary>
    internal (int X, int Y)? SquareAt(Point p)
    {
        double c = Cell;
        int x = (int)Math.Floor(p.X / c + _pan.X), y = (int)Math.Floor(p.Y / c + _pan.Y);
        return EstateMap.InBounds(x, y) ? (x, y) : null;
    }

    /// <summary>Where the minimap is drawn, or an empty rectangle when it isn't.</summary>
    internal Rect Minimap
    {
        get
        {
            if (!ShowMinimap || Bounds.Width < 200 || Bounds.Height < 200) return default;
            double size = Math.Min(170, Math.Min(Bounds.Width, Bounds.Height) * 0.28);
            return new Rect(Bounds.Width - size - 10, Bounds.Height - size - 10, size, size);
        }
    }

    /// <summary>The map point a point in the minimap stands for.</summary>
    static Point OnMinimap(Rect mini, Point p) => new((p.X - mini.X) / mini.Width * EstateMap.Size, (p.Y - mini.Y) / mini.Height * EstateMap.Size);

    // Immutable, so they can be shared by every canvas.
    static ImmutableSolidColorBrush B(uint rgb) => new(Color.FromUInt32(0xFF000000 | rgb));
    internal static readonly Dictionary<LandUse, ImmutableSolidColorBrush> UseFill = new()
    {
        [LandUse.Open] = B(0xd8e8bf), [LandUse.Woodland] = B(0x7fae6e), [LandUse.Water] = B(0x8ec5e8), [LandUse.Houses] = B(0xe9cfb1),
        [LandUse.Shops] = B(0xf0b37e), [LandUse.Industry] = B(0xbcb7c9), [LandUse.Park] = B(0xa6d98c), [LandUse.Road] = B(0x9b9b96),
        [LandUse.Rail] = B(0x5b5149), [LandUse.Ground] = B(0xd9d4c7),
    };
    static readonly ImmutableSolidColorBrush Pitch = B(0x3f8f4f);
    static readonly ImmutableSolidColorBrush Owned = B(0x2fa866);
    static readonly ImmutableSolidColorBrush ForSale = B(0xf2c14e);
    static readonly ImmutableSolidColorBrush NotForSale = B(0xd7d7d2);
    static readonly ImmutableSolidColorBrush FitsLater = B(0xcfe6c4);
    static readonly ImmutableSolidColorBrush ClubLand = B(0x9fd9b3);
    static readonly ImmutableSolidColorBrush GhostGood = new(Color.FromArgb(150, 0x2f, 0xa8, 0x66));
    static readonly ImmutableSolidColorBrush GhostBad = new(Color.FromArgb(150, 0xd6, 0x45, 0x45));
    static readonly ImmutableSolidColorBrush Faded = new(Color.FromArgb(170, 255, 255, 255));
    static readonly ImmutableSolidColorBrush BoxFill = new(Color.FromArgb(40, 0x1f, 0x9d, 0x5c));
    static readonly ImmutablePen BoxEdge = new(B(0x1f9d5c), 1.5, new ImmutableDashStyle([4, 3], 0));
    static readonly ImmutablePen PlotEdge = new(new ImmutableSolidColorBrush(Color.FromArgb(110, 40, 40, 40)), 1);
    static readonly ImmutablePen GridLine = new(new ImmutableSolidColorBrush(Color.FromArgb(70, 30, 30, 30)), 0.6);
    static readonly ImmutablePen Picked = new(B(0x1f9d5c), 3);
    static readonly ImmutablePen HoverEdge = new(new ImmutableSolidColorBrush(Color.FromArgb(200, 255, 255, 255)), 2);
    static readonly ImmutablePen PitchLine = new(new ImmutableSolidColorBrush(Color.FromArgb(200, 255, 255, 255)), 1.2);
    static readonly ImmutablePen RailTie = new(B(0xc9b9a6), 1);
    static readonly ImmutableSolidColorBrush BuildingFill = B(0x6b7a8f);
    static readonly ImmutablePen BuildingEdge = new(B(0x2b3442), 1.5);
    static readonly ImmutableSolidColorBrush MiniBack = new(Color.FromArgb(235, 255, 255, 255));
    static readonly ImmutablePen MiniEdge = new(B(0x2b3442), 1);
    static readonly ImmutablePen MiniView = new(B(0xd64545), 2);

    /// <summary>A heat colour for a share 0..1: pale yellow (low) to deep red (high).</summary>
    internal static Color Heat(double v)
    {
        v = Math.Clamp(v, 0, 1);
        byte r = (byte)(250 - 60 * v), g = (byte)(235 - 175 * v), b = (byte)(160 - 110 * v);
        return Color.FromRgb(r, g, b);
    }

    /// <summary>The colour a square is filled with, under the current overlay.</summary>
    static ImmutableSolidColorBrush FillFor(EstateDrawing d, Tile t, double top)
    {
        if (t.Parcel < 0 || d.Overlay == EstateOverlay.Use) return UseFill[t.Use];
        var p = d.Map.Parcels[t.Parcel];
        return d.Overlay switch
        {
            EstateOverlay.Value => HeatBrush(d.Values.GetValueOrDefault(p.Id) / top),
            EstateOverlay.ForSale or EstateOverlay.Commercial => d.Scores?.TryGetValue(p.Id, out double v) == true && (d.Overlay != EstateOverlay.Commercial || !p.Protected)
                ? HeatBrush(v) : NotForSale,
            EstateOverlay.Suitability => d.Fits?.GetValueOrDefault(p.Id) switch
            {
                EstatePlanning.Fit.Now => Owned,
                EstatePlanning.Fit.IfBought => ForSale,
                EstatePlanning.Fit.NotForSale => FitsLater,
                _ => NotForSale,
            },
            EstateOverlay.Club => d.Owned.Contains(p.Id) ? ClubLand : NotForSale,
            _ => d.Owned.Contains(p.Id) ? Owned : d.ForSale.Contains(p.Id) ? ForSale : NotForSale,
        };
    }

    /// <summary>Heat colours in twenty steps, made once, so a heat overlay doesn't make a brush per square.</summary>
    static readonly ImmutableSolidColorBrush[] Heats = [.. Enumerable.Range(0, 21).Select(i => new ImmutableSolidColorBrush(Heat(i / 20.0)))];
    static ImmutableSolidColorBrush HeatBrush(double v) => Heats[(int)Math.Round(Math.Clamp(v, 0, 1) * 20)];

    /// <summary>The club infrastructure overlay's colour for a kind of building.</summary>
    static ImmutableSolidColorBrush KindFill(string category) => KindFills.TryGetValue(category, out var brush) ? brush : BuildingFill;
    static readonly Dictionary<string, ImmutableSolidColorBrush> KindFills = new()
    {
        ["commercial"] = B(0x3b6fb6), ["supporters"] = B(0xc0392b), ["sustainability"] = B(0x2e8b57), ["football"] = B(0x7d4fa8),
        ["community"] = B(0xd99a1e),
    };

    public override void Render(DrawingContext context)
    {
        if (Drawing is not { } d || Bounds.Width < 10 || Bounds.Height < 10) return;
        if (!_placed) Aim(GroundCentre(d));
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
                context.FillRectangle(FillFor(d, t, top), R(x, y));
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

        // a search or filter fades the plots that don't match
        if (d.Highlight is { } lit)
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    if (map[x, y].Parcel is >= 0 and var id && !lit.Contains(id)) context.FillRectangle(Faded, R(x, y));

        if (ShowGrid && c >= 4)
        {
            for (int x = x0; x <= x1 + 1; x++) context.DrawLine(GridLine, new Point((x - _pan.X) * c, 0), new Point((x - _pan.X) * c, Bounds.Height));
            for (int y = y0; y <= y1 + 1; y++) context.DrawLine(GridLine, new Point(0, (y - _pan.Y) * c), new Point(Bounds.Width, (y - _pan.Y) * c));
        }

        // plot outlines, then buildings, then the chosen plots
        foreach (var p in map.Parcels)
            if (p.X + p.W >= x0 && p.X <= x1 + 1 && p.Y + p.H >= y0 && p.Y <= y1 + 1)
                context.DrawRectangle(PlotEdge, R(p.X, p.Y, p.W, p.H));
        foreach (var b in d.Buildings)
        {
            var r = R(b.X, b.Y, b.W, b.H).Deflate(c * 0.12);
            context.DrawRectangle(d.Overlay == EstateOverlay.Club ? KindFill(b.Category) : BuildingFill, BuildingEdge, r, c * 0.15, c * 0.15);
            if (c >= 9)
            {
                var label = new FormattedText(b.Label, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default,
                    Math.Min(12, c * 0.55), Brushes.White);
                if (label.Width < r.Width - 2) context.DrawText(label, new Point(r.Center.X - label.Width / 2, r.Center.Y - label.Height / 2));
            }
        }
        foreach (int sel in d.Chosen ?? (d.Selected is int one ? new HashSet<int> { one } : []))
            if (sel >= 0 && sel < map.Parcels.Count)
            {
                var p = map.Parcels[sel];
                context.DrawRectangle(Picked, R(p.X, p.Y, p.W, p.H));
            }

        // a building being placed, or the plot under the pointer
        if (d.Ghost is { } ghost && _hover is { } h)
        {
            var (w, hh) = ghost.Size;
            var fit = ghost.Check(h.X, h.Y);
            context.FillRectangle(fit is null ? GhostGood : GhostBad, R(h.X, h.Y, w, hh));
        }
        else if (_hover is { } hv && map.ParcelAt(hv.X, hv.Y) is { } hp)
            context.DrawRectangle(HoverEdge, R(hp.X, hp.Y, hp.W, hp.H));

        // the box being drawn with shift-drag
        if (_boxing && _down is { } from)
        {
            var box = new Rect(from, _at).Normalize();
            context.FillRectangle(BoxFill, box);
            context.DrawRectangle(BoxEdge, box);
        }

        DrawMinimap(context, d, top);
    }

    /// <summary>The whole map, small, in the corner, with the view marked on it.</summary>
    void DrawMinimap(DrawingContext context, EstateDrawing d, double top)
    {
        var mini = Minimap;
        if (mini.Width <= 0) return;
        context.FillRectangle(MiniBack, mini.Inflate(3), 4);
        double s = mini.Width / EstateMap.Size;
        for (int y = 0; y < EstateMap.Size; y++)
        {
            // runs of the same colour along a row, so the minimap is a few hundred rectangles, not 2,500
            int x = 0;
            while (x < EstateMap.Size)
            {
                var fill = FillFor(d, d.Map[x, y], top);
                int run = 1;
                while (x + run < EstateMap.Size && Equals(FillFor(d, d.Map[x + run, y], top), fill)) run++;
                context.FillRectangle(fill, new Rect(mini.X + x * s, mini.Y + y * s, run * s + 0.5, s + 0.5));
                x += run;
            }
        }
        var (gx, gy, gw, gh) = d.Map.Ground;
        context.FillRectangle(Pitch, new Rect(mini.X + gx * s, mini.Y + gy * s, gw * s, gh * s));
        context.DrawRectangle(MiniEdge, mini);
        var v = Visible;
        var view = new Rect(mini.X + _pan.X * s, mini.Y + _pan.Y * s, Math.Min(EstateMap.Size, v.X) * s, Math.Min(EstateMap.Size, v.Y) * s).Intersect(mini);
        context.DrawRectangle(MiniView, view);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var at = e.GetPosition(this);
        e.Pointer.Capture(this);
        if (Minimap.Contains(at))
        {
            _onMinimap = true;
            LookAt(OnMinimap(Minimap, at));
            e.Handled = true;
            return;
        }
        _down = at;
        _at = at;
        _panAtDown = _pan;
        _dragged = false;
        _boxing = e.KeyModifiers.HasFlag(KeyModifiers.Shift) && Drawing?.Ghost is null;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        if (_onMinimap)
        {
            _onMinimap = false;
            return;
        }
        var at = e.GetPosition(this);
        bool click = _down is not null && !_dragged;
        var from = _down;
        bool boxing = _boxing;
        _down = null;
        _boxing = false;
        if (Drawing is not { } d) return;
        if (boxing && !click && from is { } start)
        {
            ChooseBox(d, SquareAt(start) ?? Clamp(start), SquareAt(at) ?? Clamp(at));
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (!click || SquareAt(at) is not { } sq) return;
        Pick(d, sq, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        e.Handled = true;
    }

    /// <summary>The nearest square to a point off the map.</summary>
    (int X, int Y) Clamp(Point p)
        => (Math.Clamp((int)Math.Floor(p.X / Cell + _pan.X), 0, EstateMap.Size - 1), Math.Clamp((int)Math.Floor(p.Y / Cell + _pan.Y), 0, EstateMap.Size - 1));

    /// <summary>
    /// A click on a square: place the building being placed there, or choose the plot (with shift, add it to the
    /// plots chosen, or take it out).
    /// </summary>
    internal static void Pick(EstateDrawing d, (int X, int Y) sq, bool shift = false)
    {
        if (d.Ghost is { } ghost) ghost.Place(sq.X, sq.Y);
        else if (d.Map.ParcelAt(sq.X, sq.Y) is { } p)
        {
            if (shift && d.Choose is { } choose) choose([p.Id], PickMode.Toggle);
            else d.Pick?.Invoke(p.Id);
        }
    }

    /// <summary>Add every plot a box of squares touches to the plots chosen.</summary>
    internal static void ChooseBox(EstateDrawing d, (int X, int Y) a, (int X, int Y) b)
    {
        int xa = Math.Min(a.X, b.X), xb = Math.Max(a.X, b.X), ya = Math.Min(a.Y, b.Y), yb = Math.Max(a.Y, b.Y);
        var ids = d.Map.Parcels.Where(p => p.X <= xb && p.X + p.W - 1 >= xa && p.Y <= yb && p.Y + p.H - 1 >= ya).Select(p => p.Id).ToList();
        if (ids.Count > 0) d.Choose?.Invoke(ids, PickMode.Add);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        if (_onMinimap)
        {
            LookAt(OnMinimap(Minimap, at));
            return;
        }
        _at = at;
        if (_down is { } down)
        {
            var moved = at - down;
            if (Math.Abs(moved.X) + Math.Abs(moved.Y) > 4) _dragged = true;
            if (_dragged && !_boxing) _pan = _panAtDown - moved / Cell;
            if (_dragged)
            {
                ClampPan();
                InvalidateVisual();
            }
        }
        var sq = Minimap.Contains(at) ? null : SquareAt(at);
        if (sq != _hover)
        {
            _hover = sq;
            InvalidateVisual();
            string? tip = sq is { } s && Drawing is { } d ? d.Ghost is { } g ? g.Tip(s.X, s.Y) : d.Tip(s.X, s.Y) : null;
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
        ZoomBy(Math.Pow(Step, Math.Clamp(e.Delta.Y, -3, 3)), e.GetPosition(this));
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
            case Key.OemPlus or Key.Add: ZoomBy(Step); break;
            case Key.OemMinus or Key.Subtract: ZoomBy(1 / Step); break;
            case Key.Home: Recentre(); break;
            case Key.R when Drawing?.Ghost is { } g: g.Rotate(); break;
            case Key.Escape when Drawing?.Ghost is { } g: g.Cancel(); break;
            default: return;
        }
        ClampPan();
        InvalidateVisual();
        e.Handled = true;
    }
}
