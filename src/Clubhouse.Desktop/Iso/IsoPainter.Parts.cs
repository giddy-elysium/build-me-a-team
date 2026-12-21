using Avalonia;
using Avalonia.Media;
using Clubhouse.App;

namespace Clubhouse.Desktop.Iso;

/// <summary>
/// The kit's parts for places other than the stadium: buildings drawn from their art (a body, then details), building
/// work in its phases, wear, pitches of any size and surface, indoor halls, small stands, trees, cars, people, fences,
/// floodlights and plots of spare land. Each looks right in all four looks because it only uses the palette.
/// </summary>
internal abstract partial class IsoPainter
{
    /// <summary>Night windows and lamps, for the glow at the end.</summary>
    protected readonly List<(Point P, double R, bool Red)> _glows = [];

    // ---------------------------------------------------------------- small helpers
    /// <summary>A soft shadow on the ground from a block of this height.</summary>
    protected void ShadowOf(double x0, double y0, double x1, double y1, double h)
    {
        if (S.Shadow <= 0 || h <= 0) return;
        double dx = sd[0] * h, dy = sd[1] * h;
        var pts = new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1), (x0 + dx, y0 + dy), (x1 + dx, y0 + dy), (x1 + dx, y1 + dy), (x0 + dx, y1 + dy) }
            .Select(q => P(q.Item1, q.Item2, 0));
        Fill(Hull(pts), Color.FromArgb((byte)(S.Shadow * 255), 0, 0, 0));
    }

    /// <summary>An ellipse lying on the ground.</summary>
    protected void Ellipse(double x, double y, double rx, double ry, Color c)
    {
        var p = P(x, y, 0);
        _ctx.DrawEllipse(B(c), null, p, Math.Max(0.3, rx * s), Math.Max(0.3, ry * s * se));
    }

    /// <summary>A quad on the front (+y) face of a block, between x0..x1 and z0..z1.</summary>
    protected void OnFront(double y, double x0, double x1, double z0, double z1, Color c, IPen? pen = null)
        => Poly([new(x0, y + 0.04, z0), new(x1, y + 0.04, z0), new(x1, y + 0.04, z1), new(x0, y + 0.04, z1)], c, pen);

    /// <summary>A quad on the side (+x) face of a block, between y0..y1 and z0..z1.</summary>
    protected void OnSide(double x, double y0, double y1, double z0, double z1, Color c, IPen? pen = null)
        => Poly([new(x + 0.04, y0, z0), new(x + 0.04, y1, z0), new(x + 0.04, y1, z1), new(x + 0.04, y0, z1)], c, pen);

    /// <summary>Windows along the two walls we see; at night some are lit.</summary>
    protected void Windows(double x0, double y0, double x1, double y1, double z0, double z1, double every, double wide, double tall, double litShare = 0.6)
    {
        Color On() => _night ? (Rnd() < litShare ? H("#ffd58a").C(0.95) : S.GlassDark.C(0.6)) : S.GlassDark.C(0.85);
        for (double z = z0; z + tall <= z1; z += every)
        {
            for (double x = x0 + 1; x + wide <= x1 - 0.6; x += wide + 1.2) OnFront(y1, x, x + wide, z, z + tall, On());
            for (double y = y0 + 1; y + wide <= y1 - 0.6; y += wide + 1.2) OnSide(x1, y, y + wide, z, z + tall, On());
        }
    }

    /// <summary>A pitched roof over a block, its ridge along x.</summary>
    protected void PitchedRoof(double x0, double y0, double x1, double y1, double h, double rise, Rgb col)
    {
        double ym = (y0 + y1) / 2;
        Poly([new(x0, ym, h + rise), new(x1, ym, h + rise), new(x1, y1, h), new(x0, y1, h)], Lit(col, 0, 0.6, 0.8).C(), Outline(0.6));
        Poly([new(x1, y0, h), new(x1, y1, h), new(x1, ym, h + rise)], Lit(S.Wall, 1, 0, 0).C(), Outline(0.5));
    }

    /// <summary>Solar panels in rows on a flat roof.</summary>
    protected void SolarRoof(double x0, double y0, double x1, double y1, double z)
    {
        var panel = (_night ? H("#1b2a44") : H("#2c4a7a")).C();
        var edge = new Pen(B(H("#7b96c2").C(0.6)), 0.4);
        for (double x = x0 + 1; x + 3 <= x1 - 0.5; x += 3.6)
            for (double y = y0 + 1; y + 2 <= y1 - 0.5; y += 2.8)
                Poly([new(x, y, z + 0.15), new(x + 3, y, z + 0.15), new(x + 3, y + 2, z + 0.7), new(x, y + 2, z + 0.7)], panel, edge);
    }

    protected void TreeAt(double x, double y, double h, double r)
    {
        var baseCol = Pick(S.Tree);
        if (S.Shadow > 0) Ellipse(x + sd[0] * h * 0.8, y + sd[1] * h * 0.8, r * 1.1, r * 1.1, Color.FromArgb((byte)(S.Shadow * 0.9 * 255), 0, 0, 0));
        Line(new(x, y, 0), new(x, y, h * 0.6), S.Trunk.C(), Math.Max(1, 0.5 * s));
        var c = P(x, y, h); double R = r * s;
        Circle(new Point(c.X, c.Y + R * 0.15), R, baseCol.Shade(_night ? 0.9 : 0.82).C(), Outline(0.8));
        Circle(new Point(c.X - R * 0.18, c.Y - R * 0.05), R * 0.78, baseCol.C());
        Circle(new Point(c.X - R * 0.32, c.Y - R * 0.3), R * 0.38, baseCol.Shade(_night ? 1.05 : 1.18).C());
    }

    protected void CarAt(double x, double y, Rgb col, bool along = false)
    {
        double l = along ? 0.95 : 2.2, w = along ? 2.2 : 0.95;
        const double h = 1.3;
        Face(Rect3(x - w, y - l, x + w, y + l, h * 0.55), col, 0, 0, 1);
        Poly([new(x + w, y - l, 0), new(x + w, y + l, 0), new(x + w, y + l, h * 0.55), new(x + w, y - l, h * 0.55)], Lit(col, 1, 0, 0).C());
        Poly([new(x - w, y + l, 0), new(x + w, y + l, 0), new(x + w, y + l, h * 0.55), new(x - w, y + l, h * 0.55)], Lit(col, 0, 1, 0).C());
        Face(Rect3(x - w * 0.8, y - l * 0.6, x + w * 0.8, y + l * 0.6, h), col.Shade(0.95), 0, 0, 1);
    }

    static readonly Rgb[] PersonSkins = [H("#f1c27d"), H("#e0ac69"), H("#c68642"), H("#8d5524"), H("#ffdbac")];

    protected void PersonAt(double x, double y, Rgb col, double z0 = 0, bool seated = false)
    {
        var p = P(x, y, z0); double h = (seated ? 1.2 : 1.75) * s * ce;
        _ctx.DrawRectangle(B((S.Figure ?? col).C()), null, new Rect(p.X - 0.24 * s, p.Y - h * 0.85, 0.48 * s, h * 0.62));
        _ctx.DrawRectangle(B((S.Figure ?? H("#263238")).C()), null, new Rect(p.X - 0.2 * s, p.Y - h * 0.3, 0.4 * s, h * 0.3));
        Circle(new Point(p.X, p.Y - h * 0.95), 0.17 * s, (S.Figure ?? Pick(PersonSkins)).C());
    }

    /// <summary>A floodlight pole with its lamp; lit at night.</summary>
    protected void FloodAt(double x, double y, double h)
    {
        Line(new(x, y, 0), new(x, y, h), (_night ? H("#9aa3ad") : H("#7b838c")).C(), Math.Max(1, 0.25 * s));
        Box(x - 0.9, y - 0.5, x + 0.9, y + 0.5, 1.1, H("#e8ecef"), _night ? H("#fff6d0") : H("#cfd8dc"), h);
        if (_night) _glows.Add((P(x, y, h + 0.5), 18, false));
    }

    /// <summary>The two near sides of a fence round a rectangle (the far sides are drawn first by the caller).</summary>
    protected void FenceSides(double x0, double y0, double x1, double y1, double h, Rgb? col, bool near)
    {
        var c = (col ?? (_night ? H("#7b838c") : H("#5b636b"))).C(0.7);
        double lw = Math.Max(0.6, 0.08 * s);
        var sides = near ? new[] { ((x0, y1), (x1, y1)), ((x1, y0), (x1, y1)) } : [((x0, y0), (x1, y0)), ((x0, y0), (x0, y1))];
        foreach (var ((ax, ay), (bx, by)) in sides)
        {
            Line(new(ax, ay, h), new(bx, by, h), c, lw);
            int n = Math.Max(2, (int)Math.Round(Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)) / 4));
            for (int i = 0; i <= n; i++)
            {
                double t = i / (double)n;
                Line(new(ax + (bx - ax) * t, ay + (by - ay) * t, 0), new(ax + (bx - ax) * t, ay + (by - ay) * t, h), c, Math.Max(0.5, 0.06 * s));
            }
        }
    }

    protected void GoalAt(double x, double y, int sgn, double wide)
    {
        double w = wide / 2, h = wide > 5 ? 2.44 : 2;
        var c = Colors.White;
        double lw = Math.Max(0.8, 0.12 * s);
        Line(new(x, y - w, 0), new(x, y - w, h), c, lw); Line(new(x, y + w, 0), new(x, y + w, h), c, lw); Line(new(x, y - w, h), new(x, y + w, h), c, lw);
        Poly([new(x, y - w, h), new(x, y + w, h), new(x + sgn * 1.6, y + w, 0), new(x + sgn * 1.6, y - w, 0)], Color.FromArgb(56, 255, 255, 255));
    }

    /// <summary>
    /// A pitch's surface and markings, flat on the ground: grass in stripes, an all-weather carpet, or a rough school
    /// field with worn goalmouths.
    /// </summary>
    protected void PitchSurface(double x, double y, double w, double h, string surface)
    {
        double x0 = x - w / 2, x1 = x + w / 2, y0 = y - h / 2, y1 = y + h / 2;
        const double m = 3;
        bool carpet = surface == "3g";
        Rgb g1 = carpet ? H("#2f9a55") : surface == "school" ? S.Ground.Shade(1.04) : S.Grass;
        Rgb g2 = carpet ? H("#2a8c4d") : surface == "school" ? S.Ground.Shade(0.98) : S.Grass2;
        Poly(Rect3(x0 - m, y0 - m, x1 + m, y1 + m), carpet ? H("#7b838c").C(0.5) : S.Grass2.C());
        Poly(Rect3(x0, y0, x1, y1), g2.C());
        int n = Math.Max(6, (int)Math.Round(w / 7)); double sw = w / n;
        for (int i = 0; i < n; i += 2) Poly(Rect3(x0 + i * sw, y0, x0 + (i + 1) * sw, y1), g1.C());
        if (surface is "rough" or "school")
            foreach (var (fx, r) in new[] { (-0.42, 0.07), (0.42, 0.07), (0.0, 0.08) })
                Ellipse(x + fx * w, y, r * w, r * w, H("#8b7a52").C(surface == "school" ? 0.25 : 0.4));
        var pen = new Pen(B(S.Line.C(0.9)), Math.Max(0.6, 0.1 * s));
        void Path(IReadOnlyList<(double X, double Y)> pts, bool close = false)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(P(pts[0].X, pts[0].Y), false);
                for (int i = 1; i < pts.Count; i++) c.LineTo(P(pts[i].X, pts[i].Y));
                c.EndFigure(close);
            }
            _ctx.DrawGeometry(null, pen, g);
        }
        Path([(x0, y0), (x1, y0), (x1, y1), (x0, y1)], true);
        Path([(x, y0), (x, y1)]);
        double cr = Math.Min(9.15, h * 0.13);
        Path([.. Enumerable.Range(0, 33).Select(i => { double a = i / 32.0 * Math.PI * 2; return (x + Math.Cos(a) * cr, y + Math.Sin(a) * cr); })], true);
        double bw = Math.Min(16.5, w * 0.16), bh = Math.Min(40.3, h * 0.6) / 2;
        Path([(x0, y - bh), (x0 + bw, y - bh), (x0 + bw, y + bh), (x0, y + bh)]);
        Path([(x1, y - bh), (x1 - bw, y - bh), (x1 - bw, y + bh), (x1, y + bh)]);
    }

    /// <summary>An indoor hall: a barrel vault, open to the camera at its end.</summary>
    protected void HallAt(double x0, double y0, double x1, double y1, double hgt, Rgb col)
    {
        ShadowOf(x0, y0, x1, y1, hgt * 0.8);
        double yc = (y0 + y1) / 2, R = (y1 - y0) / 2;
        const int n = 18;
        (double Y, double Z) At(double t) => (yc - Math.Cos(t) * R, Math.Sin(t) * hgt);
        for (int i = 0; i < n; i++)
        {
            double a = Math.PI * i / n, b = Math.PI * (i + 1) / n;
            var (ay, az) = At(a); var (by, bz) = At(b);
            Poly([new(x0, ay, az), new(x1, ay, az), new(x1, by, bz), new(x0, by, bz)], Lit(col, 0, -Math.Cos((a + b) / 2), Math.Sin((a + b) / 2)).C(), Outline(0.4));
        }
        Poly(Enumerable.Range(0, n + 1).Select(i => { var (yy, zz) = At(Math.PI * i / n); return new V3(x1, yy, zz); }), Lit(col.Shade(0.92), 1, 0, 0).C(), Outline(0.6));
        for (int i = 1; i < 6; i++)
        {
            double yy = y0 + (y1 - y0) * i / 6, zz = At(Math.Acos((yc - yy) / R)).Z;
            Line(new(x1 + 0.05, yy, 0), new(x1 + 0.05, yy, zz), (S.Outline ?? H("#000000")).C(0.25), 0.5);
        }
        OnSide(x1 + 0.02, yc - 3, yc + 3, 0, 4.5, (_night ? H("#ffd58a") : H("#3d434c")).C());
        if (_night) _glows.Add((P(x1, yc, 3), 30, false));
    }

    /// <summary>A small stand of seats facing +y, in the club's colour, with a roof on posts.</summary>
    protected void SmallStand(double x0, double x1, double y0, int rows, Rgb col)
    {
        for (int r = 0; r < rows; r++)
        {
            double yb = y0 - r * 1.1, z = r * 0.6;
            Poly([new(x0, yb, z + 0.6), new(x1, yb, z + 0.6), new(x1, yb, z), new(x0, yb, z)], Lit(S.Riser, 0, 1, 0).C());
            Poly(Rect3(x0, yb - 1.1, x1, yb, z + 0.6), Lit(r % 2 == 1 ? col : col.Shade(1.08), 0, 0, 1).C());
        }
        double zt = rows * 0.6 + 3.4, yt = y0 - rows * 1.1;
        Poly([new(x1, yt, 0), new(x1, y0, 0), new(x1, y0, 0.6), new(x1, yt, rows * 0.6)], Lit(S.Concrete, 1, 0, 0).C(), Outline(0.6));
        foreach (var x in new[] { x0 + 0.5, (x0 + x1) / 2, x1 - 0.5 }) Line(new(x, yt, 0), new(x, yt, zt), S.Steel.C(), Math.Max(0.8, 0.15 * s));
        Poly([new(x0 - 0.5, yt - 0.5, zt), new(x1 + 0.5, yt - 0.5, zt), new(x1 + 0.5, y0 + 0.4, zt - 0.6), new(x0 - 0.5, y0 + 0.4, zt - 0.6)], S.Roof.C(Math.Max(0.5, S.RoofAlpha)), Outline(0.6));
    }

    /// <summary>Spare land marked out for building: a pale patch with a dashed edge and a stake.</summary>
    protected void PlotMarking(double x0, double y0, double x1, double y1, bool stake = true)
    {
        Poly(Rect3(x0, y0, x1, y1), S.Ground.Shade(1.08).C(0.7));
        var dash = new Pen(B((S.Tilt ? H("#8a8378") : H("#ffffff")).C(0.85)), Math.Max(0.8, 0.14 * s), new DashStyle([6, 5], 0));
        _ctx.DrawGeometry(null, dash, Geo(Rect3(x0, y0, x1, y1).Select(P).ToList()));
        if (!stake) return;
        Line(new(x0 + 2, y1 - 2, 0), new(x0 + 2, y1 - 2, 2.6), H("#6d5a3c").C(), Math.Max(0.8, 0.15 * s));
        Box(x0 + 2, y1 - 2.1, x0 + 5, y1 - 1.9, 1.4, H("#ffffff"), null, 2.2);
    }

    protected void CarParkSurface(double x0, double y0, double x1, double y1)
    {
        Poly(Rect3(x0, y0, x1, y1), S.Road.Shade(1.15).C());
        for (double x = x0 + 1; x < x1 - 1; x += 3)
        {
            Line(new(x, y0 + 0.5, 0), new(x, y0 + 5.5, 0), S.RoadLine.C(0.6), 0.6);
            Line(new(x, y1 - 5.5, 0), new(x, y1 - 0.5, 0), S.RoadLine.C(0.6), 0.6);
        }
    }

    protected void RoadSurface(double x0, double y0, double x1, double y1, char dashAlong = ' ')
    {
        Poly(Rect3(x0, y0, x1, y1), S.Road.C());
        double lw = Math.Max(0.6, 0.12 * s);
        if (dashAlong == 'x') { double ym = (y0 + y1) / 2; for (double x = x0; x < x1; x += 8) Line(new(x, ym, 0), new(Math.Min(x1, x + 4), ym, 0), S.RoadLine.C(0.8), lw); }
        if (dashAlong == 'y') { double xm = (x0 + x1) / 2; for (double y = y0; y < y1; y += 8) Line(new(xm, y, 0), new(xm, Math.Min(y1, y + 4), 0), S.RoadLine.C(0.8), lw); }
    }

    // ---------------------------------------------------------------- buildings from their art
    /// <summary>A wall colour as wear leaves it: faded, then stained.</summary>
    protected static Rgb Worn(Rgb c, string condition) => condition switch
    {
        "worn" => c.Mix(H("#9e9a8f"), 0.22),
        "worn-out" => c.Mix(H("#8a857a"), 0.42),
        _ => c,
    };

    /// <summary>
    /// A building as its art says: its body (with wear), then its details, standing on the plot whose back-left corner is
    /// (<paramref name="px"/>, <paramref name="py"/>) and which is <paramref name="pw"/> by <paramref name="pd"/>. The
    /// building stands at the back of the plot, centred, leaving the front for a track or a pool. A building under
    /// construction is drawn in its phase instead; a preview is drawn as a pale ghost with a dashed green edge.
    /// </summary>
    protected void DrawBuilding(BuildingLook b, double px, double py, double pw, double pd, bool preview = false)
    {
        double w = b.Body == "houses" ? b.Count * b.W + (b.Count - 1) * 2 : b.W;
        double x0 = px + (pw - w) / 2, y0 = py + 0.6, x1 = x0 + w, y1 = y0 + b.D;
        if (preview)
        {
            Poly(Rect3(x0, y0, x1, y1, 0), Color.FromArgb(50, 255, 255, 255), Dash(Highlight, 2));
            Poly([new(x0, y1, 0), new(x1, y1, 0), new(x1, y1, b.H), new(x0, y1, b.H)], Color.FromArgb(60, 255, 255, 255), Dash(Highlight, 1.6));
            Poly([new(x1, y0, 0), new(x1, y1, 0), new(x1, y1, b.H), new(x1, y0, b.H)], Color.FromArgb(45, 255, 255, 255), Dash(Highlight, 1.6));
            Poly(Rect3(x0, y0, x1, y1, b.H), Color.FromArgb(70, 255, 255, 255), Dash(Highlight, 2));
            return;
        }
        if (b.Phase is { } phase && phase != "finishing")
        {
            Construction(b, phase, x0, y0, x1, y1, px, py, pw, pd);
            return;
        }
        ShadowOf(x0, y0, x1, y1, b.H);
        bool annex = b.Has("extension") && b.Body != "houses";
        double mainX1 = annex ? x0 + w * 0.72 : x1;
        Body(b, x0, y0, mainX1, y1, b.H);
        if (annex) Body(b with { Body = b.Body == "glass" ? "modern" : b.Body }, mainX1, y0 + b.D * 0.25, x1, y1, Math.Max(2.6, b.H * 0.6), annexOnly: true);
        Details(b, x0, y0, mainX1, y1, px, py, pw, pd);
        if (b.Phase == "finishing") Scaffolding(x0, y0, x1, y1, b.H, half: true);
        if (b.Condition == "worn-out") Stains(x0, y0, mainX1, y1, b.H);
    }

    void Body(BuildingLook b, double x0, double y0, double x1, double y1, double h, bool annexOnly = false)
    {
        string wear = b.Condition;
        switch (b.Body)
        {
            case "cabin":
                Box(x0, y0, x1, y1, h, Worn(S.Tilt ? H("#f4f2ec") : H("#cfd8dc"), wear), Worn(S.Tilt ? H("#ffffff") : H("#b0bec5"), wear));
                for (double x = x0 + 0.8; x < x1; x += 0.8) Line(new(x, y1 + 0.03, 0.2), new(x, y1 + 0.03, h - 0.1), Color.FromArgb(20, 0, 0, 0), 0.5);
                if (!annexOnly)
                {
                    if (!b.Has("glazing")) Windows(x0, y0, x1, y1, 1.1, h, 9, 1.4, 1.0, 0.8);
                    OnFront(y1, x0 + 1.2, x0 + 2.2, 0, 2.1, P1.C());
                    Box(x0 + 0.8, y1, x0 + 2.6, y1 + 1.2, 0.5, H("#8d8d8d"));
                }
                break;
            case "brick":
                Box(x0, y0, x1, y1, h, Worn(S.Brick, wear), Worn(S.Concrete.Shade(0.95), wear));
                if (!b.Has("glazing") || annexOnly) Windows(x0, y0, x1, y1, 1.2, h - 0.4, 3.4, 1.8, 1.4);
                if (!annexOnly) OnFront(y1, x0 + 1.4, x0 + 3, 0, 2.3, P1.Shade(0.8).C());
                break;
            case "block":
                Box(x0, y0, x1, y1, h, Worn(S.Brick, wear), Worn(S.Concrete.Shade(0.95), wear));
                Windows(x0, y0, x1, y1, b.Has("glazing") && !annexOnly ? h / 2 + 0.6 : 1.2, h - 0.6, 3.4, 1.8, 1.4);
                Box(x0, y0, x1, y1, 0.5, Worn(S.Concrete.Shade(0.9), wear), null, h);
                break;
            case "modern":
                Box(x0, y0, x1, y1, h, Worn(S.Wall, wear), Worn(S.Concrete.Shade(1.02), wear));
                if (!b.Has("glazing") || annexOnly)
                    for (double z = 1.2; z < h - 1; z += 3.6)
                    {
                        OnFront(y1, x0 + 0.6, x1 - 0.6, z, z + 2, _night ? H("#ffd58a").C(0.85) : S.GlassDark.C(0.9));
                        OnSide(x1, y0 + 0.6, y1 - 0.6, z, z + 2, _night ? H("#e8b86a").C(0.85) : S.GlassDark.Shade(0.9).C(0.9));
                    }
                Box(x0 - 0.6, y0 - 0.6, x1 + 0.8, y1 + 0.8, 0.6, S.Tilt ? H("#ffffff") : S.Concrete.Shade(0.98), P1.Shade(S.Tilt ? 1.6 : 1), h);
                break;
            case "glass":
                GlassBox(x0, y0, x1, y1, h, S.Tilt ? H("#ffffff") : _night ? H("#4a505a") : H("#e6e9ec"));
                break;
            case "houses":
                for (int i = 0; i < b.Count; i++)
                {
                    double hx0 = x0 + i * (b.W + 2), hx1 = hx0 + b.W;
                    var brick = Worn(S.Brick.Shade(0.9 + 0.08 * (i % 3)), wear);
                    Box(hx0, y0, hx1, y1, h, brick);
                    Windows(hx0, y0, hx1, y1, 1, h, 2.8, 1.2, 1.3);
                    OnFront(y1, hx0 + b.W / 2 - 0.5, hx0 + b.W / 2 + 0.5, 0, 2.1, (i % 2 == 0 ? P1 : P2).Shade(0.85).C());
                    PitchedRoof(hx0, y0, hx1, y1, h, 2.6, _night ? H("#2a2f38") : Worn(H("#4b4f55"), wear));
                    if (b.Has("extension") && i == b.Count - 1) Box(hx1 - 3, y1, hx1, y1 + 2, 2.6, brick, Worn(H("#5b5f66"), wear));
                }
                break;
        }
        if (wear != "new" && b.Body is not "glass" and not "houses" && !annexOnly)
        {
            // Patched roofs: a few squares of another grey.
            var patch = H("#7d7a72").C(wear == "worn-out" ? 0.6 : 0.35);
            foreach (var (fx, fy) in new[] { (0.2, 0.3), (0.6, 0.55), (0.8, 0.2) })
            {
                double px = x0 + (x1 - x0) * fx, py = y0 + (y1 - y0) * fy;
                Poly(Rect3(px, py, px + Math.Min(3, (x1 - x0) * 0.15), py + Math.Min(2, (y1 - y0) * 0.2), h + (b.Body == "modern" ? 0.62 : b.Body == "block" ? 0.52 : 0.02)), patch);
            }
        }
    }

    /// <summary>Dark streaks down the walls of a building that has worn out.</summary>
    void Stains(double x0, double y0, double x1, double y1, double h)
    {
        var c = Color.FromArgb(46, 40, 30, 20);
        for (double x = x0 + 1.5; x < x1 - 1; x += 4.5) OnFront(y1, x, x + 0.8, h * 0.35, h - 0.2, c);
        for (double y = y0 + 1.5; y < y1 - 1; y += 4.5) OnSide(x1, y, y + 0.8, h * 0.35, h - 0.2, c);
    }

    void Details(BuildingLook b, double x0, double y0, double x1, double y1, double px, double py, double pw, double pd)
    {
        double h = b.H;
        bool flatTop = b.Body is "brick" or "block" or "modern" or "glass" or "cabin";
        double roof = b.Body == "modern" ? h + 0.6 : b.Body == "block" ? h + 0.5 : h;
        foreach (var d in b.Details)
            switch (d.Part)
            {
                case "glazing" when b.Body != "houses":
                    Glazing(d.Inside ?? "", x0, y0, x1, y1, b.Body == "block" ? 0.8 : 0.6, b.Body == "block" ? h / 2 : h - (b.Body == "cabin" ? 0.6 : 0.8), b.Level);
                    break;
                case "solar" when flatTop:
                    SolarRoof(x0, y0, x1, y1, roof);
                    break;
                case "canopy":
                    {
                        double cx0 = x0 + (x1 - x0) * 0.3, cx1 = cx0 + Math.Min(8, (x1 - x0) * 0.3), zc = Math.Min(3.4, h - 0.4);
                        foreach (var x in new[] { cx0 + 0.3, cx1 - 0.3 }) Line(new(x, y1 + 2.2, 0), new(x, y1 + 2.2, zc), S.Steel.C(), Math.Max(0.8, 0.12 * s));
                        Box(cx0, y1, cx1, y1 + 2.6, 0.35, P1, P1.Shade(1.1), zc);
                        break;
                    }
                case "flags":
                    for (int i = 0; i < 3; i++)
                    {
                        double fx = x0 + 2 + i * 2.4, fy = Math.Min(py + pd - 0.5, y1 + 1.8);
                        Line(new(fx, fy, 0), new(fx, fy, 6), (_night ? H("#9aa3ad") : H("#6b7280")).C(), Math.Max(0.8, 0.1 * s));
                        var col = i % 2 == 0 ? P1 : P2;
                        Poly([new(fx, fy, 6), new(fx + 1.4 * ct, fy - 1.4 * st, 5.9), new(fx + 1.4 * ct, fy - 1.4 * st, 5), new(fx, fy, 5.1)], col.C(), Outline(0.5));
                    }
                    break;
                case "track":
                    {
                        double ty0 = py + pd - FrontStripDepth, ty1 = py + pd - 0.3;
                        Poly(Rect3(px + 0.5, ty0, px + pw - 0.5, ty1, 0.02), H("#c0533a").C());
                        for (int lane = 1; lane < 3; lane++) Line(new(px + 0.5, ty0 + lane * (ty1 - ty0) / 3, 0.03), new(px + pw - 0.5, ty0 + lane * (ty1 - ty0) / 3, 0.03), Colors.White, 0.6);
                        break;
                    }
                case "pool":
                    {
                        double ty0 = py + pd - FrontStripDepth, ty1 = py + pd - 0.3;
                        Box(px + 2, ty0, px + pw - 2, ty1, 0.4, S.Concrete);
                        Poly(Rect3(px + 2.5, ty0 + 0.4, px + pw - 2.5, ty1 - 0.4, 0.42), (_night ? H("#2a6f8f") : H("#4fc3f7")).C());
                        for (double x = px + 5; x < px + pw - 3; x += 2.5) Line(new(x, ty0 + 0.4, 0.44), new(x, ty1 - 0.4, 0.44), Color.FromArgb(128, 255, 255, 255), 0.5);
                        break;
                    }
                case "planters":
                    for (double x = x0 + 1.5; x < x1 - 1; x += 4.5)
                    {
                        double ty = Math.Min(py + pd - 0.8, y1 + 1.2);
                        Circle(P(x, ty, 0.9), 0.9 * s, (S.Tree.Length > 0 ? S.Tree[0] : S.Grass).Shade(0.9).C(), Outline(0.5));
                    }
                    break;
            }
        // The sign last, over the glazing: the building's name in the club's colours.
        if (b.Has("sign") && b.Sign.Length > 0) Sign(b.Sign, x0, x1, y1, b.Body == "houses" ? h * 0.7 : h);
    }

    /// <summary>The depth kept in front of a building for a track or a pool, as in the art data.</summary>
    protected const double FrontStripDepth = ArtCatalogue.FrontStrip;

    /// <summary>A sign board on the front wall near the top, in the club's colour, with the building's name.</summary>
    protected void Sign(string text, double x0, double x1, double y1, double h)
    {
        double sw = Math.Min(x1 - x0 - 1, Math.Max(4, text.Length * 0.85)), sx0 = x1 - 0.6 - sw;
        double z1 = h - 0.25, z0 = Math.Max(0.4, z1 - 1.3);
        OnFront(y1 + 0.02, sx0, sx0 + sw, z0, z1, P1.C(), Outline(0.5));
        using (Plane(new V3(sx0, y1 + 0.1, z1), new V3(1, 0, 0), new V3(0, 0, -1)))
        {
            var t = Text(text, (z1 - z0) * 10 * 0.62, (P1.Lum > 170 ? H("#1b1e23") : H("#ffffff")).C());
            double wdm = sw * 10, hdm = (z1 - z0) * 10;
            if (t.Width < wdm * 0.96) _ctx.DrawText(t, new Point(wdm / 2 - t.Width / 2, hdm / 2 - t.Height / 2));
        }
    }

    /// <summary>
    /// Glass along the front and side walls, from <paramref name="z0"/> to <paramref name="z1"/>, showing what goes on
    /// inside: weights and bikes in a gym, beds in a treatment room, screens in a lab, a tactics board, desks.
    /// </summary>
    void Glazing(string inside, double x0, double y0, double x1, double y1, double z0, double z1, int level)
    {
        if (z1 - z0 < 0.8) return;
        // The room behind the glass, then what is in it, then the glass over it.
        var room = _night ? H("#ffe2a6") : S.Tilt ? H("#f4f1ea") : H("#e4eaec");
        OnFront(y1, x0 + 0.4, x1 - 0.4, z0, z1, room.C());
        OnSide(x1, y0 + 0.4, y1 - 0.4, z0, z1, room.Shade(0.9).C());
        double hdm = (z1 - z0) * 10;
        using (Plane(new V3(x0 + 0.4, y1 + 0.06, z1), new V3(1, 0, 0), new V3(0, 0, -1)))
            Interior(inside, (x1 - x0 - 0.8) * 10, hdm, level);
        using (Plane(new V3(x1 + 0.06, y1 - 0.4, z1), new V3(0, -1, 0), new V3(0, 0, -1)))
            Interior(inside, (y1 - y0 - 0.8) * 10, hdm, level + 1);
        var tint = _night ? H("#ffd58a").C(0.12) : S.Glass.C(0.16);
        OnFront(y1 + 0.08, x0 + 0.4, x1 - 0.4, z0, z1, tint);
        OnSide(x1 + 0.08, y0 + 0.4, y1 - 0.4, z0, z1, tint);
        var mull = (S.Tilt ? H("#ffffff") : _night ? H("#4a505a") : H("#e6e9ec")).C(0.9);
        for (double x = x0 + 0.4; x <= x1 - 0.3; x += 2.4) Line(new(x, y1 + 0.1, z0), new(x, y1 + 0.1, z1), mull, 0.6);
        for (double y = y0 + 0.4; y <= y1 - 0.3; y += 2.4) Line(new(x1 + 0.1, y, z0), new(x1 + 0.1, y, z1), mull, 0.6);
        Line(new(x0 + 0.4, y1 + 0.1, z0), new(x1 - 0.4, y1 + 0.1, z0), mull, 0.8);
        Line(new(x0 + 0.4, y1 + 0.1, z1), new(x1 - 0.4, y1 + 0.1, z1), mull, 0.8);
        if (!_night)
        {
            var sheen = Color.FromArgb(46, 255, 255, 255);
            double w = x1 - x0;
            Poly([new(x0 + w * 0.15, y1 + 0.12, z1), new(x0 + w * 0.22, y1 + 0.12, z1), new(x0 + w * 0.12, y1 + 0.12, z0), new(x0 + w * 0.05, y1 + 0.12, z0)], sheen);
        }
        if (_night) _glows.Add((P((x0 + x1) / 2, y1, (z0 + z1) / 2), 14, false));
    }

    /// <summary>What a room's glass shows, drawn on its wall in decimetres (x along, y down from the top of the glass).</summary>
    void Interior(string inside, double wdm, double hdm, int seed)
    {
        var iron = (S.Tilt ? H("#8a8378") : H("#1b1e23")).C();
        var steel = (S.Tilt ? H("#cfd2d6") : H("#8b939c")).C();
        var plate = (S.Tilt ? P1.Mix(H("#ffffff"), 0.4) : P1).C();
        double floor = hdm;
        switch (inside)
        {
            case "gym":
                // Racks with a loaded bar, bikes and a person lifting, repeated along the wall.
                for (double x = 6, i = seed; x < wdm - 14; x += 34, i++)
                {
                    if (((int)i & 1) == 0)
                    {
                        double rh = Math.Min(hdm * 0.85, 22), top = floor - rh;
                        _ctx.DrawRectangle(B(iron), null, new Rect(x, top, 1.6, rh));
                        _ctx.DrawRectangle(B(iron), null, new Rect(x + 16, top, 1.6, rh));
                        _ctx.DrawRectangle(B(iron), null, new Rect(x, top, 17.6, 1.4));
                        double by = top + rh * 0.45;
                        _ctx.DrawLine(new Pen(B(steel), 1), new Point(x - 4, by), new Point(x + 21.6, by));
                        _ctx.DrawEllipse(B(plate), null, new Point(x - 2.5, by), 1.6, 4.4);
                        _ctx.DrawEllipse(B(plate), null, new Point(x + 20, by), 1.6, 4.4);
                        // a lifter under the bar
                        _ctx.DrawRectangle(B(P1.Shade(0.7).C()), null, new Rect(x + 6.5, by + 1, 4.6, Math.Max(2, floor - by - 6)));
                        _ctx.DrawEllipse(B(H("#e0ac69").C()), null, new Point(x + 8.8, by - 1.6), 1.8, 1.8);
                    }
                    else
                    {
                        // a spin bike: saddle, bars, wheel
                        double bx = x + 4, wy = floor - 4;
                        _ctx.DrawEllipse(B(iron), null, new Point(bx + 8, wy), 3.6, 3.6);
                        _ctx.DrawLine(new Pen(B(steel), 1.2), new Point(bx + 2, wy - 8), new Point(bx + 8, wy));
                        _ctx.DrawLine(new Pen(B(steel), 1.2), new Point(bx + 12, wy - 10), new Point(bx + 8, wy));
                        _ctx.DrawRectangle(B(P1.C()), null, new Rect(bx, wy - 9, 4.4, 1.4));
                        _ctx.DrawRectangle(B(iron), null, new Rect(bx + 10.6, wy - 11, 3.8, 1.2));
                        // dumbbells on a rack
                        _ctx.DrawRectangle(B(iron), null, new Rect(bx + 17, floor - 7, 10, 1.2));
                        for (double d = bx + 18; d < bx + 26; d += 2.6) _ctx.DrawEllipse(B(plate), null, new Point(d, floor - 8.2), 1, 1);
                    }
                }
                break;
            case "medical":
                // Treatment beds with a physio, and a green cross on the wall.
                for (double x = 6; x < wdm - 18; x += 30)
                {
                    _ctx.DrawRectangle(B(H("#eef2f5").C()), null, new Rect(x, floor - 7, 16, 2.4));
                    _ctx.DrawRectangle(B(steel), null, new Rect(x + 1, floor - 4.6, 1, 4.6));
                    _ctx.DrawRectangle(B(steel), null, new Rect(x + 14, floor - 4.6, 1, 4.6));
                    _ctx.DrawRectangle(B(H("#2e7d32").C()), null, new Rect(x + 18, floor - 16, 4.4, 10));
                    _ctx.DrawEllipse(B(H("#e0ac69").C()), null, new Point(x + 20.2, floor - 18), 1.8, 1.8);
                }
                if (hdm > 14)
                {
                    double cx0 = wdm - 10, cy0 = 3;
                    _ctx.DrawRectangle(B(H("#2e7d32").C()), null, new Rect(cx0 + 2.2, cy0, 2.6, 7.2));
                    _ctx.DrawRectangle(B(H("#2e7d32").C()), null, new Rect(cx0, cy0 + 2.3, 7.2, 2.6));
                }
                break;
            case "science":
                // Desks with glowing screens and a big data wall.
                var glow = (_night ? H("#7fe9ff") : H("#5ab0e0")).C();
                for (double x = 5; x < wdm - 12; x += 18)
                {
                    _ctx.DrawRectangle(B(iron), null, new Rect(x, floor - 7, 12, 1.4));
                    _ctx.DrawRectangle(B(glow), null, new Rect(x + 2, floor - 13, 7, 5));
                    _ctx.DrawRectangle(B(P1.Shade(0.75).C()), null, new Rect(x + 4, floor - 6, 3.6, 6));
                }
                if (hdm > 18) _ctx.DrawRectangle(B(H("#102030").C()), new Pen(B(glow), 0.8), new Rect(wdm * 0.55, 3, Math.Min(30, wdm * 0.35), hdm * 0.35));
                break;
            case "coaching":
                // A tactics board with a formation, and a screen showing a match.
                double bw = Math.Min(30, wdm * 0.45), bh = Math.Min(hdm * 0.6, 16);
                _ctx.DrawRectangle(B(H("#2f7d46").C()), new Pen(B(Colors.White), 0.6), new Rect(6, 4, bw, bh));
                _ctx.DrawLine(new Pen(B(Colors.White), 0.5), new Point(6 + bw / 2, 4), new Point(6 + bw / 2, 4 + bh));
                for (int i = 0; i < 10; i++) _ctx.DrawEllipse(B((i % 2 == 0 ? P1 : H("#ffffff")).C()), null, new Point(9 + (i % 5) * bw / 5.5, 7 + (i / 5) * bh * 0.5 + (i % 3)), 0.9, 0.9);
                if (wdm > bw + 30)
                {
                    _ctx.DrawRectangle(B(H("#0c1116").C()), null, new Rect(bw + 14, 5, 22, 13));
                    _ctx.DrawRectangle(B(S.Grass.C()), null, new Rect(bw + 15, 6, 20, 11));
                }
                for (double x = 8; x < wdm - 6; x += 9) _ctx.DrawRectangle(B(P1.Shade(0.6).C()), null, new Rect(x, floor - 5, 4, 5));
                break;
            case "classroom":
                // Rows of desks, a whiteboard and pupils.
                _ctx.DrawRectangle(B(H("#f4f6f8").C()), new Pen(B(steel), 0.6), new Rect(5, 3, Math.Min(24, wdm * 0.4), Math.Min(10, hdm * 0.4)));
                for (double x = 6; x < wdm - 8; x += 11)
                {
                    _ctx.DrawRectangle(B(H("#a1887f").C()), null, new Rect(x, floor - 6, 8, 1.2));
                    _ctx.DrawRectangle(B(P1.C()), null, new Rect(x + 2, floor - 10, 3.4, 5));
                    _ctx.DrawEllipse(B(H("#e0ac69").C()), null, new Point(x + 3.7, floor - 11.4), 1.4, 1.4);
                }
                break;
        }
    }

    // ---------------------------------------------------------------- building work
    /// <summary>
    /// A building in one of the phases of its work: a fenced, cleared site; a concrete slab with bars; a steel frame in
    /// scaffolding with a crane over it; walls up in scaffolding; finishing touches (the building, with a little scaffolding left).
    /// </summary>
    void Construction(BuildingLook b, string phase, double x0, double y0, double x1, double y1, double px, double py, double pw, double pd)
    {
        var earth = (S.Tilt ? H("#e3d9c6") : H("#b08a5a")).C(0.75);
        Poly(Rect3(px + 0.4, py + 0.4, px + pw - 0.4, py + pd - 0.4), earth);
        double h = b.H;
        switch (phase)
        {
            case "site":
                // a site cabin and a digger on cleared earth
                Box(px + 1, py + pd - 3.5, px + 5, py + pd - 1.2, 2.4, H("#f2b705"), H("#e0a800"));
                Box(x0 + (x1 - x0) * 0.4, y0 + 2, x0 + (x1 - x0) * 0.4 + 3, y0 + 4, 1.6, H("#f9a825"));
                Line(new(x0 + (x1 - x0) * 0.4 + 3, y0 + 3, 1.6), new(x0 + (x1 - x0) * 0.4 + 6, y0 + 3, 0.5), H("#3d434c").C(), Math.Max(1, 0.25 * s));
                break;
            case "foundations":
                Box(x0, y0, x1, y1, 0.4, S.Concrete.Shade(0.95), S.Concrete);
                for (double x = x0 + 1; x < x1; x += 2) Line(new(x, y0 + 0.5, 0.4), new(x, y1 - 0.5, 0.4), H("#8d5a3c").C(0.7), 0.5);
                break;
            case "frame":
            case "cladding":
                {
                    Box(x0, y0, x1, y1, 0.4, S.Concrete.Shade(0.95), S.Concrete);
                    var steel = (_night ? H("#d98a4a") : H("#c4672c")).C();
                    if (phase == "cladding")
                    {
                        var wall = b.Body is "glass" ? S.Glass : b.Body is "modern" ? S.Wall : b.Body == "cabin" ? H("#cfd8dc") : S.Brick;
                        Poly([new(x0, y1, 0.4), new(x1, y1, 0.4), new(x1, y1, h), new(x0, y1, h)], Lit(wall, 0, 1, 0).C(), Outline(0.6));
                        Poly([new(x1, y0, 0.4), new(x1, y1, 0.4), new(x1, y1, h), new(x1, y0, h)], Lit(wall, 1, 0, 0).C(), Outline(0.6));
                        Poly(Rect3(x0, y0, x1, y1, h), Lit(S.Concrete.Shade(0.85), 0, 0, 1).C(0.9));
                    }
                    double floorH = Math.Max(2.6, h / Math.Max(1, Math.Round(h / 3.5)));
                    for (double x = x0; x <= x1 + 0.01; x += Math.Max(2, (x1 - x0) / Math.Max(1, Math.Round((x1 - x0) / 4))))
                        foreach (var y in new[] { y0, y1 })
                            Line(new(x, y, 0.4), new(x, y, h), steel, Math.Max(0.8, 0.18 * s));
                    for (double z = floorH; z <= h + 0.01; z += floorH)
                    {
                        Line(new(x0, y1, z), new(x1, y1, z), steel, Math.Max(0.8, 0.16 * s));
                        Line(new(x1, y0, z), new(x1, y1, z), steel, Math.Max(0.8, 0.16 * s));
                    }
                    Scaffolding(x0, y0, x1, y1, h, half: false);
                    if (h >= 5) Crane(Math.Min(x1 + 2, px + pw - 1), y0 + 1, h + 14);
                    break;
                }
        }
        // Hoarding round the site, in the club's colour.
        var board = P1.Shade(0.95).C(0.92);
        Poly([new(px + 0.3, py + pd - 0.3, 0), new(px + pw - 0.3, py + pd - 0.3, 0), new(px + pw - 0.3, py + pd - 0.3, 1.8), new(px + 0.3, py + pd - 0.3, 1.8)], board, Outline(0.5));
        Poly([new(px + pw - 0.3, py + 0.3, 0), new(px + pw - 0.3, py + pd - 0.3, 0), new(px + pw - 0.3, py + pd - 0.3, 1.8), new(px + pw - 0.3, py + 0.3, 1.8)], P1.Shade(0.8).C(0.92), Outline(0.5));
    }

    /// <summary>Scaffolding on the two walls we see: poles, boards and diagonal braces.</summary>
    protected void Scaffolding(double x0, double y0, double x1, double y1, double h, bool half)
    {
        var c = (_night ? H("#9aa3ad") : H("#8d939a")).C(0.9);
        double xe = half ? x0 + (x1 - x0) * 0.4 : x1;
        for (double z = 0; z <= h + 0.01; z += 2) Line(new(x0 - 0.3, y1 + 0.8, z), new(xe + 0.3, y1 + 0.8, z), c, 0.7);
        for (double x = x0; x <= xe + 0.01; x += 2.4) Line(new(x, y1 + 0.8, 0), new(x, y1 + 0.8, h), c, 0.7);
        if (half) return;
        for (double z = 0; z <= h + 0.01; z += 2) Line(new(x1 + 0.8, y0 - 0.3, z), new(x1 + 0.8, y1 + 0.3, z), c, 0.7);
        for (double y = y0; y <= y1 + 0.01; y += 2.4) Line(new(x1 + 0.8, y, 0), new(x1 + 0.8, y, h), c, 0.7);
    }

    /// <summary>A tower crane: a mast, a jib and a counterweight; a red light at night.</summary>
    protected void Crane(double x, double y, double h)
    {
        var col = H("#f9a825").C();
        Line(new(x, y, 0), new(x, y, h), col, Math.Max(1.2, 0.4 * s));
        Line(new(x - 6, y, h), new(x + 18, y, h), col, Math.Max(1, 0.3 * s));
        Line(new(x + 13, y, h), new(x + 13, y, h * 0.45), H("#3d434c").C(), 0.6);
        Box(x - 7, y - 0.8, x - 4, y + 0.8, 1.6, H("#5b636b"), null, h - 1.6);
        if (_night) _glows.Add((P(x + 18, y, h), 6, true));
    }

    /// <summary>Night lights from windows, lamps and cranes, glowing over the picture.</summary>
    protected void Glows()
    {
        if (!_night) return;
        foreach (var (p, r, red) in _glows)
            Glow(p, r * k, red ? Color.FromArgb(220, 255, 60, 60) : Color.FromArgb(200, 255, 236, 190));
        _glows.Clear();
    }
}
