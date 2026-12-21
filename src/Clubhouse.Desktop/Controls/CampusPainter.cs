using Avalonia;
using Avalonia.Media;
using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Desktop.Iso;

namespace Clubhouse.Desktop.Controls;

/// <summary>
/// Paints a campus (<see cref="CampusScene"/>) with the illustration kit: the site's grass and hedges, the lane in, every
/// plot with what stands on it (buildings from their art, pitches, the goalkeepers' area, small-sided pitches, an indoor
/// hall, the mini-stadium, the car park), and trees round the edge. Flat things go down first, then everything standing
/// in painter's order, back to front. It records each plot's outline on the picture for picking.
/// </summary>
internal sealed class CampusPainter : IsoPainter
{
    readonly CampusScene _c;
    readonly double[] _b;

    /// <summary>Each plot's outline on the picture, flat ones first and standing ones after, so the last that holds a point is in front.</summary>
    public List<(string Plot, Point[] Outline)> Regions { get; } = [];
    /// <summary>A point over each plot (the top of its building, or its middle), for tests.</summary>
    public Dictionary<string, Point> Marks { get; } = [];
    /// <summary>How many full-size or youth pitches the picture shows, and how many of them are all-weather, for tests.</summary>
    public int Pitches { get; private set; }
    public int AllWeather { get; private set; }
    /// <summary>Whether the picture shows an indoor pitch or hall.</summary>
    public bool Indoor { get; private set; }

    static IsoView ViewOf(CampusScene c)
    {
        var b = c.Layout.Bounds;
        return new IsoView([b[0] - 4, b[1] - 4, b[2] + 4, b[3] + 14], 16, ZFit: 0.6, Lift: 0.2, Elev: 40, KMin: 0.3, KMax: 1.6, OlwMin: 0.4, OlwMax: 1.2);
    }

    public CampusPainter(CampusScene c, GroundLook look, double width, double height, FontFamily display)
        : base(look, width, height, display, c.KitPrimary, c.KitSecondary, ViewOf(c))
    {
        _c = c;
        _b = [.. c.Layout.Bounds];
        _seed = 20261219u ^ c.KitPrimary ^ (uint)c.Layout.Key.Length * 7919u;
    }

    public void Paint(DrawingContext ctx)
    {
        _ctx = ctx;
        _glows.Clear();
        SkyGradient();
        double x0 = _b[0], y0 = _b[1], x1 = _b[2], y1 = _b[3];
        // The fields round the site, the site itself, and the lane along its front.
        Poly(Rect3(x0 - 60, y0 - 60, x1 + 60, y1 + 40), S.Ground.Shade(0.94).C());
        Poly(Rect3(x0, y0, x1, y1), S.Ground.C());
        RoadSurface(x0 - 60, y1 + 4, x1 + 60, y1 + 12, 'x');
        Poly(Rect3(x0, y1, x1, y1 + 4), S.Paving.C());

        foreach (var p in _c.Pieces) Flat(p);
        foreach (var p in _c.Pieces) Regions.Add((p.Id, Outline(p.Plot, 0)));

        // Everything standing, back to front, with the hedge and trees.
        var standing = new List<(double Depth, Action Draw)>();
        foreach (var p in _c.Pieces)
        {
            var piece = p;
            double mx = (p.Plot.X0 + p.Plot.X1) / 2, my = (p.Plot.Y0 + p.Plot.Y1) / 2;
            standing.Add((Depth(mx, p.Plot.Y1), () => Standing(piece)));
        }
        for (double x = x0 + 4; x < x1 - 2; x += 9 + Rnd() * 6)
        {
            double tx = x, h = 5 + Rnd() * 3, r = 2.2 + Rnd() * 1.2;
            standing.Add((Depth(tx, y0 - 3), () => TreeAt(tx, y0 - 3, h, r)));
        }
        for (double y = y0 + 6; y < y1 - 4; y += 10 + Rnd() * 6)
        {
            double ty = y, h = 5 + Rnd() * 3, r = 2.2 + Rnd() * 1.2;
            standing.Add((Depth(x0 - 3, ty), () => TreeAt(x0 - 3, ty, h, r)));
            double h2 = 5 + Rnd() * 3, r2 = 2.2 + Rnd() * 1.2;
            standing.Add((Depth(x1 + 3, ty), () => TreeAt(x1 + 3, ty, h2, r2)));
        }
        if (_c.Kind == CampusKind.Academy) Dressing(standing);
        foreach (var (_, draw) in standing.OrderBy(s => s.Depth)) draw();

        // A low hedge along the front, with the gate.
        double gx = (x0 + x1) / 2;
        foreach (var (hx0, hx1) in new[] { (x0, gx - 5), (gx + 5, x1) })
            Box(hx0, y1 + 0.4, hx1, y1 + 1.4, 1.1, S.Grass2.Shade(0.8), S.Grass2.Shade(0.9));
        Glows();
    }

    /// <summary>
    /// How the academy's stage dresses its grounds: a sign at the gate, a fence round the youth pitches, planters along
    /// the front and flags by the gate. (Small-sided areas and the mini-stadium come with the stage through their plots.)
    /// </summary>
    void Dressing(List<(double Depth, Action Draw)> standing)
    {
        var stage = _c.AcademyLook;
        double x0 = _b[0], x1 = _b[2], y1 = _b[3], gx = (x0 + x1) / 2;
        if (stage.Has("fence"))
        {
            var youth = _c.Pieces.Where(p => p.Kind == PlotKind.Pitch && p.Plot.For == CampusKind.Academy && p.InUse).Select(p => p.Plot).ToList();
            if (youth.Count > 0)
            {
                double fx0 = youth.Min(p => p.X0) + 0.5, fy0 = youth.Min(p => p.Y0) + 0.5, fx1 = youth.Max(p => p.X1) - 0.5, fy1 = youth.Max(p => p.Y1) - 0.5;
                standing.Add((Depth(fx0, fy0) - 1e3, () => FenceSides(fx0, fy0, fx1, fy1, 2, P2.Shade(0.8), near: false)));
                standing.Add((Depth(fx1, fy1), () => FenceSides(fx0, fy0, fx1, fy1, 2, P2.Shade(0.8), near: true)));
            }
        }
        if (stage.Has("planters"))
            for (double x = x0 + 6; x < x1 - 4; x += 12)
            {
                double px = x;
                standing.Add((Depth(px, y1 + 2), () => Circle(P(px, y1 + 2, 0.9), 0.9 * s, (S.Tree.Length > 0 ? S.Tree[0] : S.Grass).Shade(0.9).C(), Outline(0.5))));
            }
        if (stage.Has("flags"))
            for (int i = 0; i < 3; i++)
            {
                double fx = gx + 7 + i * 2.6, fy = y1 + 2.4;
                var col = i % 2 == 0 ? P1 : P2;
                standing.Add((Depth(fx, fy), () =>
                {
                    Line(new(fx, fy, 0), new(fx, fy, 7), (_night ? H("#9aa3ad") : H("#6b7280")).C(), Math.Max(0.8, 0.1 * s));
                    Poly([new(fx, fy, 7), new(fx + 1.6 * ct, fy - 1.6 * st, 6.9), new(fx + 1.6 * ct, fy - 1.6 * st, 5.9), new(fx, fy, 6)], col.C(), Outline(0.5));
                }
                ));
            }
        if (stage.Has("sign"))
            standing.Add((Depth(gx - 9, y1 + 2.4), () =>
            {
                foreach (var x in new[] { gx - 12, gx - 6 }) Line(new(x, y1 + 2.4, 0), new(x, y1 + 2.4, 2.6), S.Steel.C(), Math.Max(0.8, 0.12 * s));
                Sign("ACADEMY", gx - 12.5, gx - 5.5, y1 + 2.4, 3.6);
            }
            ));
    }

    /// <summary>A plot's ground outline on the picture, raised to a height for a standing thing.</summary>
    Point[] Outline(CampusPlot p, double h)
        => h <= 0 ? [.. Rect3(p.X0, p.Y0, p.X1, p.Y1).Select(P)]
                  : Hull(Rect3(p.X0, p.Y0, p.X1, p.Y1).Concat(Rect3(p.X0, p.Y0, p.X1, p.Y1, h)).Select(P));

    void Flat(CampusPiece p)
    {
        var q = p.Plot;
        double mx = (q.X0 + q.X1) / 2, my = (q.Y0 + q.Y1) / 2;
        Marks[p.Id] = P(mx, my);
        switch (p.Kind)
        {
            case PlotKind.Building:
                if (p.Look is { Built: true } && !p.Preview) Poly(Rect3(q.X0 + 0.3, q.Y0 + 0.3, q.X1 - 0.3, q.Y1 - 0.3), S.Paving.C());
                else PlotMarking(q.X0 + 0.5, q.Y0 + 0.5, q.X1 - 0.5, q.Y1 - 0.5, stake: p.Facility is null);
                break;
            case PlotKind.Pitch:
                if (p.InUse)
                {
                    PitchSurface(mx, my, q.W - 8, q.D - 8, p.Surface);
                    Pitches++;
                    if (p.Surface == "3g") AllWeather++;
                }
                else Poly(Rect3(q.X0 + 2, q.Y0 + 2, q.X1 - 2, q.Y1 - 2), S.Grass2.Shade(0.97).C(0.55));
                break;
            case PlotKind.Keepers or PlotKind.SmallSided:
                if (p.InUse) PitchSurface(mx, my, q.W - 4, q.D - 4, p.Kind == PlotKind.SmallSided ? "3g" : "grass");
                else PlotMarking(q.X0 + 1, q.Y0 + 1, q.X1 - 1, q.Y1 - 1, stake: false);
                break;
            case PlotKind.Hall:
                if (p.InUse) Poly(Rect3(q.X0 + 1, q.Y0 + 1, q.X1 - 1, q.Y1 - 1), S.Paving.C());
                else PlotMarking(q.X0 + 1, q.Y0 + 1, q.X1 - 1, q.Y1 - 1, stake: false);
                break;
            case PlotKind.MiniStadium:
                if (p.InUse) PitchSurface(mx, my + 2, q.W - 16, q.D - 18, "grass");
                else PlotMarking(q.X0 + 1, q.Y0 + 1, q.X1 - 1, q.Y1 - 1, stake: false);
                break;
            case PlotKind.CarPark:
                CarParkSurface(q.X0, q.Y0, q.X1, q.Y1);
                break;
        }
    }

    void Standing(CampusPiece p)
    {
        var q = p.Plot;
        double mx = (q.X0 + q.X1) / 2, my = (q.Y0 + q.Y1) / 2;
        switch (p.Kind)
        {
            case PlotKind.Building when p.Look is { } look && (look.Built || p.Preview):
                DrawBuilding(look, q.X0, q.Y0, q.W, q.D, p.Preview);
                Regions.Add((p.Id, Outline(q, look.H)));
                Marks[p.Id] = P(mx, q.Y0 + 0.6 + look.D / 2, look.H);
                break;
            case PlotKind.Pitch when p.InUse:
                {
                    double w = q.W - 8, d = q.D - 8, gw = p.Surface == "school" ? 5 : 7.32;
                    GoalAt(mx - w / 2, my, -1, gw);
                    GoalAt(mx + w / 2, my, 1, gw);
                    if (p.Floodlit)
                        foreach (var (fx, fy) in new[] { (mx - w / 2 - 2, my - d / 2 - 2), (mx + w / 2 + 2, my - d / 2 - 2), (mx - w / 2 - 2, my + d / 2 + 2), (mx + w / 2 + 2, my + d / 2 + 2) })
                            FloodAt(fx, fy, 14);
                    if (p.Surface == "3g") { FenceSides(q.X0 + 1, q.Y0 + 1, q.X1 - 1, q.Y1 - 1, 3, null, near: false); FenceSides(q.X0 + 1, q.Y0 + 1, q.X1 - 1, q.Y1 - 1, 3, null, near: true); }
                    Regions.Add((p.Id, Outline(q, 2.4)));
                    break;
                }
            case PlotKind.Keepers when p.InUse:
                GoalAt(q.X0 + 3, my, -1, 7.32);
                GoalAt(q.X1 - 3, my, 1, 7.32);
                break;
            case PlotKind.SmallSided when p.InUse:
                GoalAt(q.X0 + 2.5, my, -1, 3.6);
                GoalAt(q.X1 - 2.5, my, 1, 3.6);
                FenceSides(q.X0 + 0.5, q.Y0 + 0.5, q.X1 - 0.5, q.Y1 - 0.5, 1.2, null, near: false);
                FenceSides(q.X0 + 0.5, q.Y0 + 0.5, q.X1 - 0.5, q.Y1 - 0.5, 1.2, null, near: true);
                break;
            case PlotKind.Hall when p.InUse:
                {
                    // An indoor pitch is a vault over part of the plot; the full-size hall covers it.
                    double x1 = p.Full ? q.X1 - 1 : q.X0 + 1 + (q.W - 2) * 0.62;
                    HallAt(q.X0 + 1, q.Y0 + 1, x1, q.Y1 - 1, p.Full ? 14 : 10, S.Tilt ? H("#f4f2ec") : H("#dfe4e8"));
                    Indoor = true;
                    Regions.Add((p.Id, Outline(q, p.Full ? 14 : 10)));
                    Marks[p.Id] = P((q.X0 + x1) / 2, my, p.Full ? 14 : 10);
                    break;
                }
            case PlotKind.MiniStadium when p.InUse:
                {
                    double w = q.W - 16, d = q.D - 18, py = my + 2;
                    GoalAt(mx - w / 2, py, -1, 7.32);
                    GoalAt(mx + w / 2, py, 1, 7.32);
                    SmallStand(q.X0 + 4, q.X1 - 4, py - d / 2 - 2, 4, P1);
                    foreach (var (fx, fy) in new[] { (q.X0 + 2, q.Y0 + 2), (q.X1 - 2, q.Y0 + 2), (q.X0 + 2, q.Y1 - 2), (q.X1 - 2, q.Y1 - 2) }) FloodAt(fx, fy, 16);
                    Regions.Add((p.Id, Outline(q, 8)));
                    Marks[p.Id] = P(mx, q.Y0 + 6, 8);
                    break;
                }
            case PlotKind.CarPark:
                {
                    var cars = new[] { H("#c62828"), H("#1565c0"), H("#eceff1"), H("#37474f"), H("#f9a825"), H("#2e7d32") };
                    int i = 0;
                    for (double x = q.X0 + 2.5; x < q.X1 - 1.5; x += 3)
                    {
                        if (Rnd() < 0.55) CarAt(x, q.Y0 + 3, cars[i++ % cars.Length]);
                        if (Rnd() < 0.45) CarAt(x, q.Y1 - 3, cars[i++ % cars.Length]);
                    }
                    break;
                }
        }
    }
}
