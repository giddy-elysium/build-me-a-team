using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Clubhouse.App;
using Clubhouse.Core.Domain;

namespace Clubhouse.Desktop.Controls;

/// <summary>
/// The ground from above: the pitch in the middle, a stand along each side and a corner at each corner. Each part is
/// drawn as bands of seating from the pitch outwards (lower tier first), coloured by kind; roofs are shaded, work being
/// built is hatched, and the work being shown (proposed or under way) is outlined in green. Floodlight pylons stand at
/// the corners and the exterior is the ring around it all. Clicking a part picks it; clicking the pitch picks the whole
/// ground.
/// </summary>
public sealed class StadiumCanvas : Control
{
    public static readonly StyledProperty<GroundDrawing?> DrawingProperty = AvaloniaProperty.Register<StadiumCanvas, GroundDrawing?>(nameof(Drawing));

    public GroundDrawing? Drawing { get => GetValue(DrawingProperty); set => SetValue(DrawingProperty, value); }

    static StadiumCanvas()
    {
        AffectsRender<StadiumCanvas>(DrawingProperty);
    }

    public StadiumCanvas()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        MinHeight = 300;
    }

    // Seating colours by kind; proposed seating is the same colour, lighter, outlined in green.
    static readonly Dictionary<string, Color> Kinds = new()
    {
        ["seated"] = Color.Parse("#5B7F95"),
        ["terrace"] = Color.Parse("#B9833A"),
        ["safe-standing"] = Color.Parse("#D2A54A"),
        ["premium"] = Color.Parse("#7D5BA6"),
        ["boxes"] = Color.Parse("#4A3A6B"),
        ["accessible"] = Color.Parse("#2F8F83"),
    };

    static readonly Color Grass = Color.Parse("#3E8E5A"), GrassDark = Color.Parse("#367F50"), Line = Color.Parse("#EAF4EC");
    static readonly Color Highlight = Color.Parse("#1F9D5C"), Ink = Color.Parse("#1D2A22"), Paper = Color.Parse("#F4F2EC");
    static readonly Color Empty = Color.Parse("#9AA39D");

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsInfinity(availableSize.Width) ? 760 : Math.Min(availableSize.Width, 860);
        return new Size(w, Math.Max(MinHeight, w * 0.62));
    }

    /// <summary>Where each part sits, for a ground drawn in <paramref name="bounds"/>: (side, rectangle), plus the pitch.</summary>
    internal static (IReadOnlyList<(int Side, Rect Box)> Parts, Rect Pitch) Layout(Rect bounds)
    {
        double ring = Math.Min(bounds.Width, bounds.Height) * 0.04;   // the exterior
        var inner = bounds.Deflate(ring);
        double depth = Math.Min(inner.Width, inner.Height) * 0.22;
        double x0 = inner.X, y0 = inner.Y, x1 = inner.Right, y1 = inner.Bottom;
        var parts = new List<(int, Rect)>
        {
            ((int)StandSide.North, new Rect(x0 + depth, y0, inner.Width - 2 * depth, depth)),
            ((int)StandSide.East, new Rect(x1 - depth, y0 + depth, depth, inner.Height - 2 * depth)),
            ((int)StandSide.South, new Rect(x0 + depth, y1 - depth, inner.Width - 2 * depth, depth)),
            ((int)StandSide.West, new Rect(x0, y0 + depth, depth, inner.Height - 2 * depth)),
            ((int)StandSide.NorthEast, new Rect(x1 - depth, y0, depth, depth)),
            ((int)StandSide.SouthEast, new Rect(x1 - depth, y1 - depth, depth, depth)),
            ((int)StandSide.SouthWest, new Rect(x0, y1 - depth, depth, depth)),
            ((int)StandSide.NorthWest, new Rect(x0, y0, depth, depth)),
        };
        return (parts, new Rect(x0 + depth, y0 + depth, inner.Width - 2 * depth, inner.Height - 2 * depth).Deflate(4));
    }

    /// <summary>The part under a point: its side, <see cref="StadiumViewModel.WholeGround"/> for the pitch, or null.</summary>
    internal int? HitTest(Point p)
    {
        var (parts, pitch) = Layout(new Rect(Bounds.Size));
        foreach (var (side, box) in parts)
            if (box.Contains(p)) return side;
        return pitch.Contains(p) ? StadiumViewModel.WholeGround : null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Drawing?.Pick is not { } pick || HitTest(e.GetPosition(this)) is not { } side) return;
        if (side != StadiumViewModel.WholeGround && Drawing.Parts.All(x => x.Side != side)) return;
        pick(side);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var side = HitTest(e.GetPosition(this));
        string? tip = side == StadiumViewModel.WholeGround
            ? $"The whole ground: floodlights {(Drawing?.Floodlights ?? 0) switch { 0 => "none", 1 => "standard", _ => "broadcast standard" }}, exterior level {Drawing?.Exterior ?? 0}"
            : Drawing?.Parts.FirstOrDefault(x => x.Side == side)?.Tip;
        if (!Equals(ToolTip.GetTip(this), tip)) ToolTip.SetTip(this, tip);
    }

    public override void Render(DrawingContext ctx)
    {
        if (Drawing is not { } g) return;
        var bounds = new Rect(Bounds.Size);
        var (parts, pitch) = Layout(bounds);

        DrawExterior(ctx, bounds, g);
        DrawPitch(ctx, pitch, g.WholeGroundSelected);
        foreach (var (side, box) in parts)
            if (g.Parts.FirstOrDefault(x => x.Side == side) is { } part)
                DrawPart(ctx, box.Deflate(2), (StandSide)side, part, g);
        DrawFloodlights(ctx, bounds, g);
    }

    static Color Rgb(uint c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
    static IBrush Solid(Color c, double opacity = 1) => new SolidColorBrush(c, opacity);
    static IPen Dashed(Color c, double thickness) => new Pen(Solid(c), thickness, new DashStyle([3, 2], 0));

    /// <summary>The ring around the ground: a plain edge, then brick in the club's trim colour, thicker at each level.</summary>
    static void DrawExterior(DrawingContext ctx, Rect bounds, GroundDrawing g)
    {
        double ring = Math.Min(bounds.Width, bounds.Height) * 0.04;
        var outer = bounds.Deflate(1);
        var fill = g.Exterior == 0 ? Solid(Empty, 0.25) : Solid(Rgb(g.KitSecondary), 0.25 + 0.2 * g.Exterior);
        ctx.DrawRectangle(fill, new Pen(Solid(Ink, 0.5), 1), outer, ring, ring);
        if (g.Exterior >= 2)   // a band of the club's colour round the top of the walls
            ctx.DrawRectangle(null, new Pen(Solid(Rgb(g.KitPrimary == 0xFFFFFF ? g.KitSecondary : g.KitPrimary), 0.8), ring * 0.25), outer.Deflate(ring * 0.5), ring * 0.6, ring * 0.6);
        if (g.ProposedExterior)
            ctx.DrawRectangle(null, Dashed(Highlight, 2.5), outer.Deflate(ring * 0.5), ring * 0.6, ring * 0.6);
    }

    static void DrawPitch(DrawingContext ctx, Rect pitch, bool selected)
    {
        ctx.DrawRectangle(Solid(Grass), null, pitch, 3, 3);
        int stripes = 10;
        double w = pitch.Width / stripes;
        for (int i = 1; i < stripes; i += 2)
            ctx.DrawRectangle(Solid(GrassDark), null, new Rect(pitch.X + i * w, pitch.Y, w, pitch.Height));
        var pen = new Pen(Solid(Line, 0.85), 1.2);
        var field = pitch.Deflate(Math.Min(pitch.Width, pitch.Height) * 0.08);
        ctx.DrawRectangle(null, pen, field);
        ctx.DrawLine(pen, new Point(field.Center.X, field.Top), new Point(field.Center.X, field.Bottom));
        double r = field.Height * 0.16;
        ctx.DrawEllipse(null, pen, field.Center, r, r);
        double boxW = field.Width * 0.14, boxH = field.Height * 0.55;
        ctx.DrawRectangle(null, pen, new Rect(field.Left, field.Center.Y - boxH / 2, boxW, boxH));
        ctx.DrawRectangle(null, pen, new Rect(field.Right - boxW, field.Center.Y - boxH / 2, boxW, boxH));
        if (selected) ctx.DrawRectangle(null, new Pen(Solid(Highlight), 3), pitch.Deflate(-1), 3, 3);
    }

    /// <summary>
    /// One part: its bands of seating laid from the pitch edge outwards, each as deep as its share of the seats, the
    /// whole part as deep as its size against the biggest part of the ground.
    /// </summary>
    static void DrawPart(DrawingContext ctx, Rect box, StandSide side, GroundPart part, GroundDrawing g)
    {
        if (!part.IsBuilt || part.Bands.Count == 0)
        {
            ctx.DrawRectangle(Solid(Paper, 0.6), Dashed(Empty, 1), box, 3, 3);
            Label(ctx, box, part.IsCorner ? "" : part.Name, null, Ink);
            if (part.IsSelected) ctx.DrawRectangle(null, new Pen(Solid(Highlight), 3), box, 3, 3);
            return;
        }

        int biggest = Math.Max(1, g.Parts.Where(p => p.IsCorner == part.IsCorner).Max(p => p.Capacity));
        double share = 0.45 + 0.55 * Math.Min(1, part.Capacity / (double)biggest);
        bool horizontal = side is StandSide.North or StandSide.South;
        // The part's seating, measured from the pitch edge.
        Rect used = side switch
        {
            StandSide.North => new Rect(box.X, box.Bottom - box.Height * share, box.Width, box.Height * share),
            StandSide.South => new Rect(box.X, box.Y, box.Width, box.Height * share),
            StandSide.West => new Rect(box.Right - box.Width * share, box.Y, box.Width * share, box.Height),
            StandSide.East => new Rect(box.X, box.Y, box.Width * share, box.Height),
            _ => Slice(box, side, 0, share),
        };
        ctx.DrawRectangle(Solid(Paper), null, used, 3, 3);

        double total = part.Capacity, done = 0;
        var slices = new List<(GroundBand Band, Rect Box)>();
        foreach (var band in part.Bands)
        {
            slices.Add((band, Slice(used, side, done / total, (done + band.Seats) / total)));
            done += band.Seats;
        }
        if (part.IsCorner) slices.Reverse();   // outermost first, so the inner squares sit on top
        int lastTier = 1;
        using (ctx.PushClip(new RoundedRect(used, 3)))
        {
            foreach (var (band, r) in slices)
            {
                var colour = Kinds.TryGetValue(band.Kind, out var c) ? c : Kinds["seated"];
                if (band.Tier > 1) colour = Darken(colour, 0.18);
                ctx.DrawRectangle(Solid(colour, band.Proposed ? 0.45 : 1), null, r);
                if (band.Proposed) ctx.DrawRectangle(null, Dashed(Highlight, 2), r.Deflate(1));
                if (!part.IsCorner && band.Tier != lastTier)   // the line where the upper tier begins
                {
                    var (a, b) = Edge(r, side);
                    ctx.DrawLine(new Pen(Solid(Ink, 0.8), 2), a, b);
                    lastTier = band.Tier;
                }
            }
        }

        if (part.Roof || part.ProposedRoof)
        {
            ctx.DrawRectangle(Solid(Colors.White, part.Roof ? 0.28 : 0.12), part.ProposedRoof ? Dashed(Highlight, 2) : new Pen(Solid(Ink, 0.6), 1.5), used, 3, 3);
            Hatch(ctx, used, Solid(Colors.White, 0.35), 9, horizontal ? 1 : -1);
        }
        if (part.State is "building" or "closed")
        {
            using (ctx.PushClip(new RoundedRect(used, 3)))
                Hatch(ctx, used, Solid(part.State == "building" ? Color.Parse("#E0A526") : Ink, 0.55), 6, 1);
        }
        if (part.Screen || part.ProposedScreen) DrawScreen(ctx, used, side, part.ProposedScreen);

        Label(ctx, used, part.IsCorner ? "" : part.Name, part.Capacity.ToString("N0", CultureInfo.InvariantCulture), Colors.White);
        if (part.IsSelected) ctx.DrawRectangle(null, new Pen(Solid(Highlight), 3), box, 3, 3);
    }

    /// <summary>The slice of a part between two fractions of its depth, measured from the pitch outwards.</summary>
    static Rect Slice(Rect r, StandSide side, double from, double to) => side switch
    {
        StandSide.North => new Rect(r.X, r.Bottom - r.Height * to, r.Width, r.Height * (to - from)),
        StandSide.South => new Rect(r.X, r.Y + r.Height * from, r.Width, r.Height * (to - from)),
        StandSide.West => new Rect(r.Right - r.Width * to, r.Y, r.Width * (to - from), r.Height),
        StandSide.East => new Rect(r.X + r.Width * from, r.Y, r.Width * (to - from), r.Height),
        // Corners grow outwards from the corner of the pitch, as squares: each band is drawn under the ones inside it.
        StandSide.NorthEast => new Rect(r.X, r.Bottom - r.Height * to, r.Width * to, r.Height * to),
        StandSide.SouthEast => new Rect(r.X, r.Y, r.Width * to, r.Height * to),
        StandSide.SouthWest => new Rect(r.Right - r.Width * to, r.Y, r.Width * to, r.Height * to),
        _ => new Rect(r.Right - r.Width * to, r.Bottom - r.Height * to, r.Width * to, r.Height * to),
    };

    /// <summary>The inner edge (nearest the pitch) of a slice, where a new tier starts.</summary>
    static (Point, Point) Edge(Rect r, StandSide side) => side switch
    {
        StandSide.North => (r.BottomLeft, r.BottomRight),
        StandSide.South => (r.TopLeft, r.TopRight),
        StandSide.West => (r.TopRight, r.BottomRight),
        StandSide.East => (r.TopLeft, r.BottomLeft),
        _ => (r.TopLeft, r.TopLeft),
    };

    static Color Darken(Color c, double by) => Color.FromRgb((byte)(c.R * (1 - by)), (byte)(c.G * (1 - by)), (byte)(c.B * (1 - by)));

    static void Hatch(DrawingContext ctx, Rect r, IBrush brush, double gap, int slope)
    {
        var pen = new Pen(brush, 1.5);
        using (ctx.PushClip(r))
            for (double x = r.Left - r.Height; x < r.Right + r.Height; x += gap)
                ctx.DrawLine(pen, new Point(x, slope > 0 ? r.Bottom : r.Top), new Point(x + r.Height, slope > 0 ? r.Top : r.Bottom));
    }

    /// <summary>A video screen: a dark panel on the stand's back wall, facing the pitch.</summary>
    static void DrawScreen(DrawingContext ctx, Rect used, StandSide side, bool proposed)
    {
        double len = 0.22, thick = 0.16;
        Rect s = side switch
        {
            StandSide.North => new Rect(used.Center.X - used.Width * len / 2, used.Y + 2, used.Width * len, used.Height * thick),
            StandSide.South => new Rect(used.Center.X - used.Width * len / 2, used.Bottom - 2 - used.Height * thick, used.Width * len, used.Height * thick),
            StandSide.West => new Rect(used.X + 2, used.Center.Y - used.Height * len / 2, used.Width * thick, used.Height * len),
            _ => new Rect(used.Right - 2 - used.Width * thick, used.Center.Y - used.Height * len / 2, used.Width * thick, used.Height * len),
        };
        ctx.DrawRectangle(Solid(Color.Parse("#11161A"), proposed ? 0.4 : 1), proposed ? Dashed(Highlight, 2) : new Pen(Solid(Color.Parse("#7FD3FF")), 1), s, 1.5, 1.5);
    }

    /// <summary>Floodlight pylons at the four corners of the ground: a mast, and a glow for broadcast-standard lights.</summary>
    static void DrawFloodlights(DrawingContext ctx, Rect bounds, GroundDrawing g)
    {
        int level = Math.Max(g.Floodlights, g.ProposedFloodlights ? g.Floodlights + 1 : 0);
        if (level == 0) return;
        double ring = Math.Min(bounds.Width, bounds.Height) * 0.04;
        double r = level >= 2 ? ring * 0.55 : ring * 0.4;
        var inset = bounds.Deflate(ring * 0.5);
        foreach (var p in new[] { inset.TopLeft, inset.TopRight, inset.BottomLeft, inset.BottomRight })
        {
            if (level >= 2)
                ctx.DrawEllipse(new RadialGradientBrush
                {
                    GradientStops = { new GradientStop(Color.FromArgb(150, 255, 247, 200), 0), new GradientStop(Color.FromArgb(0, 255, 247, 200), 1) },
                }, null, p, r * 3, r * 3);
            if (g.ProposedFloodlights) ctx.DrawEllipse(Solid(Colors.White, 0.5), Dashed(Highlight, 2), p, r, r);
            else ctx.DrawEllipse(Solid(Color.Parse("#FFF6C8")), new Pen(Solid(Ink), 1.2), p, r, r);
        }
    }

    static void Label(DrawingContext ctx, Rect r, string name, string? seats, Color colour)
    {
        if (name.Length == 0 && seats is null) return;
        var face = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var top = new FormattedText(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 11, Solid(colour));
        var bottom = seats is null ? null : new FormattedText(seats, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 10, Solid(colour, 0.9));
        double h = (name.Length > 0 ? top.Height : 0) + (bottom?.Height ?? 0);
        double w = Math.Max(name.Length > 0 ? top.Width : 0, bottom?.Width ?? 0);
        if (w > r.Width - 4 || h > r.Height - 2) return;   // no room: the tooltip has it
        var pill = new Rect(r.Center.X - w / 2 - 4, r.Center.Y - h / 2 - 1, w + 8, h + 2);
        if (colour == Colors.White) ctx.DrawRectangle(Solid(Ink, 0.45), null, pill, 3, 3);
        double y = pill.Y + 1;
        if (name.Length > 0)
        {
            ctx.DrawText(top, new Point(r.Center.X - top.Width / 2, y));
            y += top.Height;
        }
        if (bottom is not null) ctx.DrawText(bottom, new Point(r.Center.X - bottom.Width / 2, y));
    }
}
