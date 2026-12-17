using Clubhouse.App;
using Clubhouse.Core.Domain;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>The ground as the drawn view builds it: rows, tiers, roofs and work worked out from the game's ground.</summary>
public sealed class GroundSceneTests
{
    static (World World, Club Club) Ground()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        return (w, club);
    }

    static ScenePart Part(GroundScene scene, StandSide side) => scene.Parts.Single(p => p.Side == (int)side);

    [Fact(DisplayName = "Ground view: every part of the ground becomes rows by tier, with its roof, screen and colours")]
    public void Every_part()
    {
        var (_, club) = Ground();
        var scene = GroundScene.Of(GroundDrawing.Of(club, (int)StandSide.North));
        Assert.Equal(8, scene.Parts.Count);
        foreach (var stand in club.Stands)
        {
            var part = Part(scene, stand.Side);
            Assert.Equal(stand.Capacity, part.Capacity);
            Assert.Equal(stand.Roof, part.Roof);
            Assert.Equal(stand.Capacity > 0 && stand.IsBuilt, part.IsBuilt);
            Assert.Equal(stand.Sections.Where(x => x.Seats > 0).Select(x => x.Tier).Distinct().Count(), part.Tiers.Count);
            Assert.All(part.Tiers, t => Assert.InRange(t.AllRows, 3, GroundScene.MaxRows));
            Assert.All(part.Tiers, t => Assert.Equal(0, t.ProposedRows));
            Assert.InRange(part.Span, 0.35, 1);
        }
        Assert.True(Part(scene, StandSide.North).Selected);
        Assert.Equal((club.KitPrimary, club.KitSecondary), (scene.KitPrimary, scene.KitSecondary));
        Assert.Equal(club.ShortName.ToUpperInvariant(), scene.TownName);
        Assert.Equal(club.Name, scene.ClubName);
        Assert.True(scene.Parts.Count(p => p.Letters) <= 1);   // only the main stand spells the town's name
    }

    [Fact(DisplayName = "Ground view: more seats mean more rows, a small stand covers only the middle of its side")]
    public void Rows_and_span()
    {
        Assert.Equal(0, GroundScene.Rows(0, 220));
        Assert.Equal(3, GroundScene.Rows(100, 220));
        Assert.Equal(10, GroundScene.Rows(2_200, 220));
        Assert.Equal(GroundScene.MaxRows, GroundScene.Rows(100_000, 220));

        var (_, club) = Ground();
        var south = club.Stands.Single(s => s.Side == StandSide.South);
        south.Sections = [new StandSection { Kind = "terrace", Tier = 1, Seats = 300 }];
        var part = Part(GroundScene.Of(GroundDrawing.Of(club, 0)), StandSide.South);
        Assert.True(part.Tiers[0].Terrace);
        Assert.Equal(0.35, part.Span);
    }

    [Fact(DisplayName = "Ground view: proposed seats, a new tier, boxes, a roof and a new corner show as work, and the world is untouched")]
    public void Work()
    {
        var (w, club) = Ground();
        var west = club.Stands.Single(s => s.Side == StandSide.West);
        west.Roof = false;
        west.Sections = [new StandSection { Kind = "seated", Tier = 1, Seats = 1_000 }];
        var south = club.Stands.Single(s => s.Side == StandSide.South);
        south.Sections = [new StandSection { Kind = "seated", Tier = 1, Seats = 5_000 }];
        var ne = club.Stands.Single(s => s.Side == StandSide.NorthEast);
        ne.Sections.Clear();
        ne.Status = StandStatus.Empty;
        club.Ground.Floodlights = 1;    // a second-division ground already has the best, so there would be nothing to propose
        ulong hash = w.ComputeHash();

        var more = Part(GroundScene.Of(GroundDrawing.Of(club, 0, (StadiumWork.Expand, StandSide.West, 3_000, "seated"))), StandSide.West);
        Assert.True(more.HasWork);
        Assert.True(more.Tiers.Sum(t => t.ProposedRows) > 0);

        var boxes = Part(GroundScene.Of(GroundDrawing.Of(club, 0, (StadiumWork.Expand, StandSide.West, 200, "boxes"))), StandSide.West);
        Assert.Contains(boxes.Tiers, t => t.Boxes);

        var roof = Part(GroundScene.Of(GroundDrawing.Of(club, 0, (StadiumWork.Roof, StandSide.West, 0, "seated"))), StandSide.West);
        Assert.True(roof.ProposedRoof && !roof.Roof && roof.HasWork);

        Assert.False(Part(GroundScene.Of(GroundDrawing.Of(club, 0)), StandSide.NorthEast).IsBuilt);
        var corner = Part(GroundScene.Of(GroundDrawing.Of(club, 0, (StadiumWork.Corner, StandSide.NorthEast, 1_500, "seated"))), StandSide.NorthEast);
        Assert.True(corner.IsBuilt && corner.AllProposed);

        var two = Part(GroundScene.Of(GroundDrawing.Of(club, 0, (StadiumWork.Tier, StandSide.South, 4_000, "seated"))), StandSide.South);
        Assert.Equal(2, two.Tiers.Count);
        Assert.Equal(0, two.Tiers[1].Rows);
        Assert.True(two.Tiers[1].ProposedRows > 0);

        var lights = GroundScene.Of(GroundDrawing.Of(club, StadiumViewModel.WholeGround, (StadiumWork.Floodlights, StandSide.West, 0, "seated")));
        Assert.True(lights.ProposedFloodlights && lights.WholeGroundSelected);

        Assert.Equal(hash, w.ComputeHash());
    }

    [Fact(DisplayName = "Ground view: a ground of one small stand stands in fields; a full ground has a town round it")]
    public void Town_or_fields()
    {
        var (_, club) = Ground();
        Assert.True(GroundScene.Of(GroundDrawing.Of(club, 0)).InTown);
        foreach (var s in club.Stands.Where(s => s.Side != StandSide.North)) { s.Sections.Clear(); s.Status = s.IsCorner ? StandStatus.Empty : StandStatus.Open; }
        club.Stands.Single(s => s.Side == StandSide.North).Sections = [new StandSection { Kind = "seated", Tier = 1, Seats = 600 }];
        var scene = GroundScene.Of(GroundDrawing.Of(club, 0));
        Assert.False(scene.InTown);
        Assert.False(Part(scene, StandSide.South).IsBuilt);
    }

    [Fact(DisplayName = "Ground view: the look can be read back from its saved name, and the Stadium page switches it for every career")]
    public async Task Looks()
    {
        Assert.Equal(GroundLook.Matchday, GroundLooks.Parse(" matchday\n"));
        Assert.Null(GroundLooks.Parse("Neon"));
        Assert.Null(GroundLooks.Parse("42"));
        Assert.Null(GroundLooks.Parse(null));
        Assert.Equal(Enum.GetValues<GroundLook>().Length, GroundLooks.All.Count);

        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var before = GroundLooks.Current;
        GroundLook? saved = null;
        void Save(GroundLook look) => saved = look;
        GroundLooks.Changed += Save;
        try
        {
            var page = shell.Stadium;
            page.LookChoice = page.Looks.Single(c => c.Value == (int)GroundLook.Heritage);
            Assert.Equal(GroundLook.Heritage, page.Look);
            Assert.Equal(GroundLook.Heritage, GroundLooks.Current);
            Assert.Equal(GroundLook.Heritage, saved);
            Assert.Equal(GroundLook.Heritage, new StadiumViewModel(shell).Look);
        }
        finally
        {
            GroundLooks.Changed -= Save;
            GroundLooks.Current = before;
        }
    }
}
