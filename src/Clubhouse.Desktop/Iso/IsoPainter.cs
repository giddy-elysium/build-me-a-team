using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Clubhouse.App;

namespace Clubhouse.Desktop.Iso;

/// <summary>
/// How a picture looks at the world: the camera's turn and height, the part of the world it must fit, and how outlines
/// thicken with the scale. The stadium and the campuses use the same angle and light; only what they fit differs.
/// </summary>
/// <param name="Extent">The ground the picture must show: x0, y0, x1, y1 in metres.</param>
/// <param name="ZTop">The height the picture leaves room for above the ground.</param>
/// <param name="ZFit">How much of <paramref name="ZTop"/> counts when fitting the height.</param>
/// <param name="Lift">How far the picture is moved down to leave room above, as a share of <paramref name="ZTop"/>.</param>
internal readonly record struct IsoView(double[] Extent, double ZTop, double ZFit = 0.5, double Lift = 0.22, double Rot = 30, double Elev = 38,
    double KMin = double.NegativeInfinity, double KMax = double.PositiveInfinity, double OlwMin = 0.5, double OlwMax = 1.5, double Zoom = 1);

/// <summary>
/// The illustration kit: a raised three-quarter (2:1 isometric) camera, the four looks' light and colour, and drawing
/// primitives in world coordinates (faces lit by their normal, outlines, boxes, glass, awnings, batched crowds, text on
/// a plane). The stadium painter and the campus painter are built on it, so everything the game draws shares one angle,
/// one light and one look.
/// </summary>
internal abstract partial class IsoPainter
{
    protected static Rgb H(string s) => Rgb.Hex(s);

    /// <summary>The green that rings what is chosen and dashes what is proposed.</summary>
    protected static readonly Rgb Highlight = H("#1f9d5c");

    protected readonly GroundLook _look;
    protected readonly IsoPalette S;
    protected readonly double W, Hgt;
    protected readonly bool _night;
    /// <summary>The club's colours, saturated for the look; a white shirt leans on the trim instead.</summary>
    protected readonly Rgb P1, P2;
    protected readonly FontFamily _display;
    protected DrawingContext _ctx = null!;
    protected uint _seed;

    // camera
    protected readonly double ct, st, se, ce, s, cx, cy, k, olw;
    protected readonly double[] L, sd;
    protected readonly (double X, double Y) toCam;

    protected IsoPainter(GroundLook look, double width, double height, FontFamily display, uint kitPrimary, uint kitSecondary, IsoView view)
    {
        _look = look; S = IsoPalette.For(look); W = width; Hgt = height; _night = S.Night; _display = display;
        P1 = Rgb.Of(kitPrimary).Saturate(S.SeatSat);
        P2 = Rgb.Of(kitSecondary).Saturate(S.SeatSat);
        // A white or black kit reads badly as seats against concrete: lean on the other colour.
        if (P1.Lum > 225) (P1, P2) = (P2, P1);
        if (Math.Abs(P1.Lum - P2.Lum) < 18) P2 = P1.Lum > 128 ? P1.Shade(0.55) : P1.Shade(1.6);

        double rot = view.Rot * Math.PI / 180, el = view.Elev * Math.PI / 180;
        ct = Math.Cos(rot); st = Math.Sin(rot); se = Math.Sin(el); ce = Math.Cos(el);
        double[] ext = view.Extent;
        double umin = 1e9, umax = -1e9, vmin = 1e9, vmax = -1e9;
        foreach (var (x, y) in new[] { (ext[0], ext[1]), (ext[2], ext[1]), (ext[2], ext[3]), (ext[0], ext[3]) })
        {
            double u = x * ct - y * st, v = x * st + y * ct;
            umin = Math.Min(umin, u); umax = Math.Max(umax, u); vmin = Math.Min(vmin, v); vmax = Math.Max(vmax, v);
        }
        double zTop = view.ZTop;
        s = Math.Min(W / (umax - umin), Hgt / ((vmax - vmin) * se + zTop * ce * view.ZFit));
        if (view.Zoom != 1) s *= view.Zoom;
        cx = W / 2 - (umin + umax) / 2 * s;
        cy = Hgt / 2 - (vmin + vmax) / 2 * s * se + zTop * ce * s * view.Lift;
        toCam = (st, ct);
        double ll = Math.Sqrt(S.Light[0] * S.Light[0] + S.Light[1] * S.Light[1] + S.Light[2] * S.Light[2]);
        L = [S.Light[0] / ll, S.Light[1] / ll, S.Light[2] / ll];
        sd = [-L[0] / L[2], -L[1] / L[2]];
        k = Math.Clamp(s / 4.4, view.KMin, view.KMax);
        olw = S.Olw * Math.Clamp(k, view.OlwMin, view.OlwMax);
    }

    /// <summary>The next number from the picture's own seeded stream, 0..1: the same seed draws the same picture.</summary>
    protected double Rnd()
    {
        _seed += 0x6D2B79F5;
        uint t = _seed;
        t = (t ^ (t >> 15)) * (t | 1);
        t ^= t + (t ^ (t >> 7)) * (t | 61);
        return ((t ^ (t >> 14)) >> 0) / 4294967296.0;
    }
    protected T Pick<T>(IReadOnlyList<T> a) => a[(int)(Rnd() * a.Count) % a.Count];

    /// <summary>A point in the world (metres) on the picture.</summary>
    public Point P(double x, double y, double z = 0)
    {
        double u = x * ct - y * st, v = x * st + y * ct;
        return new Point(cx + u * s, cy + v * s * se - z * s * ce);
    }
    public Point P(V3 p) => P(p.X, p.Y, p.Z);
    /// <summary>How far back a point on the ground is: things further back are drawn first.</summary>
    protected double Depth(double x, double y) => x * st + y * ct;

    /// <summary>A colour lit by the look's light on a face with this normal.</summary>
    protected Rgb Lit(Rgb c, double nx, double ny, double nz)
    {
        double d = Math.Max(0, nx * L[0] + ny * L[1] + nz * L[2]);
        return c.Shade(S.Amb + S.Dif * d);
    }

    // ---------------------------------------------------------------- drawing helpers
    static readonly Dictionary<(uint, byte), IBrush> BrushCache = [];
    protected static IBrush B(Color c)
    {
        var key = (((uint)c.R << 16) | ((uint)c.G << 8) | c.B, c.A);
        if (!BrushCache.TryGetValue(key, out var b)) BrushCache[key] = b = new SolidColorBrush(c);
        return b;
    }
    protected Pen? Outline(double w = 1) => S.Outline is { } o ? new Pen(B(o.C(0.85)), olw * w) : null;

    protected static StreamGeometry Geo(IReadOnlyList<Point> pts)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(pts[0], true);
            for (int i = 1; i < pts.Count; i++) c.LineTo(pts[i]);
            c.EndFigure(true);
        }
        return g;
    }
    protected void Fill(IReadOnlyList<Point> pts, IBrush? fill, IPen? pen = null)
    {
        if (pts.Count < 3) return;
        _ctx.DrawGeometry(fill, pen, Geo(pts));
    }
    protected void Fill(IReadOnlyList<Point> pts, Color fill, IPen? pen = null) => Fill(pts, B(fill), pen);
    protected void Poly(IEnumerable<V3> pts, Color? fill, IPen? pen = null) => Fill(pts.Select(P).ToList(), fill is { } f ? B(f) : null, pen);
    protected void Face(IEnumerable<V3> pts, Rgb c, double nx, double ny, double nz, double a = 1, IPen? pen = null) => Poly(pts, Lit(c, nx, ny, nz).C(a), pen);
    protected void Line(V3 a, V3 b, Color c, double w, bool dashed = false)
        => _ctx.DrawLine(new Pen(B(c), w, dashed ? new DashStyle([4, 3], 0) : null), P(a), P(b));
    protected void Circle(Point p, double r, Color c, IPen? pen = null) => _ctx.DrawEllipse(B(c), pen, p, Math.Max(0.3, r), Math.Max(0.3, r));
    protected static Pen Dash(Rgb c, double w, double a = 1) => new Pen(B(c.C(a)), w, new DashStyle([3, 2], 0));
    protected static V3[] Rect3(double x0, double y0, double x1, double y1, double z = 0) => [new(x0, y0, z), new(x1, y0, z), new(x1, y1, z), new(x0, y1, z)];

    protected FormattedText Text(string text, double size, Color c, bool bold = true)
        => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(_display, FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Medium), Math.Max(1, size), B(c));

    /// <summary>Draw on a plane in the world: local units are decimetres, x along <paramref name="ux"/>, y along <paramref name="uy"/>.</summary>
    protected DrawingContext.PushedState Plane(V3 o, V3 ux, V3 uy)
    {
        Point O = P(o), X = P(o.X + ux.X * 0.1, o.Y + ux.Y * 0.1, o.Z + ux.Z * 0.1), Y = P(o.X + uy.X * 0.1, o.Y + uy.Y * 0.1, o.Z + uy.Z * 0.1);
        return _ctx.PushTransform(new Matrix(X.X - O.X, X.Y - O.Y, Y.X - O.X, Y.Y - O.Y, O.X, O.Y));
    }

    /// <summary>The convex hull of some points on the picture: a part's outline for clicks.</summary>
    public static Point[] Hull(IEnumerable<Point> input)
    {
        var pts = input.OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        if (pts.Count < 3) return [.. pts];
        static double Cross(Point o, Point a, Point b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var lo = new List<Point>(); var up = new List<Point>();
        foreach (var p in pts) { while (lo.Count >= 2 && Cross(lo[^2], lo[^1], p) <= 0) lo.RemoveAt(lo.Count - 1); lo.Add(p); }
        for (int i = pts.Count - 1; i >= 0; i--) { var p = pts[i]; while (up.Count >= 2 && Cross(up[^2], up[^1], p) <= 0) up.RemoveAt(up.Count - 1); up.Add(p); }
        lo.RemoveAt(lo.Count - 1); up.RemoveAt(up.Count - 1);
        return [.. lo, .. up];
    }

    /// <summary>Many small shapes of a few colours, drawn as one geometry per colour.</summary>
    protected sealed class Batch
    {
        readonly Dictionary<uint, (StreamGeometry G, StreamGeometryContext C)> _by = [];
        readonly List<uint> _order = [];
        StreamGeometryContext For(Rgb c)
        {
            if (!_by.TryGetValue(c.Key, out var e)) { var g = new StreamGeometry(); e = (g, g.Open()); _by[c.Key] = e; _order.Add(c.Key); }
            return e.C;
        }
        public void Rect(Rgb c, double x, double y, double w, double h)
        {
            var g = For(c);
            g.BeginFigure(new Point(x, y), true); g.LineTo(new Point(x + w, y)); g.LineTo(new Point(x + w, y + h)); g.LineTo(new Point(x, y + h)); g.EndFigure(true);
        }
        public void Dot(Rgb c, Point p, double r)
        {
            var g = For(c);
            g.BeginFigure(new Point(p.X + r, p.Y), true);
            for (int i = 1; i < 6; i++) { double a = i * Math.PI / 3; g.LineTo(new Point(p.X + Math.Cos(a) * r, p.Y + Math.Sin(a) * r)); }
            g.EndFigure(true);
        }
        public void Draw(DrawingContext ctx)
        {
            foreach (var key in _order)
            {
                var (g, c) = _by[key];
                c.Dispose();
                ctx.DrawGeometry(B(Color.FromRgb((byte)(key >> 16), (byte)(key >> 8), (byte)key)), null, g);
            }
            _by.Clear(); _order.Clear();
        }
    }

    /// <summary>An ellipse on the picture, turned by <paramref name="turn"/> radians.</summary>
    protected void Oval(Point c, double rx, double ry, double turn, Color col, IPen? pen = null)
    {
        if (turn == 0) { _ctx.DrawEllipse(B(col), pen, c, rx, ry); return; }
        using (_ctx.PushTransform(Matrix.CreateRotation(turn) * Matrix.CreateTranslation(c.X, c.Y)))
            _ctx.DrawEllipse(B(col), pen, new Point(0, 0), rx, ry);
    }

    /// <summary>A solid block: its two sides that face the camera, then its top.</summary>
    protected void Box(double x0, double y0, double x1, double y1, double h, Rgb col, Rgb? top = null, double z0 = 0)
    {
        Poly([new(x0, y1, z0), new(x1, y1, z0), new(x1, y1, z0 + h), new(x0, y1, z0 + h)], Lit(col, 0, 1, 0).C(), Outline(0.6));
        Poly([new(x1, y0, z0), new(x1, y1, z0), new(x1, y1, z0 + h), new(x1, y0, z0 + h)], Lit(col, 1, 0, 0).C(), Outline(0.6));
        Face(Rect3(x0, y0, x1, y1, z0 + h), top ?? col, 0, 0, 1, 1, Outline());
    }

    /// <summary>A glass pavilion with mullions and a flat roof; lit warm at night.</summary>
    protected void GlassBox(double x0, double y0, double x1, double y1, double h, Rgb frame, double z0 = 0)
    {
        var warm = _night ? H("#ffd58a") : S.Glass;
        Poly([new(x0, y1, z0), new(x1, y1, z0), new(x1, y1, z0 + h), new(x0, y1, z0 + h)], warm.C(_night ? 0.9 : 0.85), Outline(0.6));
        Poly([new(x1, y0, z0), new(x1, y1, z0), new(x1, y1, z0 + h), new(x1, y0, z0 + h)], (_night ? warm.Shade(0.8) : S.GlassDark).C(0.9), Outline(0.6));
        for (double x = x0 + 2; x < x1 - 0.5; x += 2) Line(new(x, y1 + 0.02, z0), new(x, y1 + 0.02, z0 + h), frame.C(), 0.6);
        Face(Rect3(x0 - 0.3, y0 - 0.3, x1 + 0.3, y1 + 0.3, z0 + h), frame, 0, 0, 1, 1, Outline());
    }

    /// <summary>A striped awning over a kiosk front.</summary>
    protected void Awning(double x0, double x1, double y, double z, Rgb col)
    {
        const int n = 4;
        for (int i = 0; i < n; i++)
        {
            double a = x0 + (x1 - x0) * i / n, b = x0 + (x1 - x0) * (i + 1) / n;
            Poly([new(a, y, z), new(b, y, z), new(b, y + 1.2, z - 0.7), new(a, y + 1.2, z - 0.7)], (i % 2 == 1 ? H("#ffffff") : col).C(), Outline(0.5));
        }
    }

    // ---------------------------------------------------------------- light and finishing
    protected void Glow(Point c, double r, Color inner)
    {
        var g = new RadialGradientBrush();
        g.GradientStops.Add(new GradientStop(inner, 0));
        g.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(inner.A * 0.35), inner.R, inner.G, inner.B), 0.3));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0, inner.R, inner.G, inner.B), 1));
        _ctx.DrawEllipse(g, null, c, r, r);
    }

    protected void Vignette(Color edge)
    {
        var g = new RadialGradientBrush { RadiusX = new RelativeScalar(0.75, RelativeUnit.Relative), RadiusY = new RelativeScalar(0.75, RelativeUnit.Relative) };
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0, edge.R, edge.G, edge.B), 0.55));
        g.GradientStops.Add(new GradientStop(edge, 1));
        _ctx.DrawRectangle(g, null, new Rect(0, 0, W, Hgt));
    }

    /// <summary>The sky behind everything: the look's gradient from top to bottom.</summary>
    protected void SkyGradient()
    {
        var g = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
        for (int i = 0; i < S.Sky.Length; i++) g.GradientStops.Add(new GradientStop(S.Sky[i].C(), i / (double)(S.Sky.Length - 1)));
        _ctx.DrawRectangle(g, null, new Rect(0, 0, W, Hgt));
    }
}
