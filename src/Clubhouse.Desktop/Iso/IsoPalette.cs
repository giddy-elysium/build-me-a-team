using Clubhouse.App;

namespace Clubhouse.Desktop.Iso;

/// <summary>
/// Everything that differs between the four looks (<see cref="GroundLook"/>): the colours of the ground, the buildings
/// and the people, the light, and a few touches. Every picture drawn with the kit uses one; a look is a palette, not a
/// redraw.
/// </summary>
internal sealed class IsoPalette
{
    public Rgb[] Sky = [];
    public Rgb Ground, Paving, PavingLine, Road, RoadLine, Grass, Grass2, Line, Concrete, Riser, Steel, Roof, Wall, Brick, Glass, GlassDark, Trunk, PlinthSide;
    public Rgb? Fascia, Figure, Outline;
    public double RoofAlpha = 1, FarRoof = 0.3, SeatSat = 1, Crowd = 0.9, Olw = 0.8, Amb = 0.6, Dif = 0.5, Shadow = 0.2, People = 1;
    public double[] Light = [0.5, 0.55, 0.67];
    public Rgb[] Tree = [], Hoard = [], Car = [];
    public bool Plinth, Night, Houses, Columns, Haze, Worn, Fanzone, Blimp, Flags, Tilt;

    static Rgb H(string s) => Rgb.Hex(s);

    /// <summary>The palette of a look.</summary>
    public static IsoPalette For(GroundLook look) => look switch
    {
        GroundLook.Miniature => new IsoPalette
        {
            Sky = [H("#e9e5dc"), H("#cfc8bb")], Ground = H("#dfe3d3"), Plinth = true, PlinthSide = H("#b9b09f"), Paving = H("#efebe3"), PavingLine = H("#e1dbd0"),
            Road = H("#cfcac0"), RoadLine = H("#f6f3ec"), Grass = H("#9cc77f"), Grass2 = H("#8fbb72"), Line = H("#ffffff"), Concrete = H("#ece8e0"), Riser = H("#dcd6cb"),
            Steel = H("#d4d6d8"), Roof = H("#ffffff"), RoofAlpha = 0.42, FarRoof = 0.26, Fascia = H("#f6f5f1"), Wall = H("#efebe4"), Brick = H("#d8b9a3"),
            Glass = H("#b9d2de"), GlassDark = H("#93b0bf"), SeatSat = 0.55, Crowd = 0.16, Figure = H("#ffffff"), Outline = H("#b8b1a4"), Olw = 0.6,
            Tree = [H("#b5cfa3"), H("#a3c28f"), H("#c3d8b2")], Trunk = H("#b59b7d"), Amb = 0.66, Dif = 0.42, Shadow = 0.13, Light = [0.55, 0.45, 0.7], Tilt = true,
            Hoard = [H("#f1efe9"), H("#e4e0d8")], Car = [H("#ffffff"), H("#eeeeee"), H("#dcdcdc"), H("#c9c9c9")], People = 0.25,
        },
        GroundLook.Heritage => new IsoPalette
        {
            Sky = [H("#c4c9c6"), H("#e8e3d7")], Ground = H("#7f9a69"), Paving = H("#b9b2a6"), PavingLine = H("#a39b8e"), Road = H("#5d5a57"), RoadLine = H("#d9d3c4"),
            Grass = H("#5f9a4c"), Grass2 = H("#568e44"), Line = H("#f4f1e8"), Concrete = H("#bdb7ab"), Riser = H("#a59e91"), Steel = H("#3d4a46"), Roof = H("#6f7c74"),
            RoofAlpha = 1, FarRoof = 0.42, Fascia = H("#2f4a3f"), Wall = H("#c9bfae"), Brick = H("#93492f"), Glass = H("#9fb2b5"), GlassDark = H("#6e8487"),
            SeatSat = 0.8, Crowd = 0.72, Outline = H("#3a3631"), Olw = 0.55, Tree = [H("#5f7d4a"), H("#4f6d3d"), H("#6b8a55")], Trunk = H("#5a4636"),
            Amb = 0.72, Dif = 0.3, Shadow = 0.08, Light = [0.3, 0.6, 0.75], Houses = true, Columns = true,
            Hoard = [H("#2f4a3f"), H("#e9dfc7"), H("#7a1f3d"), H("#c9a227")], Car = [H("#5c6b73"), H("#7a1f3d"), H("#2f4a3f"), H("#d8d2c4"), H("#3b3b3b")], People = 0.6, Haze = true, Worn = true,
        },
        GroundLook.Matchday => new IsoPalette
        {
            Night = true, Sky = [H("#060a1c"), H("#15173b"), H("#3d2753"), H("#b8573f")], Ground = H("#1a281f"), Paving = H("#3a3e44"), PavingLine = H("#2f3338"),
            Road = H("#202328"), RoadLine = H("#6b6f77"), Grass = H("#3fae5c"), Grass2 = H("#35a052"), Line = H("#ffffff"), Concrete = H("#6c7179"), Riser = H("#565b63"),
            Steel = H("#8b93a0"), Roof = H("#2a3140"), RoofAlpha = 0.62, FarRoof = 0.3, Wall = H("#3a3f4a"), Brick = H("#5b3a33"), Glass = H("#33475e"), GlassDark = H("#1c2a3a"),
            SeatSat = 1.05, Crowd = 1, Tree = [H("#1d3324"), H("#18301f"), H("#223a29")], Trunk = H("#141c17"), Amb = 0.42, Dif = 0.3, Shadow = 0, Light = [0.4, 0.5, 0.75],
            Hoard = [H("#00e5ff"), H("#ff3d7f"), H("#ffd600"), H("#76ff03"), H("#ffffff")], Car = [H("#30343c"), H("#3a3f48"), H("#2a2e35"), H("#454b55")], People = 1, Flags = true,
        },
        _ => new IsoPalette
        {
            Sky = [H("#4fb3f6"), H("#bfe8ff")], Ground = H("#7ccf5a"), Paving = H("#f4e9d4"), PavingLine = H("#e6d6b8"), Road = H("#59606b"), RoadLine = H("#ffffff"),
            Grass = H("#4cb35a"), Grass2 = H("#3fa24e"), Line = H("#ffffff"), Concrete = H("#e9e4da"), Riser = H("#cfc7b8"), Steel = H("#e8ecef"), Roof = H("#ffffff"),
            RoofAlpha = 0.55, FarRoof = 0.24, Wall = H("#f2efe8"), Brick = H("#c2583b"), Glass = H("#7fd0f0"), GlassDark = H("#3a93c4"), SeatSat = 1.15, Crowd = 0.95,
            Outline = H("#1f2f38"), Olw = 0.9, Tree = [H("#4fbf4a"), H("#3aa83d"), H("#67cf55")], Trunk = H("#8a5a33"), Amb = 0.62, Dif = 0.55, Shadow = 0.22,
            Hoard = [H("#ffcc00"), H("#1e88e5"), H("#e53935"), H("#43a047"), H("#8e24aa"), H("#ff7043")], Car = [H("#e53935"), H("#1e88e5"), H("#fdd835"), H("#ffffff"), H("#43a047"), H("#fb8c00")],
            People = 1, Fanzone = true, Blimp = true, Flags = true,
        },
    };
}
