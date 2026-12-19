using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Clubhouse.App;
using Clubhouse.Desktop.Iso;

namespace Clubhouse.Desktop.Tests;

/// <summary>Grounds 2.0 slice G3b: buildings drawn from their art by the kit, in every stage, phase, wear and look; and chunked caching.</summary>
public sealed class IsoPartsTests
{
    const int Size = 360;

    /// <summary>One building on its plot, on a patch of ground, in a look.</summary>
    sealed class SheetPainter(GroundLook look, double plotW, double plotD) : IsoPainter(look, Size, Size, FontFamily.Default, 0x7a1f3d, 0x8ecae6,
        new IsoView([-plotW / 2 - 2, -plotD / 2 - 2, plotW / 2 + 2, plotD / 2 + 2], 12, ZFit: 1, Lift: 0.5, Elev: 40, KMin: 0.35, KMax: 1.6, OlwMin: 0.45, OlwMax: 1.3))
    {
        public void Paint(DrawingContext ctx, BuildingLook b, double plotW, double plotD)
        {
            _ctx = ctx;
            _seed = 7;
            SkyGradient();
            Poly(Rect3(-40, -30, 40, 30), S.Ground.C());
            PlotMarking(-plotW / 2, -plotD / 2, plotW / 2, plotD / 2, stake: false);
            if (b.Built) DrawBuilding(b, -plotW / 2, -plotD / 2, plotW, plotD);
            Glows();
        }
    }

    static byte[] Draw(GroundLook look, BuildingLook b)
    {
        var (w, d) = ArtCatalogue.PlotSizes[ArtCatalogue.Current.Building(b.Facility)!.Plot];
        using var bitmap = new RenderTargetBitmap(new PixelSize(Size, Size), new Vector(96, 96));
        using (var ctx = bitmap.CreateDrawingContext()) new SheetPainter(look, w, d).Paint(ctx, b, w, d);
        using var png = new MemoryStream();
        bitmap.Save(png, new PngBitmapEncoderOptions());
        return png.ToArray();
    }

    [AvaloniaFact(DisplayName = "G3b Every building draws at every level, in each phase of its work and each state of wear, in all four looks; a new stage or a new detail changes the picture")]
    public void Every_building_draws()
    {
        var art = ArtCatalogue.Current;
        int drawn = 0;
        foreach (var look in Enum.GetValues<GroundLook>())
            foreach (var b in art.Buildings)
            {
                int top = b.Stages[^1].To;
                byte[]? before = null;
                for (int level = 1; level <= top; level++)
                {
                    var now = BuildingLook.Of(art, b.Facility, level)!;
                    var picture = Draw(look, now);
                    drawn++;
                    if (look == GroundLook.Tycoon) Snapshot($"building-{b.Facility}-{level}", picture);
                    // Each level that adds anything to the building changes the picture.
                    if (before is not null && now.Built && (now.Outline != BuildingLook.Of(art, b.Facility, level - 1)!.Outline
                                                            || now.Details.Count != BuildingLook.Of(art, b.Facility, level - 1)!.Details.Count))
                        Assert.False(before.AsSpan().SequenceEqual(picture), $"{b.Facility} looks the same at levels {level - 1} and {level} in the {look} look.");
                    before = picture;
                }
                foreach (var phase in new[] { 0.05, 0.25, 0.5, 0.8, 0.95 }) { Draw(look, BuildingLook.Of(art, b.Facility, top, progress: phase)!); drawn++; }
                foreach (var condition in new[] { 0.6, 0.3 }) { Draw(look, BuildingLook.Of(art, b.Facility, top, condition: condition)!); drawn++; }
            }
        Assert.True(drawn > 300);
        // Wear and work change the picture too.
        var gym = BuildingLook.Of(art, "gym", 6)!;
        Snapshot("building-gym-6-worn-out", Draw(GroundLook.Tycoon, BuildingLook.Of(art, "gym", 6, condition: 0.3)!));
        Snapshot("building-gym-6-frame", Draw(GroundLook.Tycoon, BuildingLook.Of(art, "gym", 6, progress: 0.5)!));
        Snapshot("building-gym-6-matchday", Draw(GroundLook.Matchday, gym));
        Snapshot("building-gym-6-miniature", Draw(GroundLook.Miniature, gym));
        Assert.False(Draw(GroundLook.Tycoon, gym).AsSpan().SequenceEqual(Draw(GroundLook.Tycoon, BuildingLook.Of(art, "gym", 6, condition: 0.3)!)));
        Assert.False(Draw(GroundLook.Tycoon, gym).AsSpan().SequenceEqual(Draw(GroundLook.Tycoon, BuildingLook.Of(art, "gym", 6, progress: 0.5)!)));
        // And the look changes everything.
        Assert.False(Draw(GroundLook.Tycoon, gym).AsSpan().SequenceEqual(Draw(GroundLook.Matchday, gym)));
    }

    /// <summary>A picture for reviewers: bin/.../snapshots/&lt;name&gt;.png.</summary>
    static void Snapshot(string name, byte[] png)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "snapshots");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), png);
    }

    static ChunkItem Item(string key, string version, double x, double y, double w = 40, double h = 40, double depth = 0)
        => new(key, version, new Rect(x, y, w, h), depth);

    [AvaloniaFact(DisplayName = "G3b The chunk cache paints only chunks in view, and repaints only the chunks a changed item covers")]
    public void Chunks_repaint_only_what_changed()
    {
        using var cache = new ChunkCache(100);
        using var target = new RenderTargetBitmap(new PixelSize(400, 400), new Vector(96, 96));
        var painted = new List<string>();
        void Paint(DrawingContext ctx, ChunkItem i) { painted.Add(i.Key); ctx.DrawRectangle(Brushes.Red, null, i.Bounds); }
        var items = new List<ChunkItem> { Item("a", "1", 10, 10), Item("b", "1", 210, 210), Item("c", "1", 90, 90, 30, 30, depth: 5), Item("far", "1", 900, 900) };
        using (var ctx = target.CreateDrawingContext()) cache.Render(ctx, new Rect(0, 0, 400, 400), 1, items, Paint);
        // a: chunk (0,0); b: (2,2); c straddles (0,0), (1,0), (0,1), (1,1); far is out of view.
        Assert.Equal(5, cache.Painted);
        Assert.DoesNotContain("far", painted);

        // Nothing changed: nothing is repainted.
        painted.Clear();
        using (var ctx = target.CreateDrawingContext()) cache.Render(ctx, new Rect(0, 0, 400, 400), 1, items, Paint);
        Assert.Equal(0, cache.Painted);
        Assert.Empty(painted);

        // b changes: only its chunk is repainted.
        items[1] = items[1] with { Version = "2" };
        using (var ctx = target.CreateDrawingContext()) cache.Render(ctx, new Rect(0, 0, 400, 400), 1, items, Paint);
        Assert.Equal(1, cache.Painted);
        Assert.Equal(["b"], painted);

        // c changes: the four chunks it covers are repainted, with a drawn under it in (0,0) in the painter's order.
        painted.Clear();
        items[2] = items[2] with { Version = "2" };
        using (var ctx = target.CreateDrawingContext()) cache.Render(ctx, new Rect(0, 0, 400, 400), 1, items, Paint);
        Assert.Equal(4, cache.Painted);
        Assert.Equal(["a", "c", "c", "c", "c"], painted);
    }

    [AvaloniaFact(DisplayName = "G4c AC-125 The training ground draws eight full-size pitches at level 10, one at level 1, and the all-weather pitch and indoor hall when the level has them")]
    public void Campus_pitches()
    {
        var w = Clubhouse.Core.Generation.WorldGenerator.Generate(1234);
        var club = w.Club(w.Competitions[1].Clubs[0]);
        club.TrainingGround = Clubhouse.Core.Clubs.TrainingGround.Founded;
        var pitches = club.Facilities.First(f => f.Key == "training-pitches");
        (int Pitches, int AllWeather, bool Indoor) Drawn(int level)
        {
            pitches.Level = level;
            club.Campus.Clear();
            Clubhouse.Core.Clubs.Campus.PlaceAll(w, club);
            var scene = CampusScene.Of(w, club.Id, Clubhouse.Core.Clubs.CampusKind.Senior);
            using var bitmap = new RenderTargetBitmap(new PixelSize(1000, 600), new Vector(96, 96));
            var painter = new Clubhouse.Desktop.Controls.CampusPainter(scene, GroundLook.Tycoon, 1000, 600, FontFamily.Default);
            using (var ctx = bitmap.CreateDrawingContext()) painter.Paint(ctx);
            using var png = new MemoryStream();
            bitmap.Save(png, new PngBitmapEncoderOptions());
            Snapshot($"campus-pitches-{level}", png.ToArray());
            return (painter.Pitches, painter.AllWeather, painter.Indoor);
        }
        Assert.Equal((8, 1, true), Drawn(10));
        Assert.Equal((1, 0, false), Drawn(1));
        Assert.Equal((4, 1, false), Drawn(7));
        Assert.Equal((6, 1, true), Drawn(9));
    }
}

