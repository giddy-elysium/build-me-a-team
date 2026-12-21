using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Clubhouse.App;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Desktop.Controls;
using Clubhouse.Desktop.Tests.Reference;

namespace Clubhouse.Desktop.Tests;

/// <summary>Grounds 2.0 slice G3a: the stadium painter is built on the shared illustration kit, and draws exactly what it drew before.</summary>
public sealed class IsoKitTests
{
    const double Width = 900, Height = 560;

    static FontFamily Display
        => Application.Current?.TryFindResource("FontFamily.display", out var f) == true && f is FontFamily family ? family : FontFamily.Default;

    /// <summary>Grounds of every kind: each division's (town and fields), work proposed, a stand being rebuilt, every facility at its top level, none.</summary>
    static IEnumerable<(string Name, GroundScene Scene)> Scenes()
    {
        var world = WorldGenerator.Generate(20261219);
        for (int tier = 0; tier < world.Competitions.Count; tier++)
        {
            var club = world.Club(world.Competitions[tier].Clubs[tier % world.Competitions[tier].Clubs.Count]);
            yield return ($"tier {tier + 1}", GroundScene.Of(GroundDrawing.Of(club, (int)StandSide.North)));
        }
        var first = world.Club(world.Competitions[0].Clubs[0]);
        yield return ("work proposed", GroundScene.Of(GroundDrawing.Of(first, StadiumViewModel.WholeGround, (StadiumWork.Roof, StandSide.South, 0, "seated"))));
        var building = world.Club(world.Competitions[2].Clubs[1]);
        building.Stands.First(s => s.Side == StandSide.East && s.IsBuilt).Status = StandStatus.UnderConstruction;
        yield return ("stand being rebuilt", GroundScene.Of(GroundDrawing.Of(building, (int)StandSide.East)));
        var top = world.Club(world.Competitions[1].Clubs[2]);
        top.Facilities = [.. Catalogue.Current.Facilities.Select(f => new Facility { Key = f.Key, Level = f.MaxLevel, Condition = 1 })];
        yield return ("every facility at the top", GroundScene.Of(GroundDrawing.Of(top, -1)));
        var bare = world.Club(world.Competitions[^1].Clubs[3]);
        bare.Facilities = [];
        yield return ("no facilities", GroundScene.Of(GroundDrawing.Of(bare, -1)));
    }

    static byte[] Png(Action<DrawingContext> paint)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)Width, (int)Height), new Vector(96, 96));
        using (var ctx = bitmap.CreateDrawingContext())
        using (ctx.PushClip(new Rect(0, 0, Width, Height)))
            paint(ctx);
        using var png = new MemoryStream();
        bitmap.Save(png, new PngBitmapEncoderOptions());
        return png.ToArray();
    }

    [AvaloniaFact(DisplayName = "G3a AC-124 Given the same ground and look, the stadium drawn through the kit matches the current painter pixel for pixel")]
    public void Stadium_matches_the_painter_before_the_kit()
    {
        int compared = 0;
        foreach (var (name, scene) in Scenes())
            foreach (var look in Enum.GetValues<GroundLook>())
            {
                var kit = new StadiumPainter(scene, look, Width, Height, Display);
                var before = new ReferenceStadiumPainter(scene, look, Width, Height, Display);
                var drawn = Png(kit.Paint);
                var expected = Png(before.Paint);
                Assert.True(expected.AsSpan().SequenceEqual(drawn), $"{name} in the {look} look drew differently through the kit.");
                // What it records for clicks and pins is the same too.
                Assert.Equal(before.Regions.Count, kit.Regions.Count);
                for (int i = 0; i < kit.Regions.Count; i++)
                {
                    Assert.Equal(before.Regions[i].Side, kit.Regions[i].Side);
                    Assert.Equal(before.Regions[i].Outline, kit.Regions[i].Outline);
                }
                Assert.Equal(before.PitchOutline, kit.PitchOutline);
                Assert.Equal(before.Marks.OrderBy(m => m.Key), kit.Marks.OrderBy(m => m.Key));
                compared++;
            }
        Assert.True(compared >= 28, $"Only {compared} pictures were compared.");
    }
}
