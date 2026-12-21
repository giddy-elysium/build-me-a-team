// A frozen copy of the stadium painter as it was before the illustration kit was split out of it (Grounds 2.0 slice G3a).
// AC-124 compares the kit-based painter against this, pixel for pixel. Do not change it.
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Clubhouse.App;
using Clubhouse.Core.Domain;

namespace Clubhouse.Desktop.Tests.Reference;

/// <summary>
/// Paints a <see cref="GroundScene"/> as a raised three-quarter view: the pitch in the middle, each stand built row by
/// row from the pitch outwards, with its crowd, roof, boxes, screen and outer wall; corners fan out between the stands;
/// floodlights, the concourse and the town round it all. One painter draws all four <see cref="GroundLook"/>s: only the
/// palette and a few touches change. It also records where each part was drawn, for clicks and tooltips.
/// </summary>
internal sealed partial class ReferenceStadiumPainter
{
    // ---------------------------------------------------------------- colour
    readonly record struct Rgb(double R, double G, double B)
    {
        public static Rgb Of(uint c) => new((c >> 16) & 255, (c >> 8) & 255, c & 255);
        public static Rgb Hex(string s) { var c = Color.Parse(s); return new(c.R, c.G, c.B); }
        public Rgb Mix(Rgb o, double t) => new(R + (o.R - R) * t, G + (o.G - G) * t, B + (o.B - B) * t);
        /// <summary>Below 1 darker, above 1 towards white.</summary>
        public Rgb Shade(double f) => f <= 1 ? Mix(new(0, 0, 0), 1 - f) : Mix(new(255, 255, 255), Math.Min(1, f - 1));
        public Rgb Saturate(double k) { double g = (R + G + B) / 3; return new(Clamp(g + (R - g) * k), Clamp(g + (G - g) * k), Clamp(g + (B - g) * k)); }
        static double Clamp(double v) => Math.Clamp(v, 0, 255);
        public Color C(double a = 1) => Color.FromArgb((byte)Math.Round(Math.Clamp(a, 0, 1) * 255), (byte)Math.Round(Clamp(R)), (byte)Math.Round(Clamp(G)), (byte)Math.Round(Clamp(B)));
        public uint Key => ((uint)Clamp(R) << 16) | ((uint)Clamp(G) << 8) | (uint)Clamp(B);
    }

    static Rgb H(string s) => Rgb.Hex(s);

    /// <summary>Everything that differs between the looks.</summary>
    sealed class Palette
    {
        public Rgb[] Sky = [];
        public Rgb Ground, Paving, PavingLine, Road, RoadLine, Grass, Grass2, Line, Concrete, Riser, Steel, Roof, Wall, Brick, Glass, GlassDark, Trunk, PlinthSide;
        public Rgb? Fascia, Figure, Outline;
        public double RoofAlpha = 1, FarRoof = 0.3, SeatSat = 1, Crowd = 0.9, Olw = 0.8, Amb = 0.6, Dif = 0.5, Shadow = 0.2, People = 1;
        public double[] Light = [0.5, 0.55, 0.67];
        public Rgb[] Tree = [], Hoard = [], Car = [];
        public bool Plinth, Night, Houses, Columns, Haze, Worn, Fanzone, Blimp, Flags, Tilt;
    }

    static Palette PaletteFor(GroundLook look) => look switch
    {
        GroundLook.Miniature => new Palette
        {
            Sky = [H("#e9e5dc"), H("#cfc8bb")], Ground = H("#dfe3d3"), Plinth = true, PlinthSide = H("#b9b09f"), Paving = H("#efebe3"), PavingLine = H("#e1dbd0"),
            Road = H("#cfcac0"), RoadLine = H("#f6f3ec"), Grass = H("#9cc77f"), Grass2 = H("#8fbb72"), Line = H("#ffffff"), Concrete = H("#ece8e0"), Riser = H("#dcd6cb"),
            Steel = H("#d4d6d8"), Roof = H("#ffffff"), RoofAlpha = 0.42, FarRoof = 0.26, Fascia = H("#f6f5f1"), Wall = H("#efebe4"), Brick = H("#d8b9a3"),
            Glass = H("#b9d2de"), GlassDark = H("#93b0bf"), SeatSat = 0.55, Crowd = 0.16, Figure = H("#ffffff"), Outline = H("#b8b1a4"), Olw = 0.6,
            Tree = [H("#b5cfa3"), H("#a3c28f"), H("#c3d8b2")], Trunk = H("#b59b7d"), Amb = 0.66, Dif = 0.42, Shadow = 0.13, Light = [0.55, 0.45, 0.7], Tilt = true,
            Hoard = [H("#f1efe9"), H("#e4e0d8")], Car = [H("#ffffff"), H("#eeeeee"), H("#dcdcdc"), H("#c9c9c9")], People = 0.25,
        },
        GroundLook.Heritage => new Palette
        {
            Sky = [H("#c4c9c6"), H("#e8e3d7")], Ground = H("#7f9a69"), Paving = H("#b9b2a6"), PavingLine = H("#a39b8e"), Road = H("#5d5a57"), RoadLine = H("#d9d3c4"),
            Grass = H("#5f9a4c"), Grass2 = H("#568e44"), Line = H("#f4f1e8"), Concrete = H("#bdb7ab"), Riser = H("#a59e91"), Steel = H("#3d4a46"), Roof = H("#6f7c74"),
            RoofAlpha = 1, FarRoof = 0.42, Fascia = H("#2f4a3f"), Wall = H("#c9bfae"), Brick = H("#93492f"), Glass = H("#9fb2b5"), GlassDark = H("#6e8487"),
            SeatSat = 0.8, Crowd = 0.72, Outline = H("#3a3631"), Olw = 0.55, Tree = [H("#5f7d4a"), H("#4f6d3d"), H("#6b8a55")], Trunk = H("#5a4636"),
            Amb = 0.72, Dif = 0.3, Shadow = 0.08, Light = [0.3, 0.6, 0.75], Houses = true, Columns = true,
            Hoard = [H("#2f4a3f"), H("#e9dfc7"), H("#7a1f3d"), H("#c9a227")], Car = [H("#5c6b73"), H("#7a1f3d"), H("#2f4a3f"), H("#d8d2c4"), H("#3b3b3b")], People = 0.6, Haze = true, Worn = true,
        },
        GroundLook.Matchday => new Palette
        {
            Night = true, Sky = [H("#060a1c"), H("#15173b"), H("#3d2753"), H("#b8573f")], Ground = H("#1a281f"), Paving = H("#3a3e44"), PavingLine = H("#2f3338"),
            Road = H("#202328"), RoadLine = H("#6b6f77"), Grass = H("#3fae5c"), Grass2 = H("#35a052"), Line = H("#ffffff"), Concrete = H("#6c7179"), Riser = H("#565b63"),
            Steel = H("#8b93a0"), Roof = H("#2a3140"), RoofAlpha = 0.62, FarRoof = 0.3, Wall = H("#3a3f4a"), Brick = H("#5b3a33"), Glass = H("#33475e"), GlassDark = H("#1c2a3a"),
            SeatSat = 1.05, Crowd = 1, Tree = [H("#1d3324"), H("#18301f"), H("#223a29")], Trunk = H("#141c17"), Amb = 0.42, Dif = 0.3, Shadow = 0, Light = [0.4, 0.5, 0.75],
            Hoard = [H("#00e5ff"), H("#ff3d7f"), H("#ffd600"), H("#76ff03"), H("#ffffff")], Car = [H("#30343c"), H("#3a3f48"), H("#2a2e35"), H("#454b55")], People = 1, Flags = true,
        },
        _ => new Palette
        {
            Sky = [H("#4fb3f6"), H("#bfe8ff")], Ground = H("#7ccf5a"), Paving = H("#f4e9d4"), PavingLine = H("#e6d6b8"), Road = H("#59606b"), RoadLine = H("#ffffff"),
            Grass = H("#4cb35a"), Grass2 = H("#3fa24e"), Line = H("#ffffff"), Concrete = H("#e9e4da"), Riser = H("#cfc7b8"), Steel = H("#e8ecef"), Roof = H("#ffffff"),
            RoofAlpha = 0.55, FarRoof = 0.24, Wall = H("#f2efe8"), Brick = H("#c2583b"), Glass = H("#7fd0f0"), GlassDark = H("#3a93c4"), SeatSat = 1.15, Crowd = 0.95,
            Outline = H("#1f2f38"), Olw = 0.9, Tree = [H("#4fbf4a"), H("#3aa83d"), H("#67cf55")], Trunk = H("#8a5a33"), Amb = 0.62, Dif = 0.55, Shadow = 0.22,
            Hoard = [H("#ffcc00"), H("#1e88e5"), H("#e53935"), H("#43a047"), H("#8e24aa"), H("#ff7043")], Car = [H("#e53935"), H("#1e88e5"), H("#fdd835"), H("#ffffff"), H("#43a047"), H("#fb8c00")],
            People = 1, Fanzone = true, Blimp = true, Flags = true,
        },
    };

    static readonly Rgb Highlight = H("#1f9d5c");

    // ---------------------------------------------------------------- set up
    readonly GroundScene _g;
    readonly GroundLook _look;
    readonly Palette S;
    readonly double W, Hgt;
    readonly bool _night;
    readonly Rgb P1, P2;
    readonly FontFamily _display;
    DrawingContext _ctx = null!;
    uint _seed;

    // camera
    readonly double ct, st, se, ce, s, cx, cy, k, olw;
    readonly double[] L, sd;
    readonly (double X, double Y) toCam;

    /// <summary>Where each part was drawn, front-most last; and the pitch.</summary>
    public List<(int Side, Point[] Outline)> Regions { get; } = [];
    public Point[] PitchOutline { get; private set; } = [];

    public ReferenceStadiumPainter(GroundScene g, GroundLook look, double width, double height, FontFamily display)
    {
        _g = g; _look = look; S = PaletteFor(look); W = width; Hgt = height; _night = S.Night; _display = display;
        P1 = Rgb.Of(g.KitPrimary).Saturate(S.SeatSat);
        P2 = Rgb.Of(g.KitSecondary).Saturate(S.SeatSat);
        // A white or black kit reads badly as seats against concrete: lean on the other colour.
        if (Lum(P1) > 225) (P1, P2) = (P2, P1);
        if (Math.Abs(Lum(P1) - Lum(P2)) < 18) P2 = Lum(P1) > 128 ? P1.Shade(0.55) : P1.Shade(1.6);
        _seed = 20261216u ^ g.KitPrimary;

        double rot = 30 * Math.PI / 180, el = 38 * Math.PI / 180;
        ct = Math.Cos(rot); st = Math.Sin(rot); se = Math.Sin(el); ce = Math.Cos(el);
        double[] ext = S.Plinth ? [-136, -140, 136, 118] : g.InTown ? [-100, -84, 100, 84] : [-84, -70, 84, 70];
        double umin = 1e9, umax = -1e9, vmin = 1e9, vmax = -1e9;
        foreach (var (x, y) in new[] { (ext[0], ext[1]), (ext[2], ext[1]), (ext[2], ext[3]), (ext[0], ext[3]) })
        {
            double u = x * ct - y * st, v = x * st + y * ct;
            umin = Math.Min(umin, u); umax = Math.Max(umax, u); vmin = Math.Min(vmin, v); vmax = Math.Max(vmax, v);
        }
        const double zTop = 64;
        s = Math.Min(W / (umax - umin), Hgt / ((vmax - vmin) * se + zTop * ce * 0.5));
        cx = W / 2 - (umin + umax) / 2 * s;
        cy = Hgt / 2 - (vmin + vmax) / 2 * s * se + zTop * ce * s * 0.22;
        toCam = (st, ct);
        double ll = Math.Sqrt(S.Light[0] * S.Light[0] + S.Light[1] * S.Light[1] + S.Light[2] * S.Light[2]);
        L = [S.Light[0] / ll, S.Light[1] / ll, S.Light[2] / ll];
        sd = [-L[0] / L[2], -L[1] / L[2]];
        k = s / 4.4;
        olw = S.Olw * Math.Clamp(k, 0.5, 1.5);
    }

    static double Lum(Rgb c) => 0.3 * c.R + 0.59 * c.G + 0.11 * c.B;

    double Rnd()
    {
        _seed += 0x6D2B79F5;
        uint t = _seed;
        t = (t ^ (t >> 15)) * (t | 1);
        t ^= t + (t ^ (t >> 7)) * (t | 61);
        return ((t ^ (t >> 14)) >> 0) / 4294967296.0;
    }
    T Pick<T>(IReadOnlyList<T> a) => a[(int)(Rnd() * a.Count) % a.Count];

    Point P(double x, double y, double z = 0)
    {
        double u = x * ct - y * st, v = x * st + y * ct;
        return new Point(cx + u * s, cy + v * s * se - z * s * ce);
    }
    Point P(V3 p) => P(p.X, p.Y, p.Z);
    double Depth(double x, double y) => x * st + y * ct;

    readonly record struct V3(double X, double Y, double Z);

    Rgb Lit(Rgb c, double nx, double ny, double nz)
    {
        double d = Math.Max(0, nx * L[0] + ny * L[1] + nz * L[2]);
        return c.Shade(S.Amb + S.Dif * d);
    }

    // ---------------------------------------------------------------- drawing helpers
    static readonly Dictionary<(uint, byte), IBrush> BrushCache = [];
    static IBrush B(Color c)
    {
        var key = (((uint)c.R << 16) | ((uint)c.G << 8) | c.B, c.A);
        if (!BrushCache.TryGetValue(key, out var b)) BrushCache[key] = b = new SolidColorBrush(c);
        return b;
    }
    Pen? Outline(double w = 1) => S.Outline is { } o ? new Pen(B(o.C(0.85)), olw * w) : null;

    static StreamGeometry Geo(IReadOnlyList<Point> pts)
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
    void Fill(IReadOnlyList<Point> pts, IBrush? fill, IPen? pen = null)
    {
        if (pts.Count < 3) return;
        _ctx.DrawGeometry(fill, pen, Geo(pts));
    }
    void Fill(IReadOnlyList<Point> pts, Color fill, IPen? pen = null) => Fill(pts, B(fill), pen);
    void Poly(IEnumerable<V3> pts, Color? fill, IPen? pen = null) => Fill(pts.Select(P).ToList(), fill is { } f ? B(f) : null, pen);
    void Face(IEnumerable<V3> pts, Rgb c, double nx, double ny, double nz, double a = 1, IPen? pen = null) => Poly(pts, Lit(c, nx, ny, nz).C(a), pen);
    void Line(V3 a, V3 b, Color c, double w, bool dashed = false)
        => _ctx.DrawLine(new Pen(B(c), w, dashed ? new DashStyle([4, 3], 0) : null), P(a), P(b));
    void Circle(Point p, double r, Color c, IPen? pen = null) => _ctx.DrawEllipse(B(c), pen, p, Math.Max(0.3, r), Math.Max(0.3, r));
    static Pen Dash(Rgb c, double w, double a = 1) => new Pen(B(c.C(a)), w, new DashStyle([3, 2], 0));
    static V3[] Rect3(double x0, double y0, double x1, double y1, double z = 0) => [new(x0, y0, z), new(x1, y0, z), new(x1, y1, z), new(x0, y1, z)];

    FormattedText Text(string text, double size, Color c, bool bold = true)
        => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(_display, FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Medium), Math.Max(1, size), B(c));

    /// <summary>Draw on a plane in the world: local units are decimetres, x along <paramref name="ux"/>, y along <paramref name="uy"/>.</summary>
    DrawingContext.PushedState Plane(V3 o, V3 ux, V3 uy)
    {
        Point O = P(o), X = P(o.X + ux.X * 0.1, o.Y + ux.Y * 0.1, o.Z + ux.Z * 0.1), Y = P(o.X + uy.X * 0.1, o.Y + uy.Y * 0.1, o.Z + uy.Z * 0.1);
        return _ctx.PushTransform(new Matrix(X.X - O.X, X.Y - O.Y, Y.X - O.X, Y.Y - O.Y, O.X, O.Y));
    }

    static Point[] Hull(IEnumerable<Point> input)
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
    sealed class Batch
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

    // ---------------------------------------------------------------- the ground's layout
    const double PX = 52.5, PY = 34;

    /// <summary>Each side's front line (A to B, along the pitch edge) and its outward normal.</summary>
    static readonly Dictionary<StandSide, ((double X, double Y) A, (double X, double Y) B, (double X, double Y) N)> Sides = new()
    {
        [StandSide.North] = ((-56, -40), (56, -40), (0, -1)),
        [StandSide.South] = ((-56, 40), (56, 40), (0, 1)),
        [StandSide.West] = ((-59, -37), (-59, 37), (-1, 0)),
        [StandSide.East] = ((59, -37), (59, 37), (1, 0)),
    };
    /// <summary>The stands each corner joins: (stand, its end) twice.</summary>
    static readonly Dictionary<StandSide, (StandSide A, int EndA, StandSide B, int EndB)> Corners = new()
    {
        [StandSide.NorthWest] = (StandSide.North, 0, StandSide.West, 0),
        [StandSide.NorthEast] = (StandSide.North, 1, StandSide.East, 0),
        [StandSide.SouthWest] = (StandSide.West, 1, StandSide.South, 0),
        [StandSide.SouthEast] = (StandSide.East, 1, StandSide.South, 1),
    };

    sealed class Row { public double D0, D1, Zb, Z; public bool Terrace, Proposed; public int Tier, Index, Count; }
    sealed class Deck { public double D0, Z0, Z1; public bool Boxes, Back, Proposed; }
    sealed class RoofShape { public double Df, Db, Zf, Zb; public string Style = "columns"; public bool Proposed; }
    sealed class Profile { public List<Row> Rows = []; public List<Deck> Decks = []; public double Back, Top; public RoofShape? Roof; public bool Grass; }

    /// <summary>A part placed on the ground: where its front line runs and how its rows step back.</summary>
    sealed class Placed
    {
        public required ScenePart Part;
        public required Func<double, double, double, V3> Wf;   // (along 0..1, depth from the front, height) to the world
        public (double X, double Y) N, T;
        public double Len;
        public required Profile Prof;
        public bool Far;
    }

    Profile ProfileOf(ScenePart part)
    {
        var pr = new Profile();
        if (!part.IsBuilt) { pr.Grass = !part.IsCorner; pr.Back = 15; pr.Top = 3; return pr; }
        double d = 1.2, z = 0.8;
        for (int ti = 0; ti < part.Tiers.Count; ti++)
        {
            var tier = part.Tiers[ti];
            if (tier.AllRows == 0) continue;
            if (ti > 0)
            {
                pr.Decks.Add(new Deck { D0 = d + 0.4, Z0 = z, Z1 = z + 3.6, Boxes = part.Tiers[ti - 1].Boxes || tier.Boxes, Proposed = tier.Rows == 0 });
                d += 1.0; z += 4.6;
            }
            double dep = tier.Terrace ? 0.62 : 0.8, rise = tier.Terrace ? 0.34 : ti == 0 ? 0.42 : 0.58;
            for (int i = 0; i < tier.AllRows; i++)
                pr.Rows.Add(new Row { D0 = d + i * dep, D1 = d + (i + 1) * dep, Zb = z + i * rise, Z = z + (i + 1) * rise, Terrace = tier.Terrace, Proposed = i >= tier.Rows, Tier = ti + 1, Index = i, Count = tier.AllRows });
            d += tier.AllRows * dep; z += tier.AllRows * rise;
        }
        if (part.Tiers.Count == 1 && part.Tiers[0].Boxes)
        {
            pr.Decks.Add(new Deck { D0 = d + 0.2, Z0 = z, Z1 = z + 3.2, Boxes = true, Back = true });
            d += 1.6; z += 3.4;
        }
        pr.Back = d + 0.8; pr.Top = z;
        if (part.Roof || part.ProposedRoof)
        {
            bool two = part.Tiers.Count(t => t.AllRows > 0) > 1;
            int rows = pr.Rows.Count;
            string style = S.Columns || (!two && rows < 16) ? "columns" : two ? "truss" : "cantilever";
            pr.Roof = new RoofShape
            {
                Df = two ? 1 : 1.6, Db = pr.Back + 0.6, Zf = pr.Top + (two ? 6 : 4.4), Zb = pr.Top + (two ? 6.8 : rows >= 18 ? 6.2 : 3.4),
                Style = style, Proposed = !part.Roof,
            };
        }
        return pr;
    }

    Placed Place(ScenePart part)
    {
        var side = (StandSide)part.Side;
        var prof = ProfileOf(part);
        if (!part.IsCorner)
        {
            var (a, b, n) = Sides[side];
            double f0 = (1 - part.Span) / 2, f1 = 1 - f0;
            var A = (X: a.X + (b.X - a.X) * f0, Y: a.Y + (b.Y - a.Y) * f0);
            var Bp = (X: a.X + (b.X - a.X) * f1, Y: a.Y + (b.Y - a.Y) * f1);
            double len = Math.Sqrt((Bp.X - A.X) * (Bp.X - A.X) + (Bp.Y - A.Y) * (Bp.Y - A.Y));
            return new Placed
            {
                Part = part, Prof = prof, N = n, T = ((Bp.X - A.X) / len, (Bp.Y - A.Y) / len), Len = len,
                Wf = (f, d, z) => new V3(A.X + (Bp.X - A.X) * f + n.X * d, A.Y + (Bp.Y - A.Y) * f + n.Y * d, z),
                Far = n.X * toCam.X + n.Y * toCam.Y < 0,
            };
        }
        var (sa, ea, sb, eb) = Corners[side];
        var (aa, ab, na) = Sides[sa];
        var (ba, bb, nb) = Sides[sb];
        var e1 = ea == 0 ? aa : ab;
        var e2 = eb == 0 ? ba : bb;
        V3 W(double f, double d, double z)
        {
            double x1 = e1.X + na.X * d, y1 = e1.Y + na.Y * d, x2 = e2.X + nb.X * d, y2 = e2.Y + nb.Y * d;
            return new V3(x1 + (x2 - x1) * f, y1 + (y2 - y1) * f, z);
        }
        double nx = na.X + nb.X, ny = na.Y + nb.Y, nl = Math.Sqrt(nx * nx + ny * ny);
        double tx = e2.X - e1.X, ty = e2.Y - e1.Y, tl = Math.Max(1e-6, Math.Sqrt(tx * tx + ty * ty));
        var p0 = W(0, 10, 0); var p1 = W(1, 10, 0);
        return new Placed
        {
            Part = part, Prof = prof, N = (nx / nl, ny / nl), T = (tx / tl, ty / tl), Len = Math.Sqrt((p1.X - p0.X) * (p1.X - p0.X) + (p1.Y - p0.Y) * (p1.Y - p0.Y)),
            Wf = W, Far = nx * toCam.X + ny * toCam.Y < 0,
        };
    }

    // ---------------------------------------------------------------- the whole picture
    public void Paint(DrawingContext ctx)
    {
        _ctx = ctx;
        Regions.Clear();
        Marks.Clear();
        var placed = _g.Parts.ToDictionary(p => (StandSide)p.Side, Place);

        Sky();
        GroundAndSurroundings(out var props);
        DrawProps(props, v => v < -48);
        Pitch();
        PitchCare();
        Shadows(placed.Values);

        var towers = new Dictionary<string, (double X, double Y)> { ["NW"] = (-84, -62), ["NE"] = (84, -62), ["SW"] = (-84, 62), ["SE"] = (84, 62) };
        void Part(StandSide side) { if (placed.TryGetValue(side, out var p)) DrawPart(p); }
        Tower(towers["NW"]);
        Part(StandSide.NorthWest); Part(StandSide.North);
        if (placed.TryGetValue(StandSide.North, out var north) && north.Part.IsBuilt && north.Part.Capacity > 0) { Dugouts(); Tunnel(); }
        Part(StandSide.West);
        Goal(-1);
        foreach (var c in placed.Values.Where(p => p.Part.State == "building")) Crane(c);
        Tower(towers["NE"]);
        Part(StandSide.NorthEast); Part(StandSide.SouthWest);
        Hoardings(); Goal(1); CornerFlags();
        Tower(towers["SW"]);
        Part(StandSide.East); Part(StandSide.South); Part(StandSide.SouthEast);
        Tower(towers["SE"]);
        CameraWires();
        DrawProps(props, _ => true);
        Finish();
        Selection();
        Labels(placed);
    }

    // ---------------------------------------------------------------- sky and ground
    void Sky()
    {
        var g = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
        for (int i = 0; i < S.Sky.Length; i++) g.GradientStops.Add(new GradientStop(S.Sky[i].C(), i / (double)(S.Sky.Length - 1)));
        _ctx.DrawRectangle(g, null, new Rect(0, 0, W, Hgt));
        if (S.Blimp && _g.InTown)
        {
            double bx = W * 0.82, by = Hgt * 0.1, rx = 70 * k, ry = 22 * k;
            using (_ctx.PushTransform(Matrix.CreateTranslation(bx, by)))
            {
                _ctx.DrawEllipse(B(P1.C()), new Pen(B((S.Outline ?? H("#000000")).C()), 1.5), new Point(0, 0), rx, ry);
                _ctx.DrawEllipse(B(Color.FromArgb(64, 255, 255, 255)), null, new Point(0, -ry * 0.35), rx * 0.85, ry * 0.35);
                Fill([new(rx * 0.75, 0), new(rx * 1.05, -ry * 0.9), new(rx * 1.05, ry * 0.9)], P2.C(), new Pen(B((S.Outline ?? H("#000000")).C()), 1.5));
                var t = Text(_g.TownName, 15 * k, Colors.White);
                if (t.Width < rx * 1.6) _ctx.DrawText(t, new Point(-6 * k - t.Width / 2, -t.Height / 2));
                _ctx.DrawRectangle(B(H("#263238").C()), null, new Rect(-12 * k, ry - 1, 24 * k, 7 * k));
            }
        }
    }

    readonly record struct Prop(double V, Action Draw);

    void GroundAndSurroundings(out List<Prop> props)
    {
        props = [];
        var list = props;
        double[] pl = [-126, -134, 126, 110];
        double[] gx = S.Plinth ? pl : [-600, -500, 600, 500];
        if (S.Plinth)
        {
            const double d = -9;
            // A soft shadow under the model, built up from a few widening layers.
            for (int i = 4; i >= 1; i--)
            {
                double o = i * 4 * k;
                Fill(new[] { P(pl[0], pl[3], d), P(pl[2], pl[3], d), P(pl[2], pl[1], d), P(pl[0], pl[1], d) }.Select(q => new Point(q.X + o, q.Y + o)).ToList(), Color.FromArgb(22, 60, 50, 35));
            }
            Poly([new(pl[0], pl[3], 0), new(pl[2], pl[3], 0), new(pl[2], pl[3], d), new(pl[0], pl[3], d)], S.PlinthSide.Shade(1.05).C());
            Poly([new(pl[2], pl[1], 0), new(pl[2], pl[3], 0), new(pl[2], pl[3], d), new(pl[2], pl[1], d)], S.PlinthSide.Shade(0.88).C());
            Poly([new(pl[0], pl[3], d * 0.8), new(pl[2], pl[3], d * 0.8), new(pl[2], pl[3], d), new(pl[0], pl[3], d)], S.PlinthSide.Shade(0.8).C());
            Poly([new(pl[2], pl[1], d * 0.8), new(pl[2], pl[3], d * 0.8), new(pl[2], pl[3], d), new(pl[2], pl[1], d)], S.PlinthSide.Shade(0.7).C());
        }
        Poly(Rect3(gx[0], gx[1], gx[2], gx[3]), S.Ground.C());
        DrawingContext.PushedState? clip = null;
        if (S.Plinth)
        {
            Line(new(pl[0], pl[3], 0), new(pl[2], pl[3], 0), Color.FromArgb(204, 255, 255, 255), 1.2);
            Line(new(pl[2], pl[1], 0), new(pl[2], pl[3], 0), Color.FromArgb(153, 255, 255, 255), 1.2);
            clip = _ctx.PushGeometryClip(Geo(Rect3(pl[0], pl[1], pl[2], pl[3]).Select(P).ToList()));
        }
        else
            for (int i = 0; i < 220; i++)
            {
                double x = -300 + Rnd() * 600, y = -250 + Rnd() * 500;
                if (Math.Abs(x) < 105 && Math.Abs(y) < 90) continue;
                var p = P(x, y, 0);
                _ctx.DrawEllipse(B(S.Ground.Shade(0.9 + Rnd() * 0.15).C(0.5)), null, p, (4 + Rnd() * 10) * s, (2 + Rnd() * 5) * s * se);
            }

        bool town = _g.InTown;
        int ext = Math.Max(_g.Exterior, _g.ProposedExterior ? _g.Exterior + 1 : 0);
        if (town)
        {
            var paving = _g.Exterior == 0 ? S.Road.Shade(1.25) : S.Paving;
            Poly(Rect3(-104, -88, 104, 88), paving.C(), S.Outline is { } o ? new Pen(B(o.C(0.4)), olw) : null);
            if (_g.Exterior > 0)
            {
                for (double x = -98; x < 104; x += 6) Line(new(x, -88, 0), new(x, 88, 0), S.PavingLine.C(0.55), 0.6);
                for (double y = -82; y < 88; y += 6) Line(new(-104, y, 0), new(104, y, 0), S.PavingLine.C(0.55), 0.6);
            }
            if (_g.ProposedExterior) Poly(Rect3(-103, -87, 103, 87), null, Dash(Highlight, 2));
            Poly(Rect3(-600, 95, 600, 104), S.Road.C());
            Poly(Rect3(-118, -500, -109, 95), S.Road.C());
            for (double x = -300; x < 300; x += 8) Line(new(x, 99.5, 0), new(x + 4, 99.5, 0), S.RoadLine.C(0.8), 1);
            for (double y = -400; y < 95; y += 8) Line(new(-113.5, y, 0), new(-113.5, y + 4, 0), S.RoadLine.C(0.8), 1);
            Poly(Rect3(70, 64, 102, 88), S.Road.Shade(1.15).C());
            for (double x = 71; x < 102; x += 3) { Line(new(x, 64.5, 0), new(x, 70, 0), S.RoadLine.C(0.7), 0.7); Line(new(x, 82, 0), new(x, 87.5, 0), S.RoadLine.C(0.7), 0.7); }
        }
        else
        {
            Poly(Rect3(-75, -62, 75, 62), S.Ground.Shade(1.06).C());
            Poly(Rect3(-4, 62, 4, 104), S.Paving.Shade(0.95).C());
        }
        clip?.Dispose();

        bool InModel(double x, double y) => !S.Plinth || (x > pl[0] + 3 && x < pl[2] - 3 && y > pl[1] + 3 && y < pl[3] - 3);
        void Add(double x, double y, Action a) { if (InModel(x, y)) list.Add(new Prop(Depth(x, y), a)); }

        void Tree(double x, double y, double h, double r)
        {
            var baseCol = Pick(S.Tree);
            Add(x, y, () =>
            {
                if (S.Shadow > 0) { var sp = P(x + sd[0] * h * 0.8, y + sd[1] * h * 0.8, 0); _ctx.DrawEllipse(B(Color.FromArgb((byte)(S.Shadow * 0.9 * 255), 0, 0, 0)), null, sp, r * s * 1.1, r * s * se * 1.1); }
                Line(new(x, y, 0), new(x, y, h * 0.6), S.Trunk.C(), Math.Max(1, 0.5 * s));
                var c = P(x, y, h); double R = r * s;
                Circle(new Point(c.X, c.Y + R * 0.15), R, baseCol.Shade(_night ? 0.9 : 0.82).C(), Outline(0.8));
                Circle(new Point(c.X - R * 0.18, c.Y - R * 0.05), R * 0.78, baseCol.C());
                Circle(new Point(c.X - R * 0.32, c.Y - R * 0.3), R * 0.38, baseCol.Shade(_night ? 1.05 : 1.18).C());
            });
        }
        void Car(double x, double y, Rgb col) => Add(x, y, () =>
        {
            const double l = 2.2, w = 0.95, h = 1.3;
            Face(Rect3(x - w, y - l, x + w, y + l, h * 0.55), col, 0, 0, 1);
            Poly([new(x + w, y - l, 0), new(x + w, y + l, 0), new(x + w, y + l, h * 0.55), new(x + w, y - l, h * 0.55)], Lit(col, 1, 0, 0).C());
            Poly([new(x - w, y + l, 0), new(x + w, y + l, 0), new(x + w, y + l, h * 0.55), new(x - w, y + l, h * 0.55)], Lit(col, 0, 1, 0).C());
            Face(Rect3(x - w * 0.8, y - l * 0.45, x + w * 0.8, y + l * 0.5, h), col.Shade(0.95), 0, 0, 1);
        });
        void House(double x, double y, double w, double dep, double h, Rgb col)
        {
            var door = Pick(new[] { H("#2f4a3f"), H("#7a1f3d"), H("#1e3a5f"), H("#3b3b3b") });
            Add(x, y + dep / 2, () =>
            {
                double x0 = x, x1 = x + w, y0 = y, y1 = y + dep;
                Poly([new(x0, y1, 0), new(x1, y1, 0), new(x1, y1, h), new(x0, y1, h)], Lit(col, 0, 1, 0).C(), Outline(0.6));
                Poly([new(x1, y0, 0), new(x1, y1, 0), new(x1, y1, h), new(x1, y0, h)], Lit(col, 1, 0, 0).C());
                Poly([new(x0, y0 + dep / 2, h + 3), new(x1, y0 + dep / 2, h + 3), new(x1, y1, h), new(x0, y1, h)], Lit(H("#4b4f55"), 0, 0.6, 0.8).C(), Outline(0.6));
                Poly([new(x1, y0, h), new(x1, y1, h), new(x1, y0 + dep / 2, h + 3)], Lit(col, 1, 0, 0).C());
                Face(Rect3(x0 + 1, y0 + 2, x0 + 2.2, y0 + 3, h + 2), H("#7a4a3a"), 0, 0, 1);
                var win = _night ? H("#ffcf7a").C() : S.GlassDark.C();
                foreach (var zz in new[] { 1.2, h * 0.6 })
                {
                    Poly([new(x0 + 1, y1 + 0.05, zz), new(x0 + 2.4, y1 + 0.05, zz), new(x0 + 2.4, y1 + 0.05, zz + 1.4), new(x0 + 1, y1 + 0.05, zz + 1.4)], win);
                    if (zz < 2) Poly([new(x0 + 3.4, y1 + 0.05, 0), new(x0 + 4.4, y1 + 0.05, 0), new(x0 + 4.4, y1 + 0.05, 2.2), new(x0 + 3.4, y1 + 0.05, 2.2)], door.C());
                    else Poly([new(x0 + 3.2, y1 + 0.05, zz), new(x0 + 4.6, y1 + 0.05, zz), new(x0 + 4.6, y1 + 0.05, zz + 1.4), new(x0 + 3.2, y1 + 0.05, zz + 1.4)], win);
                }
            });
        }
        void Block(double x0, double h, Rgb col)
        {
            double x1 = x0 + 13, y0 = -128, y1 = -112;
            var lit = Enumerable.Range(0, 40).Select(_ => _night && Rnd() < 0.55).ToArray();
            Add(x0, y1, () =>
            {
                Poly([new(x0, y1, 0), new(x1, y1, 0), new(x1, y1, h), new(x0, y1, h)], Lit(col, 0, 1, 0).C(), Outline(0.6));
                Poly([new(x1, y0, 0), new(x1, y1, 0), new(x1, y1, h), new(x1, y0, h)], Lit(col, 1, 0, 0).C(), Outline(0.6));
                Face(Rect3(x0, y0, x1, y1, h), col, 0, 0, 1, 1, Outline());
                int i = 0;
                for (double zz = 2; zz < h - 1.5; zz += 3)
                    for (double xx = x0 + 1; xx < x1 - 1; xx += 2.4)
                        Poly([new(xx, y1 + 0.05, zz), new(xx + 1.3, y1 + 0.05, zz), new(xx + 1.3, y1 + 0.05, zz + 1.5), new(xx, y1 + 0.05, zz + 1.5)],
                             lit[i++ % lit.Length] ? H("#ffcf7a").C(0.95) : S.GlassDark.C(_night ? 0.6 : 0.8));
            });
        }
        void Tent(double x, double y, Rgb c1, Rgb c2) => Add(x, y, () =>
        {
            const double h = 2.4, a = 2.5;
            Poly([new(x - a, y + a, 0), new(x + a, y + a, 0), new(x + a, y + a, h), new(x - a, y + a, h)], Lit(H("#ffffff"), 0, 1, 0).C(), Outline());
            Poly([new(x + a, y - a, 0), new(x + a, y + a, 0), new(x + a, y + a, h), new(x + a, y - a, h)], Lit(H("#ffffff"), 1, 0, 0).C(), Outline());
            var top = new V3(x, y, h + 2.6);
            Poly([new(x - a, y + a, h), new(x + a, y + a, h), top], Lit(c1, 0, 0.7, 0.7).C(), Outline());
            Poly([new(x + a, y + a, h), new(x + a, y - a, h), top], Lit(c2, 0.7, 0, 0.7).C(), Outline());
        });
        void Flag(double x, double y, double h, Rgb col) => Add(x, y, () =>
        {
            Line(new(x, y, 0), new(x, y, h), (_night ? H("#9aa3ad") : H("#6b7280")).C(), Math.Max(0.8, 0.12 * s));
            const double w = 2.6, fh = 1.6;
            Poly([new(x, y, h), new(x + w * 0.5 * ct, y - w * 0.5 * st, h - 0.15), new(x + w * ct, y - w * st, h - 0.05), new(x + w * ct, y - w * st, h - fh), new(x + w * 0.5 * ct, y - w * 0.5 * st, h - fh - 0.2), new(x, y, h - fh)], col.C(), Outline(0.6));
        });
        var skins = new[] { H("#f1c27d"), H("#e0ac69"), H("#c68642"), H("#8d5524"), H("#ffdbac") };
        void Person(double x, double y, Rgb col)
        {
            var skin = S.Figure ?? Pick(skins);
            Add(x, y, () =>
            {
                var p = P(x, y, 0); double h = 1.7 * s * ce;
                _ctx.DrawRectangle(B(col.C()), null, new Rect(p.X - 0.22 * s, p.Y - h * 0.85, 0.44 * s, h * 0.6));
                Circle(new Point(p.X, p.Y - h * 0.95), 0.16 * s, skin.C());
            });
        }

        if (town)
        {
            for (double x = -300; x < 300; x += 11) if (Math.Abs(x) > 6) Tree(x + Rnd() * 2, 91 - Rnd(), 7 + Rnd() * 3, 3 + Rnd());
            for (double y = -300; y < 92; y += 11) Tree(-121 - Rnd() * 2, y + Rnd() * 3, 7 + Rnd() * 3, 3 + Rnd());
            for (int i = 0; i < 16; i++) Tree(-104 + Rnd() * 10, -86 + Rnd() * 30, 7 + Rnd() * 3, 3.2 + Rnd());
            for (int i = 0; i < 9; i++) Tree(92 + Rnd() * 12, -86 + Rnd() * 30, 7 + Rnd() * 3, 3.2 + Rnd());
            for (double x = 71.5; x < 101; x += 3) { if (Rnd() < 0.75) Car(x, 67.2, Pick(S.Car)); if (Rnd() < 0.75) Car(x, 84.8, Pick(S.Car)); }
            if (S.Houses) for (double x = -104; x < 104; x += 6) House(x, -104, 6, 9, 6.5, S.Brick.Shade(0.9 + Rnd() * 0.2));
            else for (double x = -100; x < 100; x += 16) Block(x, 9 + Rnd() * 14, Pick(_night ? new[] { H("#2b3140"), H("#323848"), H("#262b38") } : new[] { H("#e9e2d4"), H("#d9d2c3"), H("#e5ddd0"), H("#cfd5da") }));
            // The fan zone grows with the supporters' bar; without facilities, the look decides.
            int tents = HasFacilities ? FanTents[Math.Min(10, _g.Level("supporter-lounge"))] : S.Fanzone ? 12 : 0;
            if (tents > 0)
            {
                var cols = new (Rgb, Rgb)[] { (P1, H("#ffffff")), (P2, H("#ffffff")), (H("#ffcc00"), H("#e53935")), (P1, P2), (H("#43a047"), H("#ffffff")), (H("#1e88e5"), H("#ffcc00")) };
                int i = 0;
                for (double x = -98; x < -70; x += 8) for (double y = 62; y < 86 && i < tents; y += 9) { var c = cols[i++ % cols.Length]; Tent(x, y, c.Item1, c.Item2); }
                if (HasFacilities) Add(-94, 62, () => Mark("supporter-lounge", -94, 62, 5));
            }
            if (S.Flags || ext >= 2) for (double x = -60; x <= 60; x += 12) Flag(x, 86, 9, ((int)x / 12) % 2 == 0 ? P1 : P2);
            if (ext >= 3)
                Add(0, 76, () =>
                {
                    var stone = _night ? H("#4a4f58") : H("#cfc8bb");
                    Face(Rect3(-1.6, 74.4, 1.6, 77.6, 2.2), stone, 0, 0, 1, 1, Outline());
                    Poly([new(-1.6, 77.6, 0), new(1.6, 77.6, 0), new(1.6, 77.6, 2.2), new(-1.6, 77.6, 2.2)], Lit(stone, 0, 1, 0).C(), Outline());
                    Poly([new(1.6, 74.4, 0), new(1.6, 77.6, 0), new(1.6, 77.6, 2.2), new(1.6, 74.4, 2.2)], Lit(stone, 1, 0, 0).C(), Outline());
                    var bronze = S.Tilt ? H("#ffffff") : H("#6d5a3c");
                    Line(new(0, 76, 2.2), new(0, 76, 4.2), bronze.C(), 0.9 * s);
                    Circle(P(0, 76, 4.6), 0.32 * s, bronze.C());
                    Line(new(0, 76, 3.8), new(0.8, 75.6, 4.6), bronze.C(), 0.35 * s);
                });
            FacilityProps(Add);
            int crowdOut = (int)Math.Round(140 * S.People);
            for (int i = 0; i < crowdOut; i++)
            {
                double x = -100 + Rnd() * 200, y = 62 + Rnd() * 24;
                if (x > 68 && y > 63) continue;
                Person(x, y, S.Figure ?? (Rnd() < 0.55 ? P1 : Rnd() < 0.5 ? P2 : Pick(new[] { H("#ffffff"), H("#263238"), H("#5d4037") })));
            }
        }
        else
            for (int i = 0; i < 30; i++) { double a = Rnd() * Math.PI * 2; Tree(Math.Cos(a) * (88 + Rnd() * 12), Math.Sin(a) * (76 + Rnd() * 10), 6 + Rnd() * 3, 3 + Rnd()); }
    }

    static void DrawProps(List<Prop> props, Func<double, bool> which)
    {
        props.Sort((a, b) => a.V.CompareTo(b.V));
        for (int i = 0; i < props.Count; i++)
            if (which(props[i].V)) { props[i].Draw(); props.RemoveAt(i); i--; }
    }

    // ---------------------------------------------------------------- the pitch
    void Pitch()
    {
        const double gx = 58.5, gy = 39.5;
        PitchOutline = [.. Rect3(-gx, -gy, gx, gy).Select(P)];
        Poly(Rect3(-gx, -gy, gx, gy), S.Grass2.C());
        const int n = 18; double w = 2 * gx / n;
        for (int i = 0; i < n; i += 2) Poly(Rect3(-gx + i * w, -gy, -gx + (i + 1) * w, gy), S.Grass.C());
        for (int j = 0; j < 8; j += 2) Poly(Rect3(-gx, -gy + j * (2 * gy / 8), gx, -gy + (j + 1) * (2 * gy / 8)), Color.FromArgb(9, 255, 255, 255));
        // Bare patches: a ground with basic groundskeeping, or the heritage look's worn goalmouths.
        bool rough = HasFacilities && _g.Level("groundskeeping") <= 2;
        if (rough || S.Worn)
            foreach (var (x, y, r) in rough ? RoughPatches : WornPatches)
                _ctx.DrawEllipse(B(H("#8b7a52").C(rough ? 0.45 : 0.18)), null, P(x, y, 0), r * s, r * s * se);
        double lw = Math.Max(0.8, 0.13 * s);
        var pen = new Pen(B(S.Line.C(_night ? 1 : 0.92)), lw);
        void Path(IReadOnlyList<(double X, double Y)> pts, bool close = false)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(P(pts[0].X, pts[0].Y, 0), false);
                for (int i = 1; i < pts.Count; i++) c.LineTo(P(pts[i].X, pts[i].Y, 0));
                c.EndFigure(close);
            }
            _ctx.DrawGeometry(null, pen, g);
        }
        static List<(double, double)> Arc(double x, double y, double r, double a0, double a1)
            => [.. Enumerable.Range(0, 41).Select(i => { double a = a0 + (a1 - a0) * i / 40; return (x + Math.Cos(a) * r, y + Math.Sin(a) * r); })];
        Path([(-PX, -PY), (PX, -PY), (PX, PY), (-PX, PY)], true);
        Path([(0, -PY), (0, PY)]);
        Path(Arc(0, 0, 9.15, 0, Math.PI * 2), true);
        foreach (var sg in new[] { -1, 1 })
        {
            double g2 = sg * PX;
            Path([(g2, -20.16), (g2 - sg * 16.5, -20.16), (g2 - sg * 16.5, 20.16), (g2, 20.16)]);
            Path([(g2, -9.16), (g2 - sg * 5.5, -9.16), (g2 - sg * 5.5, 9.16), (g2, 9.16)]);
            double a = Math.Acos(5.5 / 9.15);
            Path(sg < 0 ? Arc(-PX + 11, 0, 9.15, -a, a) : Arc(PX - 11, 0, 9.15, Math.PI - a, Math.PI + a));
        }
    }

    void Shadows(IEnumerable<Placed> parts)
    {
        if (S.Shadow <= 0) return;
        foreach (var p in parts)
        {
            var pr = p.Prof;
            if (pr.Grass || !p.Part.IsBuilt || p.Part.AllProposed) continue;
            double hTop = pr.Roof is { Proposed: false } r ? r.Zb : pr.Top;
            var pts = new List<V3> { p.Wf(0, 0, 0), p.Wf(1, 0, 0), p.Wf(1, pr.Back, 0), p.Wf(0, pr.Back, 0) };
            var up = new List<V3> { p.Wf(0, pr.Back, hTop), p.Wf(1, pr.Back, hTop) };
            if (pr.Roof is { Proposed: false } rf) { up.Add(p.Wf(0, rf.Df, rf.Zf)); up.Add(p.Wf(1, rf.Df, rf.Zf)); }
            pts.AddRange(up.Select(q => new V3(q.X + sd[0] * q.Z, q.Y + sd[1] * q.Z, 0)));
            Fill(Hull(pts.Select(q => P(q.X, q.Y, 0))), Color.FromArgb((byte)(S.Shadow * 255), 0, 0, 0));
        }
    }

    // ---------------------------------------------------------------- one stand or corner
    Rgb Shirt()
    {
        double r = Rnd();
        return r < 0.45 ? P1 : r < 0.6 ? P2 : r < 0.74 ? H("#f5f5f5") : r < 0.86 ? H("#263238") : Pick(new[] { H("#455a64"), H("#5d4037"), H("#1565c0"), H("#6d4c41") });
    }
    static readonly Rgb[] Skins = [H("#f1c27d"), H("#e0ac69"), H("#c68642"), H("#8d5524"), H("#ffdbac"), H("#f3d2b3")];
    static readonly Rgb[] Hair = [H("#3b2a20"), H("#1e1e1e"), H("#5a3b22"), H("#c9a26b")];

    /// <summary>Which seats of a block spell the town's name: true where a letter is.</summary>
    bool[]? LetterMask(string text, int cols, int rows)
    {
        if (text.Length == 0 || rows < 4 || cols < 20) return null;
        var ft = Text(text, 100, Colors.Black);
        var geo = ft.BuildGeometry(new Point(0, 0));
        if (geo is null) return null;
        var b = geo.Bounds;
        double scale = Math.Min(cols * 0.86 / b.Width, rows * 0.9 / b.Height);
        double ox = (cols - b.Width * scale) / 2, oy = (rows - b.Height * scale) / 2;
        var mask = new bool[cols * rows];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                mask[r * cols + c] = geo.FillContains(new Point(b.X + (c + 0.5 - ox) / scale, b.Y + (r + 0.5 - oy) / scale));
        return mask;
    }

    void DrawPart(Placed pl)
    {
        var part = pl.Part; var pr = pl.Prof; var Wf = pl.Wf; var n = pl.N; bool far = pl.Far;
        double len = pl.Len;
        var inward = (X: -n.X, Y: -n.Y);
        bool quiet = part.State is "building" or "closed";
        double occ = quiet ? 0 : (_night ? 1 : 0.9) * S.Crowd;
        int perRow = Math.Max(4, (int)Math.Round(len / 0.5));

        // Where it was drawn, for clicks: its footprint and its top.
        double topZ = pr.Roof is { } rr ? Math.Max(rr.Zf, rr.Zb) : pr.Top;
        Regions.Add((part.Side, Hull(new[] { Wf(0, 0, 0), Wf(1, 0, 0), Wf(1, pr.Back, 0), Wf(0, pr.Back, 0), Wf(0, pr.Back, topZ), Wf(1, pr.Back, topZ), Wf(0, 0, topZ * 0.3), Wf(1, 0, topZ * 0.3) }.Select(P))));

        if (pr.Grass)
        {
            Poly([Wf(0, 0, 0), Wf(1, 0, 0), Wf(1, 12, 3), Wf(0, 12, 3)], Lit(S.Grass2, inward.X * 0.24, inward.Y * 0.24, 1).C(), Outline(0.6));
            Poly([Wf(0, 12, 3), Wf(1, 12, 3), Wf(1, 15, 0), Wf(0, 15, 0)], Lit(S.Grass2, n.X * 0.7, n.Y * 0.7, 0.7).C());
            int fans = (int)Math.Round(len * 0.35 * S.Crowd);
            var batch = new Batch();
            for (int i = 0; i < fans; i++)
            {
                double f = Rnd(), d = 1 + Rnd() * 8; var p = P(Wf(f, d, d / 4)); double h = 1.7 * s * ce;
                batch.Rect(S.Figure ?? Shirt(), p.X - 0.2 * s, p.Y - h * 0.8, 0.4 * s, h * 0.55);
                batch.Dot(S.Figure ?? Pick(Skins), new Point(p.X, p.Y - h * 0.9), 0.15 * s);
            }
            batch.Draw(_ctx);
            return;
        }
        if (!part.IsBuilt)
        {
            // An empty corner: a faint outline of the ground there is to build on.
            Poly([Wf(0, 0, 0), Wf(1, 0, 0), Wf(1, 12, 0), Wf(0, 12, 0)], Color.FromArgb((byte)(_night ? 20 : 40), 255, 255, 255), Dash(H("#9aa39d"), 1.4, 0.9));
            return;
        }

        bool ghostAll = part.AllProposed;
        var tier1 = pr.Rows.Where(r => r.Tier == 1).ToList();
        var mask = part.Letters && tier1.Count > 0 ? LetterMask(_g.TownName, perRow, tier1[0].Count) : null;
        Rgb SeatColour(Row r, int j)
        {
            if (mask is not null && r.Tier == 1) return mask[(r.Count - 1 - r.Index) * perRow + j] ? P2 : P1;
            if (part.IsCorner) return r.Index % 6 == 5 ? P2 : P1;
            if (!part.Letters && (StandSide)part.Side is StandSide.East or StandSide.West && part.Tiers.Count == 1) return (j / 8) % 2 == 1 ? P1 : P2;
            return P1;
        }

        // Rows, decks and fronts, from the back for a stand facing us, from the front for one facing away.
        var items = new List<(double Key, int Kind, object Item)>();
        foreach (var r in pr.Rows) items.Add((r.D0, 0, r));
        foreach (var d in pr.Decks) { items.Add((d.D0, 1, d)); if (!d.Back) items.Add((d.D0 + 0.6, 2, d)); }
        items.Sort((a, b) => far ? b.Key.CompareTo(a.Key) : a.Key.CompareTo(b.Key));

        var ghostFill = Color.FromArgb((byte)(_night ? 40 : 70), 255, 255, 255);
        foreach (var (_, kind, item) in items)
        {
            if (item is Row row)
            {
                bool ghost = row.Proposed || ghostAll;
                if (ghost)
                {
                    Poly([Wf(0, row.D0, row.Z), Wf(1, row.D0, row.Z), Wf(1, row.D1, row.Z), Wf(0, row.D1, row.Z)], ghostFill);
                    continue;
                }
                if (far) Poly([Wf(0, row.D0, row.Zb), Wf(1, row.D0, row.Zb), Wf(1, row.D0, row.Z), Wf(0, row.D0, row.Z)], Lit(S.Riser, inward.X, inward.Y, 0).C());
                Poly([Wf(0, row.D0, row.Z), Wf(1, row.D0, row.Z), Wf(1, row.D1, row.Z), Wf(0, row.D1, row.Z)], Lit(S.Concrete, 0, 0, 1).C());
                if (row.Terrace)
                {
                    if (row.Index % 5 == 2)
                    {
                        double z1 = row.Z + 1.05;
                        Line(Wf(0, row.D0 + 0.1, z1), Wf(1, row.D0 + 0.1, z1), S.Steel.C(0.9), Math.Max(0.6, 0.08 * s));
                        for (double f = 0; f <= 1.0001; f += 4 / len) Line(Wf(f, row.D0 + 0.1, row.Z), Wf(f, row.D0 + 0.1, z1), S.Steel.C(0.8), 0.6);
                    }
                    var batch = new Batch();
                    int nfan = (int)Math.Round(perRow * occ * 1.1);
                    var fans = Enumerable.Range(0, nfan).Select(_ => Rnd()).OrderBy(f => f).ToList();
                    foreach (var f in fans)
                    {
                        var p = P(Wf(f, row.D0 + 0.3 + Rnd() * 0.2, row.Z)); double hh = 1.6 * s * ce;
                        var col = S.Figure ?? Shirt();
                        batch.Rect(far ? Lit(col, inward.X, inward.Y, 0) : col.Shade(0.8), p.X - 0.2 * s, p.Y - hh * 0.82, 0.4 * s, hh * 0.6);
                        batch.Dot(S.Figure ?? Pick(Skins), new Point(p.X, p.Y - hh * 0.92), 0.15 * s);
                        if (_night && Rnd() < 0.03) batch.Dot(H("#ffffff"), new Point(p.X, p.Y - hh * 1.1), 0.12 * s);
                    }
                    batch.Draw(_ctx);
                }
                else
                {
                    // Seat backs, in runs of one colour.
                    double dd = row.D1 - 0.14, h = 0.5;
                    int j0 = 0; var c0 = SeatColour(row, 0);
                    for (int j = 1; j <= perRow; j++)
                    {
                        var c = j < perRow ? SeatColour(row, j) : default;
                        if (j == perRow || c.Key != c0.Key)
                        {
                            double fa = j0 / (double)perRow, fb = j / (double)perRow;
                            var lit = far ? Lit(c0, inward.X, inward.Y, 0) : Lit(c0, n.X, n.Y, 0.2);
                            Poly([Wf(fa, dd, row.Z), Wf(fb, dd, row.Z), Wf(fb, dd, row.Z + h), Wf(fa, dd, row.Z + h)], lit.C());
                            j0 = j; c0 = c;
                        }
                    }
                    if (occ > 0)
                    {
                        var batch = new Batch();
                        double dp = row.D1 - 0.36;
                        for (int j = 0; j < perRow; j++)
                        {
                            double oc = occ;
                            if (mask is not null && row.Tier == 1) oc = mask[(row.Count - 1 - row.Index) * perRow + j] ? occ * 0.06 : occ * 0.7;
                            if (Rnd() >= oc) continue;
                            double f = (j + 0.5) / perRow;
                            var p = P(Wf(f, dp, row.Z)); double hh = s * ce;
                            var col = S.Figure ?? Shirt();
                            batch.Rect(far ? Lit(col, inward.X, inward.Y, 0) : col.Shade(0.8), p.X - 0.19 * s, p.Y - hh * 0.95, 0.38 * s, hh * 0.75);
                            batch.Dot(S.Figure ?? (far ? Pick(Skins) : Pick(Hair)), new Point(p.X, p.Y - hh * 1.12), 0.14 * s);
                            if (_night && Rnd() < 0.04) batch.Dot(H("#ffffff"), new Point(p.X + 0.2 * s, p.Y - hh * 1.3), 0.12 * s);
                        }
                        batch.Draw(_ctx);
                    }
                }
            }
            else if (item is Deck deck && kind == 1)
            {
                if (ghostAll || deck.Proposed) continue;
                if (!far && !deck.Back) continue;
                var g = new[] { Wf(0, deck.D0, deck.Z0), Wf(1, deck.D0, deck.Z0), Wf(1, deck.D0, deck.Z1), Wf(0, deck.D0, deck.Z1) };
                if (deck.Boxes && far)
                {
                    var grad = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
                    if (_night) { grad.GradientStops.Add(new GradientStop(H("#ffd27a").C(), 0)); grad.GradientStops.Add(new GradientStop(H("#ff9e4a").C(), 1)); }
                    else { grad.GradientStops.Add(new GradientStop(S.Glass.Shade(1.25).C(), 0)); grad.GradientStops.Add(new GradientStop(S.GlassDark.C(), 1)); }
                    Fill(g.Select(P).ToList(), grad, Outline(0.6));
                    for (double f = 0; f <= 1.0001; f += 3 / len) Line(Wf(f, deck.D0 - 0.02, deck.Z0), Wf(f, deck.D0 - 0.02, deck.Z1), (_night ? H("#6b4a2a") : H("#ffffff")).C(_night ? 0.5 : 0.55), 0.6);
                    Poly([Wf(0, deck.D0 - 1.2, deck.Z0), Wf(1, deck.D0 - 1.2, deck.Z0), Wf(1, deck.D0, deck.Z0), Wf(0, deck.D0, deck.Z0)], Lit(S.Concrete, 0, 0, 1).C());
                    Line(Wf(0, deck.D0 - 1.2, deck.Z0 + 1.0), Wf(1, deck.D0 - 1.2, deck.Z0 + 1.0), (_night ? H("#ffe0a8") : H("#ffffff")).C(0.9), Math.Max(0.6, 0.07 * s));
                }
                else if (far)
                    Poly(g, Lit(S.Wall, inward.X, inward.Y, 0).C(), Outline(0.6));
                else if (deck.Back)
                    Face([Wf(0, deck.D0, deck.Z1), Wf(1, deck.D0, deck.Z1), Wf(1, deck.D0 + 1.4, deck.Z1), Wf(0, deck.D0 + 1.4, deck.Z1)], S.Concrete, 0, 0, 1);
            }
            else if (item is Deck front && kind == 2)
            {
                if (ghostAll || front.Proposed || !far) continue;
                double d = front.D0 + 0.6;
                Poly([Wf(0, d, front.Z1), Wf(1, d, front.Z1), Wf(1, d, front.Z1 + 1.0), Wf(0, d, front.Z1 + 1.0)], Lit(P1, inward.X, inward.Y, 0).C(), Outline(0.6));
                if (_night) Line(Wf(0, d - 0.02, front.Z1 + 0.85), Wf(1, d - 0.02, front.Z1 + 0.85), Color.FromArgb(230, 255, 255, 255), Math.Max(0.8, 0.12 * s));
            }
        }

        // Work not yet built: one dashed outline round the new rows of each tier (or the whole part).
        foreach (var block in pr.Rows.Where(r => r.Proposed || ghostAll).GroupBy(r => r.Tier))
        {
            var first = block.First(); var last = block.Last();
            Poly([Wf(0, first.D0, first.Zb), Wf(1, first.D0, first.Zb), Wf(1, last.D1, last.Z), Wf(0, last.D1, last.Z)], Color.FromArgb((byte)(_night ? 25 : 45), 255, 255, 255), Dash(Highlight, 2));
            if (ghostAll || last == pr.Rows[^1])
                Poly([Wf(0, last.D1, 0), Wf(1, last.D1, 0), Wf(1, last.D1, last.Z), Wf(0, last.D1, last.Z)], Color.FromArgb(20, 255, 255, 255), Dash(Highlight, 1.6, 0.9));
        }

        // The end wall we can see.
        var built = pr.Rows.Where(r => !r.Proposed).ToList();
        if (!ghostAll && built.Count > 0 && !part.IsCorner)
        {
            int endF = pl.T.X * toCam.X + pl.T.Y * toCam.Y > 0 ? 1 : 0;
            var prof = new List<V3> { Wf(endF, 0, 0) };
            foreach (var row in built.OrderBy(x => x.D0)) { prof.Add(Wf(endF, row.D0, row.Z)); prof.Add(Wf(endF, row.D1, row.Z)); }
            double back = built[^1].D1 + 0.8, top = built.Max(r => r.Z);
            if (!pr.Rows.Any(r => r.Proposed)) (back, top) = (pr.Back, pr.Top);
            prof.Add(Wf(endF, back, top + 1)); prof.Add(Wf(endF, back, 0));
            double ex = endF == 1 ? pl.T.X : -pl.T.X, ey = endF == 1 ? pl.T.Y : -pl.T.Y;
            Poly(prof, Lit(S.Wall, ex, ey, 0).C(), Outline());
            double ZAt(double d) => built.Where(r => r.D0 <= d).Select(r => r.Z).DefaultIfEmpty(0).Max();
            for (double d = 4; d < back - 0.5; d += 4) Line(Wf(endF, d, 0), Wf(endF, d, ZAt(d)), Color.FromArgb((byte)(_night ? 64 : 20), 0, 0, 0), 0.7);
            Poly([Wf(endF, back - 0.01, 0), Wf(endF, back - 0.01, top + 1), Wf(endF, back - 1.6, top + 1), Wf(endF, back - 1.6, 0)], Lit(P1, ex, ey, 0).C());
            if (_look != GroundLook.Miniature)
            {
                double dm = Math.Min(back * 0.55, 12);
                Poly([Wf(endF, dm - 1.2, 0), Wf(endF, dm + 1.2, 0), Wf(endF, dm + 1.2, 2.6), Wf(endF, dm - 1.2, 2.6)], (_night ? H("#ffd27a") : H("#2b3138")).C());
            }
        }

        if (!far && !ghostAll && built.Count > 0) Facade(pl, built);
        if (part.State == "building" && built.Count > 0) Scaffold(pl, built);
        Roof(pl, occ);
        Screen(pl);
        if (far && !ghostAll && (StandSide)part.Side == StandSide.West && built.Count > 0 && built[0].Terrace) Banners(pl);
    }

    /// <summary>The back of a stand that faces away from us: its outer wall, which the exterior level sets.</summary>
    void Facade(Placed pl, List<Row> built)
    {
        var pr = pl.Prof; var Wf = pl.Wf; var n = pl.N; double len = pl.Len;
        double back = pr.Rows.Any(x => x.Proposed) ? built[^1].D1 + 0.8 : pr.Back;
        double topZ = pr.Roof is { Proposed: false } roof ? roof.Zb - 0.3 : (pr.Rows.Any(x => x.Proposed) ? built.Max(x => x.Z) : pr.Top) + 1.1;
        int level = _g.Exterior;
        bool brick = _look == GroundLook.Heritage || level == 1;
        bool glass = !brick && level >= 2;
        var wall = brick ? S.Brick : S.Wall;
        Poly([Wf(0, back, 0), Wf(1, back, 0), Wf(1, back, topZ), Wf(0, back, topZ)], Lit(wall, n.X, n.Y, 0).C(), Outline());

        // A plane on the wall, reading left to right on screen.
        var o0 = Wf(0, back + 0.02, topZ); var dir = new V3(pl.T.X, pl.T.Y, 0);
        if (P(Wf(1, back, 0)).X < P(Wf(0, back, 0)).X) { o0 = Wf(1, back + 0.02, topZ); dir = new V3(-dir.X, -dir.Y, 0); }
        double lenDm = len * 10, hDm = topZ * 10;
        bool named = pl.Part.Name.Length > 0 && !pl.Part.IsCorner && _g.ClubName.Length > 0;
        using (Plane(o0, dir, new V3(0, 0, -1)))
        {
            if (brick)
            {
                var mortar = new Pen(B(Color.FromArgb(30, 0, 0, 0)), 0.8);
                for (double y = 6; y < hDm; y += 6) _ctx.DrawLine(mortar, new Point(0, y), new Point(lenDm, y));
                var win = _night ? H("#ffcf7a").C(0.95) : S.GlassDark.C();
                for (double x = 30; x < lenDm - 40; x += 70)
                {
                    double wy = hDm * 0.22, wh = hDm * 0.32;
                    if (wh > 12)
                    {
                        var g = new StreamGeometry();
                        using (var c = g.Open())
                        {
                            c.BeginFigure(new Point(x, wy + wh), true);
                            c.LineTo(new Point(x, wy + 9));
                            c.ArcTo(new Point(x + 18, wy + 9), new Size(9, 9), 0, false, SweepDirection.Clockwise);
                            c.LineTo(new Point(x + 18, wy + wh));
                            c.EndFigure(true);
                        }
                        _ctx.DrawGeometry(B(win), new Pen(B(H("#f1e6d0").C(0.8)), 1.2), g);
                    }
                    if ((int)(x / 70) % 2 == 0 && hDm > 40) _ctx.DrawRectangle(B(H("#2b2420").C()), null, new Rect(x + 32, hDm - 26, 18, 26));
                }
                if (named && hDm > 50)
                {
                    var t = Text(_g.ClubName.ToUpperInvariant(), 18, (_g.KitPrimary == 0xFFFFFF ? P2 : P1).C());
                    double w = Math.Min(lenDm * 0.6, t.Width + 40);
                    if (t.Width < lenDm * 0.6)
                    {
                        var sign = new Rect(lenDm / 2 - w / 2, 10, w, 30);
                        _ctx.DrawRectangle(B(H("#efe6d2").C()), new Pen(B((S.Fascia ?? P1).C()), 3), sign);
                        _ctx.DrawText(t, new Point(lenDm / 2 - t.Width / 2, 25 - t.Height / 2));
                    }
                }
            }
            else if (glass)
            {
                double gTop = 12, gBot = hDm - 34;
                if (gBot > gTop + 10)
                {
                    var grad = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
                    if (_night) { grad.GradientStops.Add(new GradientStop(H("#203047").C(), 0)); grad.GradientStops.Add(new GradientStop(H("#ffb35c").C(), 0.5)); grad.GradientStops.Add(new GradientStop(H("#ffd58f").C(), 1)); }
                    else { grad.GradientStops.Add(new GradientStop(S.Glass.Shade(1.35).C(), 0)); grad.GradientStops.Add(new GradientStop(S.Glass.C(), 0.55)); grad.GradientStops.Add(new GradientStop(S.GlassDark.C(), 1)); }
                    _ctx.DrawRectangle(grad, null, new Rect(6, gTop, lenDm - 12, gBot - gTop));
                    var mull = new Pen(B((_night ? H("#3a2d22") : H("#ffffff")).C(_night ? 0.5 : 0.7)), 1.2);
                    for (double x = 6; x <= lenDm - 6; x += 30) _ctx.DrawLine(mull, new Point(x, gTop), new Point(x, gBot));
                    for (double y = gTop; y <= gBot; y += 36) _ctx.DrawLine(mull, new Point(6, y), new Point(lenDm - 6, y));
                    if (!_night)
                    {
                        Fill([new(lenDm * 0.15, gTop), new(lenDm * 0.24, gTop), new(lenDm * 0.12, gBot), new(lenDm * 0.03, gBot)], Color.FromArgb(56, 255, 255, 255));
                        Fill([new(lenDm * 0.6, gTop), new(lenDm * 0.64, gTop), new(lenDm * 0.55, gBot), new(lenDm * 0.51, gBot)], Color.FromArgb(56, 255, 255, 255));
                    }
                    _ctx.DrawRectangle(B(P1.C()), null, new Rect(0, gBot, lenDm, 8));
                    if (named && level >= 3 && gBot - gTop > 40)
                    {
                        var t = Text(_g.ClubName.ToUpperInvariant(), Math.Min(46, (gBot - gTop) * 0.36), (_night ? H("#ffffff") : P1).C());
                        if (t.Width < lenDm * 0.8)
                        {
                            double cyy = gTop + (gBot - gTop) * 0.42;
                            _ctx.DrawText(t, new Point(lenDm / 2 - t.Width / 2, cyy - t.Height / 2));
                            double cxr = lenDm / 2 - t.Width / 2 - 34;
                            _ctx.DrawEllipse(B(P1.C()), new Pen(B(P2.C()), 3), new Point(cxr, cyy), 18, 18);
                        }
                    }
                }
                for (double x = 40; x < lenDm - 40; x += 120)
                {
                    _ctx.DrawRectangle(B((_night ? H("#ffe2a8") : H("#2b3138")).C()), null, new Rect(x, hDm - 24, 34, 24));
                    _ctx.DrawRectangle(B(P2.C()), null, new Rect(x - 6, hDm - 28, 46, 5));
                }
            }
            else
            {
                // Plain: concrete panels and a few doors.
                var joint = new Pen(B(Color.FromArgb((byte)(_night ? 60 : 24), 0, 0, 0)), 0.8);
                for (double x = 40; x < lenDm; x += 40) _ctx.DrawLine(joint, new Point(x, 0), new Point(x, hDm));
                for (double x = 60; x < lenDm - 40; x += 160) _ctx.DrawRectangle(B((_night ? H("#ffd27a") : H("#3a4048")).C()), null, new Rect(x, hDm - 22, 16, 22));
            }
        }
        if (_g.ProposedExterior)
            Poly([Wf(0, back + 0.3, 0), Wf(1, back + 0.3, 0), Wf(1, back + 0.3, topZ), Wf(0, back + 0.3, topZ)], Color.FromArgb(40, 255, 255, 255), Dash(Highlight, 2.2));
    }

    void Scaffold(Placed pl, List<Row> built)
    {
        var Wf = pl.Wf; double back = built[^1].D1 + 1.2, top = built.Max(r => r.Z);
        var c = (_night ? H("#9aa3ad") : H("#8d939a")).C(0.9);
        for (double z = 0; z <= top + 0.01; z += 2) Line(Wf(-0.02, back, z), Wf(1.02, back, z), c, 0.7);
        for (double f = -0.02; f <= 1.03; f += 0.06) Line(Wf(f, back, 0), Wf(f, back, top), c, 0.7);
        var steel = (_night ? H("#d98a4a") : H("#c4672c")).C();
        for (double f = 0.1; f <= 0.91; f += 0.2) Line(Wf(f, back, top), Wf(f, back + 0.1, top + 5), steel, Math.Max(1, 0.3 * s));
    }

    void Roof(Placed pl, double occ)
    {
        var R = pl.Prof.Roof; if (R is null) return;
        var Wf = pl.Wf; var n = pl.N; bool far = pl.Far; double len = pl.Len; var part = pl.Part;
        var inward = (X: -n.X, Y: -n.Y);
        var front = new[] { Wf(0, R.Df, R.Zf), Wf(1, R.Df, R.Zf) };
        var backE = new[] { Wf(0, R.Db, R.Zb), Wf(1, R.Db, R.Zb) };
        var roofPts = new[] { front[0], front[1], backE[1], backE[0] };
        if (R.Proposed || part.AllProposed)
        {
            Poly(roofPts, Color.FromArgb((byte)(_night ? 20 : 40), 255, 255, 255), Dash(Highlight, 2));
            return;
        }
        var steel = S.Steel.C();
        if (far)
        {
            if (R.Style == "columns")
                for (double f = 0; f <= 1.0001; f += 12 / len)
                {
                    double zr = pl.Prof.Rows.Where(r => r.D0 <= R.Df + 1 && r.D1 >= R.Df + 1).Select(r => r.Z).DefaultIfEmpty(0.5).First();
                    Line(Wf(f, R.Df + 1, zr), Wf(f, R.Df + 1, R.Zf), steel, Math.Max(0.8, 0.25 * s));
                }
            Poly(roofPts, Lit(S.Roof, inward.X * 0.1, inward.Y * 0.1, 1).C(S.FarRoof), Outline());
            for (double f = 0; f <= 1.0001; f += 6 / len) Line(Wf(f, R.Df, R.Zf), Wf(f, R.Db, R.Zb), (_night ? H("#8b93a0") : H("#ffffff")).C(_night ? 0.35 : 0.65), 0.7);
            Poly([front[0], front[1], front[1] with { Z = front[1].Z - 1.4 }, front[0] with { Z = front[0].Z - 1.4 }], Lit(S.Fascia ?? P1, inward.X, inward.Y, 0).C(), Outline());
            if (_night) Line(front[0] with { Z = front[0].Z - 0.7 }, front[1] with { Z = front[1].Z - 0.7 }, P2.C(0.95), Math.Max(1, 0.25 * s));
            if (R.Style == "truss")
                for (double f = 0; f <= 1.0001; f += 14 / len)
                {
                    var ap = Wf(f, (R.Df + R.Db) * 0.6, Math.Max(R.Zf, R.Zb) + 4);
                    Line(Wf(f, R.Df, R.Zf), ap, steel, Math.Max(0.8, 0.22 * s)); Line(ap, Wf(f, R.Db, R.Zb), steel, Math.Max(0.8, 0.22 * s));
                }
        }
        else
        {
            Poly(roofPts, Lit(S.Roof, n.X * 0.15, n.Y * 0.15, 1).C(), Outline());
            for (double f = 0; f <= 1.0001; f += 4 / len) Line(Wf(f, R.Df, R.Zf), Wf(f, R.Db, R.Zb), (_night ? H("#3a4352") : H("#000000")).C(_night ? 0.6 : 0.08), 0.6);
            double tr = (R.Db - R.Df) * 0.1;
            Poly([front[0], front[1], Wf(1, R.Df + tr, R.Zf + (R.Zb - R.Zf) * 0.1 + 0.02), Wf(0, R.Df + tr, R.Zf + (R.Zb - R.Zf) * 0.1 + 0.02)], (S.Fascia ?? P1).C());
            if (SolarRoof(part)) SolarPanels(pl);
            else if (_look != GroundLook.Heritage && _g.Exterior >= 2)
                for (double f = 0.1; f < 0.9; f += 0.2)
                    Poly([Wf(f, R.Df + tr * 3, R.Zf + 0.05), Wf(f + 0.08, R.Df + tr * 3, R.Zf + 0.05), Wf(f + 0.08, R.Db - tr * 2, R.Zb + 0.05), Wf(f, R.Db - tr * 2, R.Zb + 0.05)], (_night ? H("#4a5568") : S.Glass).C(_night ? 0.5 : 0.55));
            Poly([backE[0], backE[1], backE[1] with { Z = backE[1].Z - 1.2 }, backE[0] with { Z = backE[0].Z - 1.2 }], Lit(S.Fascia ?? P1, n.X, n.Y, 0).C(), Outline());
            if (R.Style == "truss")
                for (double f = 0; f <= 1.0001; f += 14 / len)
                {
                    var ap = Wf(f, (R.Df + R.Db) * 0.6, Math.Max(R.Zf, R.Zb) + 4);
                    Line(Wf(f, R.Df, R.Zf), ap, steel, Math.Max(0.8, 0.22 * s)); Line(ap, Wf(f, R.Db, R.Zb), steel, Math.Max(0.8, 0.22 * s));
                }
        }
        if (R.Style == "cantilever")
            for (double f = 0.1; f <= 0.91; f += 16 / len)
            {
                var m = Wf(f, R.Db, R.Zb + 9);
                Line(Wf(f, R.Db, R.Zb), m, steel, Math.Max(1, 0.3 * s)); Line(m, Wf(f, R.Df + 2, R.Zf), S.Steel.C(0.85), 0.7);
            }
    }

    readonly List<Point[]> _screens = [];

    void Screen(Placed pl)
    {
        var part = pl.Part;
        if (!part.Screen && !part.ProposedScreen) return;
        var Wf = pl.Wf; var R = pl.Prof.Roof; bool far = pl.Far; double len = pl.Len;
        double fa = 0.5 - Math.Min(0.14, 16 / len), fb = 1 - fa;
        // Hung under the roof's front edge, or on a frame at the back of the stand.
        double d, z0, z1;
        if (R is { Proposed: false }) { d = R.Df + 0.4; z1 = R.Zf - 1.6; z0 = z1 - 5.9; }
        else { d = pl.Prof.Back - 0.6; z0 = pl.Prof.Top + 1; z1 = z0 + 5.9; }
        var q = new[] { Wf(fa, d, z0), Wf(fb, d, z0), Wf(fb, d, z1), Wf(fa, d, z1) };
        if (R is null || R.Proposed) { Line(Wf(fa + 0.02, d, 0), Wf(fa + 0.02, d, z0), S.Steel.C(), Math.Max(1, 0.3 * s)); Line(Wf(fb - 0.02, d, 0), Wf(fb - 0.02, d, z0), S.Steel.C(), Math.Max(1, 0.3 * s)); }
        if (part.ProposedScreen) { Poly(q, Color.FromArgb(50, 255, 255, 255), Dash(Highlight, 2)); return; }
        Poly(q, H("#0c1116").C(), new Pen(B(Colors.Black), 1));
        if (!far) return;
        var o0 = Wf(fa, d - 0.1, z1); var dir = new V3(pl.T.X, pl.T.Y, 0);
        if (P(Wf(fb, d, z1)).X < P(Wf(fa, d, z1)).X) { o0 = Wf(fb, d - 0.1, z1); dir = new V3(-dir.X, -dir.Y, 0); }
        double wdm = (fb - fa) * len * 10, hdm = (z1 - z0) * 10;
        using (Plane(o0, dir, new V3(0, 0, -1)))
        {
            var g = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative) };
            g.GradientStops.Add(new GradientStop(P1.C(), 0)); g.GradientStops.Add(new GradientStop(P1.Shade(0.25).C(), 1));
            _ctx.DrawRectangle(g, null, new Rect(4, 4, wdm - 8, hdm - 8));
            var t = Text($"{_g.ShortName} 2 – 1 RIV", hdm * 0.4, Colors.White);
            if (t.Width < wdm * 0.92) _ctx.DrawText(t, new Point(wdm / 2 - t.Width / 2, hdm * 0.42 - t.Height / 2));
            var m = Text("74'", hdm * 0.2, P2.C());
            _ctx.DrawText(m, new Point(wdm / 2 - m.Width / 2, hdm * 0.78 - m.Height / 2));
        }
        if (_night) _screens.Add([.. q.Select(P)]);
    }

    void Banners(Placed pl)
    {
        var Wf = pl.Wf; var n = pl.N; double len = pl.Len;
        string[] texts = [$"{_g.TownName} TILL I DIE", "ONE CLUB · ONE TOWN", "THE END"];
        double[] starts = [0.15, 0.45, 0.72];
        for (int i = 0; i < 3; i++)
        {
            double fa = starts[i], fb = fa + 0.16, z0 = 0.7, z1 = 3.4, d = 1.15;
            var c = i % 2 == 1 ? P2 : P1;
            Poly([Wf(fa, d, z0), Wf(fb, d, z0), Wf(fb, d + 2, z1), Wf(fa, d + 2, z1)], c.C(), Outline(0.5));
            var o0 = Wf(fa, d + 2, z1); var dir = new V3(pl.T.X, pl.T.Y, 0);
            if (P(Wf(fb, d, z0)).X < P(Wf(fa, d, z0)).X) { o0 = Wf(fb, d + 2, z1); dir = new V3(-dir.X, -dir.Y, 0); }
            double dz = z1 - z0, dd = 2, l2 = Math.Sqrt(dz * dz + dd * dd);
            using (Plane(o0, dir, new V3(-n.X * dd / l2, -n.Y * dd / l2, -dz / l2)))
            {
                double wdm = 0.16 * len * 10;
                var t = Text(texts[i], l2 * 10 * 0.45, (i % 2 == 1 ? P1 : H("#ffffff")).C());
                if (t.Width < wdm * 0.95) _ctx.DrawText(t, new Point(wdm / 2 - t.Width / 2, l2 * 10 * 0.5 - t.Height / 2));
            }
        }
    }

    // ---------------------------------------------------------------- floodlights and the crane
    readonly List<(Point P, double X, double Y, double FX, double FY, bool Big)> _lights = [];

    void Tower((double X, double Y) at)
    {
        int level = _g.Floodlights;
        bool ghost = false;
        if (_g.ProposedFloodlights && _g.Floodlights + 1 > level) { level = _g.Floodlights + 1; ghost = true; }
        if (level == 0) return;
        double x = at.X, y = at.Y;
        bool poles = level == 1;
        double h = poles ? 18 : 44;
        double dl = Math.Sqrt(x * x + y * y), fx = -x / dl, fy = -y / dl, tx = -fy, ty = fx;
        var col = ghost ? Highlight.C(0.85) : (poles ? H("#7d8790") : S.Steel).C();
        if (S.Shadow > 0 && !ghost) Line(new(x, y, 0), new(x + sd[0] * h, y + sd[1] * h, 0), Color.FromArgb((byte)(S.Shadow * 0.45 * 255), 0, 0, 0), Math.Max(1, 0.9 * s));
        if (poles) Line(new(x, y, 0), new(x, y, h), col, Math.Max(1, 0.35 * s), ghost);
        else
        {
            V3 Leg(int u, int v, double zf) { double w = 2.2 + (0.7 - 2.2) * zf; return new V3(x + (tx * u + fx * v) * w, y + (ty * u + fy * v) * w, zf * (h - 4)); }
            (int, int)[] legs = [(1, 1), (-1, 1), (-1, -1), (1, -1)];
            double lw = Math.Max(1.2, 0.3 * s);
            foreach (var (a, b) in legs)
            {
                if (S.Outline is { } o && !ghost) Line(Leg(a, b, 0), Leg(a, b, 1), o.C(0.85), lw + 1);
                Line(Leg(a, b, 0), Leg(a, b, 1), col, lw, ghost);
            }
            if (!ghost)
                for (int i = 0; i < 16; i++)
                {
                    double a0 = i / 16.0, a1 = (i + 1) / 16.0;
                    for (int q = 0; q < 4; q++)
                    {
                        var (la, lb) = legs[q]; var (ma, mb) = legs[(q + 1) % 4];
                        Line(i % 2 == 1 ? Leg(la, lb, a0) : Leg(ma, mb, a0), i % 2 == 1 ? Leg(ma, mb, a1) : Leg(la, lb, a1), S.Steel.C(0.85), Math.Max(0.6, 0.09 * s));
                    }
                }
        }
        double hw = poles ? 1.6 : 7, hz0 = h - (poles ? 1.2 : 5), hz1 = h + (poles ? 0.6 : 2.5), hd = poles ? 0.4 : 1.4;
        var hb = new (double X, double Y)[]
        {
            (x - tx * hw - fx * hd, y - ty * hw - fy * hd), (x + tx * hw - fx * hd, y + ty * hw - fy * hd),
            (x + tx * hw + fx * hd, y + ty * hw + fy * hd), (x - tx * hw + fx * hd, y - ty * hw + fy * hd),
        };
        var headCol = _night ? H("#2a2f36") : H("#4a525c");
        for (int i = 0; i < 4; i++)
        {
            var a = hb[i]; var b = hb[(i + 1) % 4];
            double nx = b.Y - a.Y, ny = -(b.X - a.X), nl = Math.Sqrt(nx * nx + ny * ny); nx /= nl; ny /= nl;
            if (nx * ((a.X + b.X) / 2 - x) + ny * ((a.Y + b.Y) / 2 - y) < 0) { nx = -nx; ny = -ny; }
            if (nx * toCam.X + ny * toCam.Y <= 0) continue;
            V3[] q = [new(a.X, a.Y, hz0), new(b.X, b.Y, hz0), new(b.X, b.Y, hz1), new(a.X, a.Y, hz1)];
            if (ghost) { Poly(q, Color.FromArgb(40, 255, 255, 255), Dash(Highlight, 1.6)); continue; }
            bool toPitch = nx * fx + ny * fy > 0.7;
            Poly(q, toPitch ? H("#20242a").C() : Lit(headCol, nx, ny, 0).C(), Outline());
            if (toPitch)
            {
                int nr = poles ? 2 : 4, nc = poles ? 3 : 8;
                for (int r = 0; r < nr; r++)
                    for (int c = 0; c < nc; c++)
                    {
                        double f = (c + 0.5) / nc, za = hz0 + (r + 0.5) / nr * (hz1 - hz0);
                        Circle(P(a.X + (b.X - a.X) * f + nx * 0.05, a.Y + (b.Y - a.Y) * f + ny * 0.05, za), Math.Max(0.7, 0.42 * s), (_night ? H("#ffffff") : H("#fff3b0")).C());
                    }
            }
        }
        if (!ghost)
        {
            Poly(hb.Select(p => new V3(p.X, p.Y, hz1)), Lit(headCol, 0, 0, 1).C(), Outline());
            _lights.Add((P(x, y, (hz0 + hz1) / 2), x, y, fx, fy, !poles));
        }
    }

    readonly List<Point> _craneLights = [];

    void Crane(Placed pl)
    {
        var at = pl.Wf(0.8, pl.Prof.Back + 9, 0);
        double x = at.X, y = at.Y, h = 54, jl = 50, cl = 14;
        double ang = Math.Atan2(-y, -x), jx = Math.Cos(ang), jy = Math.Sin(ang);
        var col = H("#f2b705").C();
        V3 top = new(x, y, h);
        Line(new(x, y, 0), top, col, Math.Max(1, 0.25 * s)); Line(new(x + 1.2, y, 0), new(x + 1.2, y, h), col, Math.Max(1, 0.2 * s));
        for (int i = 0; i < 18; i++) Line(new(i % 2 == 0 ? x : x + 1.2, y, h * i / 18), new(i % 2 == 0 ? x + 1.2 : x, y, h * (i + 1) / 18), col, 0.6);
        V3 jt = new(x + jx * jl, y + jy * jl, h), cb = new(x - jx * cl, y - jy * cl, h);
        Line(top, jt, col, Math.Max(1, 0.25 * s)); Line(new(x, y, h + 3), jt, col, 0.8); Line(new(x, y, h + 3), cb, col, 0.8);
        Line(cb, top, col, Math.Max(1, 0.3 * s)); Line(top, new(x, y, h + 4), col, Math.Max(1, 0.4 * s));
        Face(Rect3(cb.X - 1.5, cb.Y - 1.5, cb.X + 1.5, cb.Y + 1.5, h - 0.2), H("#8d939a"), 0, 0, 1);
        var hk = new V3(x + jx * jl * 0.7, y + jy * jl * 0.7, h);
        Line(hk, hk with { Z = 18 }, H("#333333").C(), 0.6);
        Face(Rect3(hk.X - 3, hk.Y - 0.3, hk.X + 3, hk.Y + 0.3, 17.4), H("#c4672c"), 0, 0, 1, 1, Outline());
        if (_night) { _craneLights.Add(P(x, y, h + 4)); _craneLights.Add(P(jt)); }
    }

    // ---------------------------------------------------------------- pitch furniture
    void Goal(int sg)
    {
        double x = sg * PX, bx = x + sg * 2;
        var net = Color.FromArgb((byte)(_night ? 90 : 70), 255, 255, 255);
        Poly([new(bx, -3.66, 0), new(bx, 3.66, 0), new(bx, 3.66, 2), new(bx, -3.66, 2)], net);
        Poly([new(x, -3.66, 2.44), new(x, 3.66, 2.44), new(bx, 3.66, 2), new(bx, -3.66, 2)], net);
        Poly([new(x, -3.66, 0), new(bx, -3.66, 0), new(bx, -3.66, 2), new(x, -3.66, 2.44)], net);
        Poly([new(x, 3.66, 0), new(bx, 3.66, 0), new(bx, 3.66, 2), new(x, 3.66, 2.44)], net);
        double pw = Math.Max(1, 0.16 * s);
        Line(new(x, -3.66, 0), new(x, -3.66, 2.44), Colors.White, pw); Line(new(x, 3.66, 0), new(x, 3.66, 2.44), Colors.White, pw); Line(new(x, -3.66, 2.44), new(x, 3.66, 2.44), Colors.White, pw);
    }

    void CornerFlags()
    {
        foreach (var (x, y) in new[] { (-PX, -PY), (PX, -PY), (-PX, PY), (PX, PY) })
        {
            Line(new(x, y, 0), new(x, y, 1.5), Colors.White, 0.8);
            Poly([new(x, y, 1.5), new(x + 0.7, y, 1.3), new(x, y, 1.1)], H("#ffcc00").C());
        }
    }

    readonly List<(Point[] Q, Rgb C)> _hoardGlow = [];

    void Hoardings()
    {
        if (!_g.InTown)
        {
            var rail = H("#d0d5da").C();
            for (double x = -57; x <= 57; x += 3) { Line(new(x, -38.5, 0), new(x, -38.5, 1.1), rail, 0.6); Line(new(x, 38.5, 0), new(x, 38.5, 1.1), rail, 0.6); }
            Line(new(-57, -38.5, 1.1), new(57, -38.5, 1.1), rail, 0.8); Line(new(-57, 38.5, 1.1), new(57, 38.5, 1.1), rail, 0.8);
            return;
        }
        const double hz = 0.95;
        int sponsors = HasFacilities ? _g.Level("sponsor-displays") : 5;
        void Side((double X, double Y) a, (double X, double Y) b, (double X, double Y) nrm)
        {
            double l = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)); int m = (int)Math.Round(l / 6);
            bool facing = nrm.X * toCam.X + nrm.Y * toCam.Y > 0;
            for (int i = 0; i < m; i++)
            {
                double t0 = i / (double)m, t1 = (i + 1) / (double)m;
                var p0 = (X: a.X + (b.X - a.X) * t0, Y: a.Y + (b.Y - a.Y) * t0); var p1 = (X: a.X + (b.X - a.X) * t1, Y: a.Y + (b.Y - a.Y) * t1);
                var c = S.Hoard[(i + (nrm.X != 0 ? 3 : 0)) % S.Hoard.Length];
                V3[] q = [new(p0.X, p0.Y, 0), new(p1.X, p1.Y, 0), new(p1.X, p1.Y, hz), new(p0.X, p0.Y, hz)];
                if (facing && HasFacilities && sponsors <= 1)
                {
                    // Painted boards in faded colours
                    Poly(q, Lit(Painted[(i + (nrm.X != 0 ? 1 : 0)) % Painted.Length], nrm.X, nrm.Y, 0).C());
                    Mark("sponsor-displays", 0, 37.8, 2);
                }
                else if (facing && sponsors >= 6)
                {
                    // LED boards: bright, with a sheen along the bottom and a glow round them
                    Poly(q, c.Shade(1.22).C());
                    Poly([q[0], q[1], q[1] with { Z = hz * 0.2 }, q[0] with { Z = hz * 0.2 }], Color.FromArgb(89, 255, 255, 255));
                    (_night ? _hoardGlow : _ledGlow).Add(([.. q.Select(P)], c));
                    Mark("sponsor-displays", 0, 37.8, 2);
                }
                else if (facing)
                {
                    if (HasFacilities) Mark("sponsor-displays", 0, 37.8, 2);
                    Poly(q, (_night ? c : Lit(c, nrm.X, nrm.Y, 0)).C());
                    V3 M(double t, double z) => new(p0.X + (p1.X - p0.X) * t, p0.Y + (p1.Y - p0.Y) * t, z);
                    Poly([M(0.25, hz * 0.35), M(0.75, hz * 0.35), M(0.75, hz * 0.68), M(0.25, hz * 0.68)], Color.FromArgb(217, 255, 255, 255));
                    if (_night) _hoardGlow.Add(([.. q.Select(P)], c));
                }
                else Poly(q, Lit(H("#5f6670"), nrm.X, nrm.Y, 0).C());
            }
        }
        Side((-54, -37.8), (54, -37.8), (0, 1)); Side((-56.5, -32), (-56.5, 32), (1, 0));
        Side((-54, 37.8), (54, 37.8), (0, -1)); Side((56.5, -32), (56.5, 32), (-1, 0));
    }

    void Dugouts()
    {
        foreach (var x0 in new[] { -14.0, 6.0 })
        {
            double x1 = x0 + 8, y0 = -39.6, y1 = -37.2, h = 2.3;
            Poly([new(x0, y0, 0), new(x1, y0, 0), new(x1, y0, h), new(x0, y0, h)], H("#1a1d22").C());
            for (double x = x0 + 0.4; x < x1 - 0.3; x += 0.6) Poly([new(x, y0 + 0.4, 0.5), new(x + 0.45, y0 + 0.4, 0.5), new(x + 0.45, y0 + 0.4, 1.1), new(x, y0 + 0.4, 1.1)], P1.C());
            Poly([new(x0, y0, h), new(x1, y0, h), new(x1, y1, h - 0.3), new(x0, y1, h - 0.3)], (_night ? H("#9fb7c9") : H("#d9edf7")).C(0.7), Outline(0.6));
            Poly([new(x1, y0, 0), new(x1, y1, 0), new(x1, y1, h - 0.3), new(x1, y0, h)], H("#d9edf7").C(0.5), Outline(0.6));
        }
    }

    void Tunnel()
    {
        const double y0 = -40.2, y1 = -33.5, h = 2.8;
        Poly([new(-2.4, y0, 0), new(2.4, y0, 0), new(2.4, y0, h), new(-2.4, y0, h)], H("#0d0f12").C());
        var arc = Enumerable.Range(0, 9).Select(a => { double t = Math.PI * a / 8; return (X: -Math.Cos(t) * 2.4, Z: Math.Sin(t) * h); }).ToList();
        for (int i = 0; i <= 5; i++)
        {
            double y = y0 + (y1 - y0) * i / 5;
            for (int a = 0; a < 8; a++) Line(new(arc[a].X, y, arc[a].Z), new(arc[a + 1].X, y, arc[a + 1].Z), H("#d0d5da").C(), 0.8);
        }
        var topPts = arc.Select(p => new V3(p.X, y0, p.Z)).Concat(arc.AsEnumerable().Reverse().Select(p => new V3(p.X, y1, p.Z)));
        Poly(topPts, Lit(P1, 0, 0.5, 0.8).C(0.95), Outline());
        Poly(arc.Select(p => new V3(p.X, y1, p.Z)).Concat(new[] { new V3(2.4, y1, 0), new V3(-2.4, y1, 0) }), H("#0d0f12").C());
    }

    // ---------------------------------------------------------------- light and finishing
    void Glow(Point c, double r, Color inner)
    {
        var g = new RadialGradientBrush();
        g.GradientStops.Add(new GradientStop(inner, 0));
        g.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(inner.A * 0.35), inner.R, inner.G, inner.B), 0.3));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0, inner.R, inner.G, inner.B), 1));
        _ctx.DrawEllipse(g, null, c, r, r);
    }

    void Finish()
    {
        if (_night)
        {
            foreach (var l in _lights)
            {
                Glow(l.P, (l.Big ? 70 : 30) * k, Color.FromArgb(200, 255, 250, 225));
                if (l.Big)
                {
                    var c0 = P(l.X * 0.25, l.Y * 0.25, 0);
                    var a = P(l.X * 0.25 - l.FY * 30, l.Y * 0.25 + l.FX * 30, 0); var b = P(l.X * 0.25 + l.FY * 30, l.Y * 0.25 - l.FX * 30, 0);
                    var beam = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
                    bool down = c0.Y > l.P.Y;
                    beam.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(down ? 40 : 0), 255, 248, 220), 0));
                    beam.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(down ? 0 : 40), 255, 248, 220), 1));
                    Fill([new(l.P.X - 6 * k, l.P.Y), new(l.P.X + 6 * k, l.P.Y), a, b], beam);
                }
            }
            var pc = P(0, 0, 0);
            _ctx.DrawEllipse(new RadialGradientBrush { GradientStops = { new GradientStop(Color.FromArgb(40, 180, 255, 190), 0), new GradientStop(Color.FromArgb(0, 180, 255, 190), 1) } }, null, pc, 300 * k, 300 * k * 0.75);
            foreach (var q in _screens) Glow(new Point((q[0].X + q[2].X) / 2, (q[0].Y + q[2].Y) / 2), 60 * k, P2.C(0.35));
            foreach (var (q, c) in _hoardGlow) Glow(new Point((q[0].X + q[2].X) / 2, (q[0].Y + q[2].Y) / 2), 14 * k, c.C(0.45));
            foreach (var c in _craneLights) Circle(c, 2.2 * k, Color.FromArgb(240, 255, 40, 40));
            var horizon = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
            horizon.GradientStops.Add(new GradientStop(Color.FromArgb(242, 10, 14, 40), 0));
            horizon.GradientStops.Add(new GradientStop(Color.FromArgb(190, 61, 39, 83), 0.3));
            horizon.GradientStops.Add(new GradientStop(Color.FromArgb(82, 184, 87, 63), 0.55));
            horizon.GradientStops.Add(new GradientStop(Color.FromArgb(0, 184, 87, 63), 1));
            _ctx.DrawRectangle(horizon, null, new Rect(0, 0, W, Hgt * 0.3));
            for (int i = 0; i < 70; i++) Circle(new Point(Rnd() * W, Rnd() * Hgt * 0.07), Rnd() * 0.8 + 0.2, Color.FromArgb((byte)(80 + Rnd() * 120), 255, 255, 255));
            Vignette(Color.FromArgb(140, 0, 0, 8));
        }
        if (!_night)
            foreach (var (q, c) in _ledGlow) Glow(new Point((q[0].X + q[2].X) / 2, (q[0].Y + q[2].Y) / 2), 9 * k, c.C(0.22));
        if (S.Haze)
        {
            var g = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
            g.GradientStops.Add(new GradientStop(Color.FromArgb(140, 232, 227, 215), 0)); g.GradientStops.Add(new GradientStop(Color.FromArgb(30, 232, 227, 215), 0.35)); g.GradientStops.Add(new GradientStop(Color.FromArgb(0, 232, 227, 215), 1));
            _ctx.DrawRectangle(g, null, new Rect(0, 0, W, Hgt));
            _ctx.DrawRectangle(B(Color.FromArgb(28, 246, 236, 214)), null, new Rect(0, 0, W, Hgt));
        }
        if (S.Tilt)
        {
            // The model's depth of field: a soft wash over the far and near edges.
            var g = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
            var wash = S.Sky[0];
            g.GradientStops.Add(new GradientStop(wash.C(0.55), 0)); g.GradientStops.Add(new GradientStop(wash.C(0), 0.22));
            g.GradientStops.Add(new GradientStop(wash.C(0), 0.8)); g.GradientStops.Add(new GradientStop(wash.C(0.45), 1));
            _ctx.DrawRectangle(g, null, new Rect(0, 0, W, Hgt));
            Vignette(Color.FromArgb(46, 70, 60, 45));
        }
        if (_look == GroundLook.Tycoon) Vignette(Color.FromArgb(46, 10, 40, 80));
    }

    void Vignette(Color edge)
    {
        var g = new RadialGradientBrush { RadiusX = new RelativeScalar(0.75, RelativeUnit.Relative), RadiusY = new RelativeScalar(0.75, RelativeUnit.Relative) };
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0, edge.R, edge.G, edge.B), 0.55));
        g.GradientStops.Add(new GradientStop(edge, 1));
        _ctx.DrawRectangle(g, null, new Rect(0, 0, W, Hgt));
    }

    // ---------------------------------------------------------------- what's chosen, and names
    void Selection()
    {
        var pen = new Pen(B(Highlight.C()), 3);
        var halo = new Pen(B(Highlight.C(0.3)), 9);
        if (_g.WholeGroundSelected && PitchOutline.Length > 0)
        {
            Fill(PitchOutline, B(Highlight.C(0.12)), halo);
            Fill(PitchOutline, (IBrush?)null, pen);
        }
        foreach (var (side, outline) in Regions)
        {
            if (!_g.Parts.Any(p => p.Side == side && p.Selected)) continue;
            Fill(outline, B(Highlight.C(0.12)), halo);
            Fill(outline, (IBrush?)null, pen);
        }
    }

    void Labels(Dictionary<StandSide, Placed> placed)
    {
        foreach (var pl in placed.Values)
        {
            var part = pl.Part;
            if (part.IsCorner || !part.IsBuilt) continue;
            double z = pl.Prof.Roof is { } r ? Math.Max(r.Zf, r.Zb) + 2 : pl.Prof.Top + 3;
            var at = P(pl.Wf(0.5, pl.Prof.Back * 0.5, z));
            var name = Text(part.Name, 11, Colors.White, bold: true);
            var seats = Text(part.Capacity.ToString("N0", CultureInfo.InvariantCulture), 10, Color.FromArgb(220, 255, 255, 255), bold: false);
            double w = Math.Max(name.Width, seats.Width) + 12, h = name.Height + seats.Height + 4;
            var box = new Rect(at.X - w / 2, at.Y - h - 6, w, h);
            if (box.X < 2 || box.Right > W - 2 || box.Y < 2) continue;
            _ctx.DrawRectangle(B(Color.FromArgb(200, 14, 42, 31)), part.Selected ? new Pen(B(Highlight.C()), 2) : null, box, 5, 5);
            _ctx.DrawText(name, new Point(at.X - name.Width / 2, box.Y + 2));
            _ctx.DrawText(seats, new Point(at.X - seats.Width / 2, box.Y + 2 + name.Height));
        }
    }
}
