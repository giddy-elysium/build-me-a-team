using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Clubhouse.App;

namespace Clubhouse.Desktop.Controls;

/// <summary>
/// The ground in a raised three-quarter view, in the chosen <see cref="GroundLook"/>: stands built row by row with their
/// crowds, roofs, boxes and screens; corners between them; floodlights, the concourse and the town round it. Work being
/// proposed or built is drawn as a pale ghost with a dashed green outline, and the chosen part is ringed in green.
/// Clicking a part picks it; clicking the pitch picks the whole ground. With <see cref="Pins"/>, each facility the
/// picture shows gets a pin with its level, and clicking a pin picks that facility instead.
/// </summary>
/// <remarks>
/// The picture is painted once into a bitmap and redrawn only when the ground, the look or the size changes, since a
/// full crowd is many thousands of shapes. <see cref="StadiumPainter"/> does the painting from a <see cref="GroundScene"/>;
/// this control only handles the cache and the pointer.
/// </remarks>
// The cached bitmap is disposed when the control leaves the visual tree; a control can't be IDisposable itself.
#pragma warning disable CA1001
public sealed class StadiumCanvas : Control
#pragma warning restore CA1001
{
    public static readonly StyledProperty<GroundDrawing?> DrawingProperty = AvaloniaProperty.Register<StadiumCanvas, GroundDrawing?>(nameof(Drawing));
    public static readonly StyledProperty<GroundLook> LookProperty = AvaloniaProperty.Register<StadiumCanvas, GroundLook>(nameof(Look));

    public GroundDrawing? Drawing { get => GetValue(DrawingProperty); set => SetValue(DrawingProperty, value); }
    public GroundLook Look { get => GetValue(LookProperty); set => SetValue(LookProperty, value); }

    public static readonly StyledProperty<IReadOnlyList<GroundPin>?> PinsProperty = AvaloniaProperty.Register<StadiumCanvas, IReadOnlyList<GroundPin>?>(nameof(Pins));
    public static readonly StyledProperty<string?> SelectedPinProperty = AvaloniaProperty.Register<StadiumCanvas, string?>(nameof(SelectedPin));

    /// <summary>Facilities to pin on the picture; those it doesn't show are left out.</summary>
    public IReadOnlyList<GroundPin>? Pins { get => GetValue(PinsProperty); set => SetValue(PinsProperty, value); }
    /// <summary>The key of the facility whose pin is picked out, with its name beside it.</summary>
    public string? SelectedPin { get => GetValue(SelectedPinProperty); set => SetValue(SelectedPinProperty, value); }

    static StadiumCanvas()
    {
        AffectsRender<StadiumCanvas>(DrawingProperty, LookProperty, PinsProperty, SelectedPinProperty);
    }

    public StadiumCanvas()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        MinHeight = 320;
    }

    RenderTargetBitmap? _bitmap;
    (GroundDrawing? Drawing, GroundLook Look, Size Size, double Scale) _painted;
    List<(int Side, Point[] Outline)> _regions = [];
    Point[] _pitch = [];
    Dictionary<string, Point> _marks = [];
    readonly List<(GroundPin Pin, Point At, double R)> _pinSpots = [];

    /// <summary>Where each facility was drawn on the last picture, for tests.</summary>
    internal IReadOnlyDictionary<string, Point> Marks => _marks;

    /// <summary>The scene last painted, for tests.</summary>
    internal GroundScene? Scene { get; private set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsInfinity(availableSize.Width) ? 900 : availableSize.Width;
        return new Size(w, Math.Max(MinHeight, w * 0.62));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DrawingProperty || change.Property == LookProperty) ToolTip.SetTip(this, null);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _bitmap?.Dispose();
        _bitmap = null;
        _painted = default;
    }

    static FontFamily Display
        => Application.Current?.TryFindResource("FontFamily.display", out var f) == true && f is FontFamily family ? family : FontFamily.Default;

    /// <summary>Paint the ground into the cache if anything has changed since last time.</summary>
    void Paint(GroundDrawing g)
    {
        var size = Bounds.Size;
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        if (_bitmap is not null && ReferenceEquals(_painted.Drawing, g) && _painted.Look == Look && _painted.Size == size && _painted.Scale == scale) return;
        _bitmap?.Dispose();
        var pixels = new PixelSize(Math.Max(1, (int)Math.Ceiling(size.Width * scale)), Math.Max(1, (int)Math.Ceiling(size.Height * scale)));
        _bitmap = new RenderTargetBitmap(pixels, new Vector(96 * scale, 96 * scale));
        Scene = GroundScene.Of(g);
        var painter = new StadiumPainter(Scene, Look, size.Width, size.Height, Display);
        using (var ctx = _bitmap.CreateDrawingContext())
        {
            using (ctx.PushClip(new Rect(size)))
                painter.Paint(ctx);
        }
        _regions = painter.Regions;
        _pitch = painter.PitchOutline;
        _marks = new Dictionary<string, Point>(painter.Marks);
        _painted = (g, Look, size, scale);
    }

    public override void Render(DrawingContext context)
    {
        if (Drawing is not { } g || Bounds.Width < 10 || Bounds.Height < 10) return;
        Paint(g);
        if (_bitmap is { } bmp) context.DrawImage(bmp, new Rect(Bounds.Size));
        DrawPins(context);
    }

    // Immutable, so they can be shared by every canvas whatever thread first draws one.
    static readonly ImmutableSolidColorBrush PinFill = new(Color.FromRgb(255, 255, 255));
    static readonly ImmutableSolidColorBrush PinPicked = new(Color.FromRgb(0x1f, 0x9d, 0x5c));
    static readonly ImmutableSolidColorBrush PinInk = new(Color.FromRgb(0x0e, 0x2a, 0x1f));
    static readonly ImmutableSolidColorBrush LabelFill = new(Color.FromArgb(225, 14, 42, 31));
    static readonly ImmutablePen PinEdge = new(PinInk, 1.5);
    static readonly ImmutablePen PinStem = new(new ImmutableSolidColorBrush(Color.FromArgb(200, 14, 42, 31)), 1.5);

    /// <summary>A round pin above each facility the picture shows, with its level; the picked one green and named.</summary>
    void DrawPins(DrawingContext context)
    {
        _pinSpots.Clear();
        if (Pins is not { Count: > 0 } pins) return;
        GroundPin? picked = null;
        Point pickedAt = default;
        foreach (var pin in pins)
        {
            if (!_marks.TryGetValue(pin.Key, out var mark)) continue;
            bool isPicked = pin.Key == SelectedPin;
            double r = isPicked ? 11 : 9;
            var at = new Point(mark.X, mark.Y - r - 6);
            context.DrawLine(PinStem, mark, new Point(at.X, at.Y + r));
            context.DrawEllipse(isPicked ? PinPicked : PinFill, PinEdge, at, r, r);
            var level = new FormattedText(pin.Level.ToString(System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, new Typeface(Display, FontStyle.Normal, FontWeight.Bold), isPicked ? 12 : 10.5, isPicked ? PinFill : PinInk);
            context.DrawText(level, new Point(at.X - level.Width / 2, at.Y - level.Height / 2));
            _pinSpots.Add((pin, at, r));
            if (isPicked) (picked, pickedAt) = (pin, at);
        }
        if (picked is null) return;
        // The picked facility's name beside its pin, kept inside the picture.
        var name = new FormattedText(picked.Name, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(Display, FontStyle.Normal, FontWeight.Bold), 12, PinFill);
        double w = name.Width + 14, h = name.Height + 6;
        double x = pickedAt.X + 15 + w > Bounds.Width - 4 ? pickedAt.X - 15 - w : pickedAt.X + 15;
        var box = new Rect(Math.Max(4, x), pickedAt.Y - h / 2, w, h);
        context.DrawRectangle(LabelFill, null, box, 5, 5);
        context.DrawText(name, new Point(box.X + 7, box.Y + 3));
    }

    /// <summary>The pin under a point, the front-most (drawn last) first.</summary>
    internal GroundPin? PinAt(Point p)
    {
        for (int i = _pinSpots.Count - 1; i >= 0; i--)
        {
            var (pin, at, r) = _pinSpots[i];
            double dx = p.X - at.X, dy = p.Y - at.Y;
            if (dx * dx + dy * dy <= (r + 2) * (r + 2)) return pin;
        }
        return null;
    }

    static bool Inside(Point[] poly, Point p)
    {
        bool inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y) && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                inside = !inside;
        return inside;
    }

    /// <summary>The part under a point: its side, <see cref="StadiumViewModel.WholeGround"/> for the pitch, or null.</summary>
    internal int? HitTest(Point p)
    {
        // Parts drawn later sit in front, so look from the last one back.
        for (int i = _regions.Count - 1; i >= 0; i--)
            if (_regions[i].Outline.Length >= 3 && Inside(_regions[i].Outline, p)) return _regions[i].Side;
        return _pitch.Length >= 3 && Inside(_pitch, p) ? StadiumViewModel.WholeGround : null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (PinAt(e.GetPosition(this)) is { } pin)
        {
            pin.Pick();
            e.Handled = true;
            return;
        }
        if (Drawing?.Pick is not { } pick || HitTest(e.GetPosition(this)) is not { } side) return;
        if (side != StadiumViewModel.WholeGround && Drawing.Parts.All(x => x.Side != side)) return;
        pick(side);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        var side = HitTest(at);
        string? tip = PinAt(at) is { } pin ? pin.Tip
            : side == StadiumViewModel.WholeGround
            ? $"The whole ground: floodlights {(Drawing?.Floodlights ?? 0) switch { 0 => "none", 1 => "standard", _ => "broadcast standard" }}, exterior level {Drawing?.Exterior ?? 0}"
            : Drawing?.Parts.FirstOrDefault(x => x.Side == side)?.Tip;
        if (!Equals(ToolTip.GetTip(this), tip)) ToolTip.SetTip(this, tip);
    }
}
