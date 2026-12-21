using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Clubhouse.App;

namespace Clubhouse.Desktop.Controls;

/// <summary>
/// A campus in the raised three-quarter view, in the chosen <see cref="GroundLook"/>: its plots with their buildings,
/// pitches and halls. Clicking a plot picks it (its building, its pitches, or the free plot); the picked plot is ringed in
/// green, and hovering one says what is on it.
/// </summary>
/// <remarks>
/// The picture is painted once into a bitmap by <see cref="CampusPainter"/>, and again only when the scene's
/// <see cref="CampusScene.Version"/>, the look or the size changes. The ring is drawn over it, so picking costs nothing.
/// </remarks>
// The cached bitmap is disposed when the control leaves the visual tree; a control can't be IDisposable itself.
#pragma warning disable CA1001
public sealed class CampusCanvas : Control
#pragma warning restore CA1001
{
    public static readonly StyledProperty<CampusScene?> SceneProperty = AvaloniaProperty.Register<CampusCanvas, CampusScene?>(nameof(Scene));
    public static readonly StyledProperty<GroundLook> LookProperty = AvaloniaProperty.Register<CampusCanvas, GroundLook>(nameof(Look));
    public static readonly StyledProperty<string?> SelectedPlotProperty = AvaloniaProperty.Register<CampusCanvas, string?>(nameof(SelectedPlot));

    public CampusScene? Scene { get => GetValue(SceneProperty); set => SetValue(SceneProperty, value); }
    public GroundLook Look { get => GetValue(LookProperty); set => SetValue(LookProperty, value); }
    /// <summary>The plot ringed in green.</summary>
    public string? SelectedPlot { get => GetValue(SelectedPlotProperty); set => SetValue(SelectedPlotProperty, value); }

    static CampusCanvas()
    {
        AffectsRender<CampusCanvas>(SceneProperty, LookProperty, SelectedPlotProperty);
    }

    public CampusCanvas()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        MinHeight = 300;
    }

    RenderTargetBitmap? _bitmap;
    (string? Version, GroundLook Look, Size Size, double Scale) _painted;
    List<(string Plot, Point[] Outline)> _regions = [];
    Dictionary<string, Point> _marks = [];

    /// <summary>How many times the picture has been painted, for tests.</summary>
    internal int Paints { get; private set; }
    /// <summary>A point over each plot on the last picture, for tests.</summary>
    internal IReadOnlyDictionary<string, Point> Marks => _marks;

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsInfinity(availableSize.Width) ? 900 : availableSize.Width;
        return new Size(w, Math.Max(MinHeight, w * 0.56));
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

    void Paint(CampusScene scene)
    {
        var size = Bounds.Size;
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        if (_bitmap is not null && _painted.Version == scene.Version && _painted.Look == Look && _painted.Size == size && _painted.Scale == scale) return;
        _bitmap?.Dispose();
        var pixels = new PixelSize(Math.Max(1, (int)Math.Ceiling(size.Width * scale)), Math.Max(1, (int)Math.Ceiling(size.Height * scale)));
        _bitmap = new RenderTargetBitmap(pixels, new Vector(96 * scale, 96 * scale));
        var painter = new CampusPainter(scene, Look, size.Width, size.Height, Display);
        using (var ctx = _bitmap.CreateDrawingContext())
        {
            using (ctx.PushClip(new Rect(size)))
                painter.Paint(ctx);
        }
        _regions = painter.Regions;
        _marks = painter.Marks;
        _painted = (scene.Version, Look, size, scale);
        Paints++;
    }

    static readonly ImmutablePen Ring = new(new ImmutableSolidColorBrush(Color.FromRgb(0x1f, 0x9d, 0x5c)), 2.5);
    static readonly ImmutableSolidColorBrush RingFill = new(Color.FromArgb(40, 0x1f, 0x9d, 0x5c));

    public override void Render(DrawingContext context)
    {
        if (Scene is not { } scene || Bounds.Width < 10 || Bounds.Height < 10) return;
        Paint(scene);
        if (_bitmap is { } bmp) context.DrawImage(bmp, new Rect(Bounds.Size));
        if (SelectedPlot is { } picked)
            foreach (var (plot, outline) in _regions)
                if (plot == picked && outline.Length >= 3)
                {
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                    {
                        c.BeginFigure(outline[0], true);
                        foreach (var p in outline.Skip(1)) c.LineTo(p);
                        c.EndFigure(true);
                    }
                    context.DrawGeometry(RingFill, Ring, g);
                    break;
                }
    }

    static bool Inside(Point[] poly, Point p)
    {
        bool inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y) && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                inside = !inside;
        return inside;
    }

    /// <summary>The plot under a point, the front-most first, or null.</summary>
    internal string? HitTest(Point p)
    {
        for (int i = _regions.Count - 1; i >= 0; i--)
            if (_regions[i].Outline.Length >= 3 && Inside(_regions[i].Outline, p)) return _regions[i].Plot;
        return null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Scene?.Pick is not { } pick || HitTest(e.GetPosition(this)) is not { } plot) return;
        pick(plot);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        string? tip = HitTest(e.GetPosition(this)) is { } plot ? Scene?.Piece(plot)?.Tip : null;
        if (!Equals(ToolTip.GetTip(this), tip)) ToolTip.SetTip(this, tip);
    }
}
