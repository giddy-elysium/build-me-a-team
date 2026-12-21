// A frozen copy of the stadium painter as it was before the illustration kit was split out of it (Grounds 2.0 slice G3a).
// AC-124 compares the kit-based painter against this, pixel for pixel. Do not change it.
using Avalonia;
using Avalonia.Media;
using Clubhouse.App;
using Clubhouse.Core.Domain;

namespace Clubhouse.Desktop.Tests.Reference;

/// <summary>
/// The stadium's facilities, drawn by level: what a supporter would see of each one, from a burger van and a volunteer
/// with a mower at level 1 to a glass food hall and a spider-cam at level 10. Facilities on the plaza and round the
/// back are drawn only when the ground has a town round it; those on and round the pitch are always drawn. Where each
/// one was drawn is kept in <see cref="Marks"/>, for the pins on the Facilities page.
/// </summary>
internal sealed partial class ReferenceStadiumPainter
{
    /// <summary>Where each facility was drawn (its key to a point on the picture), for pins.</summary>
    public Dictionary<string, Point> Marks { get; } = [];

    /// <summary>Facilities are drawn only for a ground that has them; a ground without any keeps its look's defaults.</summary>
    bool HasFacilities => _g.Facilities.Count > 0;

    /// <summary>Fan-zone tents for each level of the supporters' bar.</summary>
    static readonly int[] FanTents = [0, 1, 2, 2, 3, 4, 6, 8, 9, 12, 12];

    static readonly (double X, double Y, double R)[] RoughPatches = [(-47, 0, 6), (47, 0, 6), (0, 0, 7), (-20, 5, 4), (24, -6, 4)];
    static readonly (double X, double Y, double R)[] WornPatches = [(-47, 0, 6), (47, 0, 6), (0, 0, 7)];

    /// <summary>Painted sponsors' boards in faded colours, before there are proper displays.</summary>
    static readonly Rgb[] Painted = [H("#d9d4c7"), H("#c9c2b0"), H("#e3ddcf")];

    /// <summary>LED boards to glow in daylight (at night they join the other boards' glow).</summary>
    readonly List<(Point[] Q, Rgb C)> _ledGlow = [];

    void Mark(string key, double x, double y, double z) => Marks.TryAdd(key, P(x, y, z));
    void Mark(string key, V3 at) => Marks.TryAdd(key, P(at));

    /// <summary>An ellipse on the picture, turned by <paramref name="turn"/> radians.</summary>
    void Oval(Point c, double rx, double ry, double turn, Color col, IPen? pen = null)
    {
        if (turn == 0) { _ctx.DrawEllipse(B(col), pen, c, rx, ry); return; }
        using (_ctx.PushTransform(Matrix.CreateRotation(turn) * Matrix.CreateTranslation(c.X, c.Y)))
            _ctx.DrawEllipse(B(col), pen, new Point(0, 0), rx, ry);
    }

    /// <summary>A solid block: its two sides that face the camera, then its top.</summary>
    void Box(double x0, double y0, double x1, double y1, double h, Rgb col, Rgb? top = null, double z0 = 0)
    {
        Poly([new(x0, y1, z0), new(x1, y1, z0), new(x1, y1, z0 + h), new(x0, y1, z0 + h)], Lit(col, 0, 1, 0).C(), Outline(0.6));
        Poly([new(x1, y0, z0), new(x1, y1, z0), new(x1, y1, z0 + h), new(x1, y0, z0 + h)], Lit(col, 1, 0, 0).C(), Outline(0.6));
        Face(Rect3(x0, y0, x1, y1, z0 + h), top ?? col, 0, 0, 1, 1, Outline());
    }

    /// <summary>A glass pavilion with mullions and a flat roof; lit warm at night.</summary>
    void GlassBox(double x0, double y0, double x1, double y1, double h, Rgb frame, double z0 = 0)
    {
        var warm = _night ? H("#ffd58a") : S.Glass;
        Poly([new(x0, y1, z0), new(x1, y1, z0), new(x1, y1, z0 + h), new(x0, y1, z0 + h)], warm.C(_night ? 0.9 : 0.85), Outline(0.6));
        Poly([new(x1, y0, z0), new(x1, y1, z0), new(x1, y1, z0 + h), new(x1, y0, z0 + h)], (_night ? warm.Shade(0.8) : S.GlassDark).C(0.9), Outline(0.6));
        for (double x = x0 + 2; x < x1 - 0.5; x += 2) Line(new(x, y1 + 0.02, z0), new(x, y1 + 0.02, z0 + h), frame.C(), 0.6);
        Face(Rect3(x0 - 0.3, y0 - 0.3, x1 + 0.3, y1 + 0.3, z0 + h), frame, 0, 0, 1, 1, Outline());
    }

    /// <summary>A striped awning over a kiosk front.</summary>
    void Awning(double x0, double x1, double y, double z, Rgb col)
    {
        const int n = 4;
        for (int i = 0; i < n; i++)
        {
            double a = x0 + (x1 - x0) * i / n, b = x0 + (x1 - x0) * (i + 1) / n;
            Poly([new(a, y, z), new(b, y, z), new(b, y + 1.2, z - 0.7), new(a, y + 1.2, z - 0.7)], (i % 2 == 1 ? H("#ffffff") : col).C(), Outline(0.5));
        }
    }

    /// <summary>Facilities on the plaza in front of the ground and round its back, added as props so they sort by depth.</summary>
    void FacilityProps(Action<double, double, Action> add)
    {
        if (!HasFacilities) return;
        var white = H("#ffffff");

        // Food and drink along the front of the plaza: a van, then kiosks, bars, a food hall and a market.
        int cat = _g.Level("catering");
        if (cat is >= 1 and <= 2)
            add(-30, 66, () => { Box(-33, 63, -27, 66, 2.6, H("#f4f1ea")); Awning(-32.5, -27.5, 66, 2.2, P1); Mark("catering", -30, 65, 3.5); });
        if (cat >= 3)
        {
            double[] xs = cat >= 5 ? [-54, -40, -26, 26, 40, 54] : cat >= 4 ? [-48, -30, 30, 48] : [-40, 0.01, 40];
            foreach (var x in xs)
            {
                if (cat >= 8 && x < -20) continue;   // the food hall stands there
                add(x, 66, () =>
                {
                    double w = cat >= 5 ? 5 : 3.2;
                    Box(x - w / 2, 63, x + w / 2, 65.6, 2.8, cat >= 5 ? H("#3a3f48") : H("#f4f1ea"), cat >= 5 ? P1 : H("#e8e3d7"));
                    Awning(x - w / 2, x + w / 2, 65.6, 2.5, cat >= 5 ? P2 : P1);
                    Mark("catering", x, 64, 3.6);
                });
            }
        }
        if (cat >= 8) add(-38, 70, () => { GlassBox(-58, 63, -20, 70, cat >= 10 ? 6 : 4.6, H("#e9edf0")); Mark("catering", -38, 66, 6); });
        if (cat >= 9)
            for (double x = 12; x < 34; x += 4.5)
            {
                double ux = x;
                add(ux, 69, () =>
                {
                    Line(new(ux, 68, 0), new(ux, 68, 2.6), H("#6b6f77").C(), 0.6);
                    Oval(P(ux, 68, 2.8), 1.8 * s, 0.9 * s * se, 0, (ux % 9 < 4.5 ? P1 : white).C());
                });
            }

        // Turnstiles at the plaza's two entrances: a gate and cash box, brick huts, electronic gates, glass pavilions.
        int tt = _g.Level("turnstiles");
        if (tt > 0)
            foreach (var ex in new[] { -64.0, 64.0 })
                add(ex, 63, () =>
                {
                    if (tt <= 2)
                    {
                        for (double x = ex - 5; x <= ex + 5; x += 1) Line(new(x, 62, 0), new(x, 62, 2), H("#7a7f87").C(), 0.5);
                        Line(new(ex - 5, 62, 2), new(ex + 5, 62, 2), H("#7a7f87").C(), 0.8);
                        Box(ex - 1, 61.4, ex + 1, 62.6, 2.2, H("#8b8f96"));
                    }
                    else if (tt <= 4)
                    {
                        Box(ex - 3, 61, ex + 3, 63.5, 2.6, S.Brick, H("#5b5f66"));
                        for (double x = ex - 2.4; x < ex + 2.5; x += 1.2) Line(new(x, 63.55, 0.6), new(x, 63.55, 1.4), H("#c9ced4").C(), 0.8);
                    }
                    else if (tt <= 6)
                    {
                        Box(ex - 4, 61, ex + 4, 63.6, 2.8, H("#4a505a"), H("#2e333b"));
                        for (double x = ex - 3.4; x < ex + 3.5; x += 1.1) Circle(P(x, 63.65, 2), 0.18 * s, H("#39e07a").C());
                    }
                    else
                    {
                        GlassBox(ex - 5, 60.5, ex + 5, 63.8, 3.4, H("#e9edf0"));
                        Poly([new(ex - 6, 63.8, 3.6), new(ex + 6, 63.8, 3.6), new(ex + 6, 66.5, 3.2), new(ex - 6, 66.5, 3.2)], Lit(P1, 0, 0.4, 0.9).C(), Outline(0.6));
                        for (double x = ex - 4.2; x < ex + 4.5; x += 1.1) Circle(P(x, 63.9, 1.6), 0.16 * s, H("#39e07a").C());
                    }
                    Mark("turnstiles", ex, 62, 3.5);
                });
        if (tt >= 9) add(0, 63, () => GlassBox(-6, 60.5, 6, 63.8, 3.4, H("#e9edf0")));

        // CCTV masts round the ground, one more each level; red lights from level 6.
        int cc = _g.Level("cctv");
        (double X, double Y)[] masts = [(-100, 60), (100, 60), (-60, 86), (60, 86), (-100, -60), (96, -60), (0, 87), (-30, -86), (30, -86), (100, 0)];
        foreach (var (x, y) in masts.Take(cc))
            add(x, y, () =>
            {
                Line(new(x, y, 0), new(x, y, 9), H("#9aa1aa").C(), 0.6 * k + 0.4);
                Box(x - 0.5, y - 0.3, x + 0.5, y + 0.3, 0.6, H("#2b2f36"), H("#2b2f36"), 8.6);
                if (cc >= 6) Circle(P(x, y + 0.4, 8.9), 0.15 * s, H("#ff4d4d").C());
                Mark("cctv", x, y, 9.5);
            });

        // The scoreboard: a tannoy on a pole, then a board on posts, then a replay screen.
        int pa = _g.Level("pa-scoreboard");
        if (pa >= 1)
            add(-82, 64, () =>
            {
                if (pa <= 2)
                {
                    Line(new(-82, 64, 0), new(-82, 64, 6), H("#7a7f87").C(), 0.8);
                    Box(-82.6, 63.6, -81.4, 64.6, 0.9, H("#d9d4c7"), H("#d9d4c7"), 5.4);
                }
                else
                {
                    double w = pa >= 7 ? 14 : pa >= 5 ? 10 : 7, h = pa >= 7 ? 6.5 : 4;
                    const double z = 4;
                    foreach (var x in new[] { -82 - w / 2 + 1, -82 + w / 2 - 1 }) Line(new(x, 64, 0), new(x, 64, z), H("#5b5f66").C(), 1.2);
                    Box(-82 - w / 2, 63.2, -82 + w / 2, 64, h, H("#1b1e23"), H("#2b2f36"), z);
                    V3[] screen = [new(-82 - w / 2 + 0.4, 64.05, z + 0.4), new(-82 + w / 2 - 0.4, 64.05, z + 0.4), new(-82 + w / 2 - 0.4, 64.05, z + h - 0.4), new(-82 - w / 2 + 0.4, 64.05, z + h - 0.4)];
                    if (pa >= 7)
                    {
                        Poly(screen, P1.Mix(H("#1a1d22"), 0.25).C());
                        Poly([new(-84, 64.1, z + 1.2), new(-79, 64.1, z + 1.2), new(-79, 64.1, z + h - 1.2), new(-84, 64.1, z + h - 1.2)], P2.C(0.9));
                    }
                    else
                    {
                        Poly(screen, H("#0c0d10").C());
                        for (int i = 0; i < 4; i++)
                            Poly([new(-84 + i * 1.3, 64.1, z + 1.2), new(-83.2 + i * 1.3, 64.1, z + 1.2), new(-83.2 + i * 1.3, 64.1, z + 2.6), new(-84 + i * 1.3, 64.1, z + 2.6)], (pa >= 4 ? H("#ffb300") : white).C());
                    }
                }
                Mark("pa-scoreboard", -82, 64, pa >= 3 ? 9 : 6.5);
            });

        // Outside-broadcast trucks behind the north-east corner, with dishes from level 4.
        int bc = _g.Level("broadcast");
        for (int i = 0; i < Math.Min(5, (bc + 1) / 2); i++)
        {
            double x = 44 + i * 9;
            add(x, -78, () =>
            {
                Box(x - 1.4, -84, x + 1.4, -72, 3.4, H("#eef0f2"), H("#dfe3e7"));
                Poly([new(x + 1.45, -84, 1), new(x + 1.45, -72, 1), new(x + 1.45, -72, 2.4), new(x + 1.45, -84, 2.4)], P1.C(0.9));
                if (bc >= 4) Oval(P(x, -80, 4.6), 1.4 * s, 1.1 * s, -0.5, H("#f7f7f7").C(), Outline(0.6));
                Mark("broadcast", x, -78, 4);
            });
        }

        // A television studio on legs by the north-west corner: a booth, then a glass studio.
        int tv = _g.Level("tv-studio");
        if (tv >= 3)
            add(-74, -46, () =>
            {
                double w = tv >= 6 ? 9 : 6, h = tv >= 6 ? 4 : 3;
                const double z = 6;
                foreach (var (x, y) in new[] { (-74 - w / 2, -50.0), (-74 + w / 2, -50.0), (-74 - w / 2, -45.0), (-74 + w / 2, -45.0) })
                    Line(new(x, y, 0), new(x, y, z), H("#5b5f66").C(), 0.8);
                GlassBox(-74 - w / 2, -50, -74 + w / 2, -45, h, tv >= 6 ? P1 : H("#e9edf0"), z);
                Mark("tv-studio", -74, -47, z + h + 1);
            });

        // The family area on the plaza: a mini goal, then a bouncy castle, a slide and a carousel.
        int fa = _g.Level("family-area");
        if (fa >= 1)
            add(-50, 76, () =>
            {
                Line(new(-56, 80, 0), new(-56, 80, 1.2), white.C(), 0.7);
                Line(new(-52, 80, 0), new(-52, 80, 1.2), white.C(), 0.7);
                Line(new(-56, 80, 1.2), new(-52, 80, 1.2), white.C(), 0.7);
                if (fa >= 3)
                {
                    Box(-48, 72, -42, 77, 2.2, H("#ff5a5f"), H("#ffd54f"));
                    foreach (var (x, y) in new[] { (-48.0, 77.0), (-42.0, 77.0), (-42.0, 72.0) })
                        Circle(P(x, y, 3.2), 0.7 * s, (x < -45 ? H("#29b6f6") : H("#ffd54f")).C(), Outline(0.5));
                }
                if (fa >= 5)
                {
                    Box(-60, 72, -58, 78, 3.4, H("#29b6f6"), H("#29b6f6"));
                    Poly([new(-58, 72, 3.4), new(-58, 78, 3.4), new(-54, 78, 0), new(-54, 72, 0)], H("#ffd54f").C(), Outline(0.5));
                }
                if (fa >= 8)
                {
                    const double cx0 = -50, cy0 = 84;
                    var rim = Enumerable.Range(0, 12).Select(a => { double t = a / 12.0 * Math.PI * 2; return new V3(cx0 + Math.Cos(t) * 3.4, cy0 + Math.Sin(t) * 3.4, 3.6); }).ToArray();
                    for (int a = 0; a < 12; a++) Poly([rim[a], rim[(a + 1) % 12], new(cx0, cy0, 5.4)], (a % 2 == 1 ? white : P1).C(), Outline(0.4));
                    Line(new(cx0, cy0, 0), new(cx0, cy0, 5.4), H("#c9a227").C(), 1);
                }
                Mark("family-area", -50, 76, 4);
            });

        // A restaurant pavilion on the plaza; two storeys with a roof terrace from level 7.
        int rs = _g.Level("restaurant");
        if (rs >= 4)
            add(48, 76, () =>
            {
                double h = rs >= 7 ? 8 : 4.4;
                GlassBox(36, 68, 62, 82, h, H("#eef1f4"));
                if (rs >= 7)
                    for (double x = 40; x < 60; x += 5)
                    {
                        Line(new(x, 75, h), new(x, 75, h + 1.6), H("#6b6f77").C(), 0.6);
                        Oval(P(x, 75, h + 1.6), 1.6 * s, 0.8 * s * se, 0, white.C());
                    }
                else
                    for (double x = 38; x < 62; x += 5) Oval(P(x, 84, 2.4), 1.6 * s, 0.8 * s * se, 0, P2.C());
                Mark("restaurant", 49, 75, h + 2);
            });

        // Lifts on the accessible routes, at the back of the south stand.
        if (_g.Level("accessibility") >= 5)
            foreach (var x in new[] { -20.0, 20.0 })
                add(x, 61.5, () => { GlassBox(x - 1.2, 60, x + 1.2, 61.6, 14, H("#c9ced4")); Mark("accessibility", x, 61, 15); });

        // First aid: a hut with a red cross, then a medical room with an ambulance bay.
        int fd = _g.Level("first-aid");
        if (fd >= 1)
            add(-6, 66, () =>
            {
                if (fd <= 5)
                {
                    Box(-8, 63.5, -4, 66, 2.2, white);
                    Poly([new(-6.6, 66.02, 1), new(-5.4, 66.02, 1), new(-5.4, 66.02, 1.6), new(-6.6, 66.02, 1.6)], H("#e53935").C());
                }
                else
                {
                    Box(-10, 63, -6, 68, 2.4, white, H("#f2f2f2"));
                    Poly([new(-5.98, 64, 1.2), new(-5.98, 67, 1.2), new(-5.98, 67, 1.7), new(-5.98, 64, 1.7)], H("#2e7d32").C());
                    Poly([new(-9, 68.02, 0.6), new(-7, 68.02, 0.6), new(-7, 68.02, 1.4), new(-9, 68.02, 1.4)], H("#e53935").C());
                }
                Mark("first-aid", -7, 66, 3);
            });

        // Groundskeeping: a maintenance shed and workshop from level 6, a turf nursery from 9.
        int gk = _g.Level("groundskeeping");
        if (gk >= 6)
            add(98, 30, () =>
            {
                Box(93, 24, 103, 34, 4, H("#8d9aa6"), H("#6f7c88"));
                Poly([new(103.02, 26, 0), new(103.02, 32, 0), new(103.02, 32, 3.2), new(103.02, 26, 3.2)], H("#4b5560").C());
                Mark("groundskeeping", 98, 29, 5);
            });
        if (gk >= 9)
            add(98, 46, () =>
            {
                for (double y = 39; y < 53; y += 2.4) Poly(Rect3(93, y, 103, y + 1.6, 0.05), (y % 4.8 < 2.4 ? S.Grass : S.Grass2).C());
            });

        // Rainwater tanks beside the east stand.
        int rw = _g.Level("rainwater");
        for (int i = 0; i < Math.Min(4, (int)Math.Ceiling(rw / 2.5)); i++)
        {
            double y = -30 + i * 8;
            add(98, y, () => { Box(95, y - 2.5, 100, y + 2.5, rw >= 6 ? 5 : 3.4, H("#4f8a5b"), H("#5e9c69")); Mark("rainwater", 97, y, 5); });
        }

        // Solar canopies over the car park from level 7 (before that, panels go on the roofs).
        if (_g.Level("solar") >= 7)
            foreach (var y in new[] { 64.0, 82.0 })
                add(86, y + 6, () =>
                {
                    Line(new(72, y + 3, 0), new(72, y + 3, 3.4), H("#8b93a0").C(), 0.8);
                    Line(new(101, y + 3, 0), new(101, y + 3, 3.4), H("#8b93a0").C(), 0.8);
                    Poly([new(70, y, 3.6), new(102, y, 3.6), new(102, y + 6, 3.2), new(70, y + 6, 3.2)], H("#2c4a7a").C(0.95), Outline(0.6));
                    for (double x = 72; x < 102; x += 2.6) Line(new(x, y, 3.6), new(x, y + 6, 3.2), H("#5d7fb3").C(0.8), 0.5);
                    Mark("solar", 86, y + 3, 4);
                });

        // The supporters' bar puts a stage with its own screen in the fan zone from level 6.
        if (_g.Level("supporter-lounge") >= 6)
            add(-104, 74, () =>
            {
                Box(-106, 68, -102, 80, 1.2, H("#2b2f36"), H("#3a3f48"));
                Box(-104.6, 70, -103.4, 78, 5, H("#1b1e23"), H("#1b1e23"), 1.2);
                Poly([new(-103.35, 70.4, 2), new(-103.35, 77.6, 2), new(-103.35, 77.6, 5.8), new(-103.35, 70.4, 5.8)], P2.C());
            });
    }

    /// <summary>
    /// What the groundskeeping and drainage look like on the pitch itself, drawn before the stands so they cover it:
    /// a muddy ditch at the low end with level 1 drainage; a volunteer mowing a stripe at levels 1 and 2, then a
    /// ride-on mower by the corner flag.
    /// </summary>
    void PitchCare()
    {
        if (!HasFacilities) return;
        if (_g.Level("drainage") == 1)
        {
            Poly([new(54.2, -36, 0.02), new(56.2, -36, 0.02), new(56.2, 36, 0.02), new(54.2, 36, 0.02)], H("#7a5a36").C(), Outline(0.5));
            Poly([new(54.7, -35, 0.04), new(55.7, -35, 0.04), new(55.7, 35, 0.04), new(54.7, 35, 0.04)], H("#5b4128").C());
            foreach (var y in new[] { -24.0, -9, 7, 21 }) Oval(P(55.2, y, 0.06), 0.7 * s, 1.6 * s * se, -0.5, (_night ? H("#2f4a66") : H("#7fb6d6")).C(0.9));
            foreach (var (x, y) in new[] { (50.0, -20.0), (49.0, 12.0), (47.0, 25.0), (50.0, 2.0) }) Oval(P(x, y, 0.03), 2.4 * s, 1.6 * s * se, 0, H("#8b7a52").C(0.55));
            Mark("drainage", 55.2, 0, 1);
        }
        int gk = _g.Level("groundskeeping");
        if (gk is >= 1 and <= 2)
        {
            // A volunteer pushing a mower across the far side, leaving a freshly cut stripe behind.
            const double y = -27;
            Poly([new(4, y - 1, 0.03), new(24, y - 1, 0.03), new(24, y + 1, 0.03), new(4, y + 1, 0.03)], S.Grass.Shade(1.2).C(0.95));
            Box(24.2, y - 0.9, 26.2, y + 0.9, 0.9, H("#d84315"), H("#ef6c00"));
            Line(new(26.2, y, 0.9), new(28.2, y, 2.1), H("#3d434c").C(), 1.1);
            var at = P(28.8, y, 0);
            double h = 2.3 * s * ce, bw = 0.34 * s;
            _ctx.DrawRectangle(B(H("#2e7d32").C()), null, new Rect(at.X - bw, at.Y - h * 0.85, bw * 2, h * 0.6));
            _ctx.DrawRectangle(B(H("#3e4a57").C()), null, new Rect(at.X - bw * 0.85, at.Y - h * 0.3, bw * 1.7, h * 0.3));
            Circle(new Point(at.X, at.Y - h * 0.97), 0.26 * s, H("#e0ac69").C(), Outline(0.5));
            _ctx.DrawRectangle(B(H("#c62828").C()), null, new Rect(at.X - 0.3 * s, at.Y - h * 1.12, 0.6 * s, 0.14 * s));
            Mark("groundskeeping", 26, y, 3);
        }
        else if (gk is >= 3 and <= 5)
        {
            Box(53.4, 33.6, 56, 35.4, 1.1, H("#2e7d32"), H("#388e3c"));
            Line(new(54, 34.5, 1.1), new(54, 34.5, 2), H("#3d434c").C(), 0.8);
            Circle(P(54, 34.5, 2.1), 0.3 * s, H("#3d434c").C());
            Mark("groundskeeping", 54.7, 34.5, 2.6);
        }
    }

    /// <summary>Camera wires over the pitch: a cable-cam from commentary level 6, a spider-cam on four wires from 8.</summary>
    void CameraWires()
    {
        int cm = _g.Level("commentary");
        if (cm < 6) return;
        V3 cam = new(8, 6, 26);
        V3[] ends = cm >= 8 ? [new(-70, -52, 34), new(70, -52, 34), new(-70, 52, 34), new(70, 52, 34)] : [new(-62, -48, 30), new(62, -48, 30)];
        foreach (var e in ends) Line(e, cam, (_night ? H("#c9d3dd") : H("#3d434c")).C(0.7), 0.6);
        Box(cam.X - 0.8, cam.Y - 0.8, cam.X + 0.8, cam.Y + 0.8, 1, H("#1b1e23"), H("#2b2f36"), cam.Z - 1);
        Mark("commentary", cam.X, cam.Y, cam.Z + 1);
    }

    /// <summary>Solar panels go on the roofs at levels 3 to 6, one stand a level: south, north, west, then east.</summary>
    bool SolarRoof(ScenePart part)
    {
        int level = _g.Level("solar");
        return !part.IsCorner && (StandSide)part.Side switch
        {
            StandSide.South => level >= 3,
            StandSide.North => level >= 4,
            StandSide.West => level >= 5,
            StandSide.East => level >= 6,
            _ => false,
        };
    }

    void SolarPanels(Placed pl)
    {
        var R = pl.Prof.Roof!;
        var panel = H("#2c4a7a").C();
        for (double f = 0.08; f < 0.92; f += 0.07)
            Poly([pl.Wf(f, R.Df + 3, R.Zf - 0.1), pl.Wf(f + 0.055, R.Df + 3, R.Zf - 0.1), pl.Wf(f + 0.055, R.Db - 2, R.Zb + 0.1), pl.Wf(f, R.Db - 2, R.Zb + 0.1)], panel);
        Mark("solar", pl.Wf(0.5, (R.Df + R.Db) / 2, Math.Max(R.Zf, R.Zb) + 1));
    }
}
