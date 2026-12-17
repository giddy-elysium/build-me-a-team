using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 1d: the drawn ground plan, with proposed and running work, and a preview before building.</summary>
public sealed class GroundDrawingTests
{
    static (World World, Club Club) Ground()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        return (w, club);
    }

    [Fact(DisplayName = "1d The plan draws every part of the ground as bands of seating, lower tier first, nothing proposed")]
    public void Now()
    {
        var (_, club) = Ground();
        var d = GroundDrawing.Of(club, (int)StandSide.North);
        Assert.Equal(Stadium.Layout.Select(s => (int)s), d.Parts.Select(p => p.Side));
        foreach (var part in d.Parts)
        {
            var stand = club.Stands.Single(s => (int)s.Side == part.Side);
            Assert.Equal(stand.Capacity, part.Capacity);
            Assert.Equal(stand.Roof, part.Roof);
            Assert.DoesNotContain(part.Bands, b => b.Proposed);
            Assert.Equal(part.Bands.Select(b => b.Tier).Order(), part.Bands.Select(b => b.Tier));
            Assert.Equal(club.Ground.HasScreen((StandSide)part.Side), part.Screen);
        }
        Assert.True(d.Parts.Single(p => p.Side == (int)StandSide.North).IsSelected);
        Assert.False(d.WholeGroundSelected);
        Assert.Equal((club.Ground.Floodlights, club.Ground.Exterior, club.KitPrimary), (d.Floodlights, d.Exterior, d.KitPrimary));
        Assert.False(d.ProposedFloodlights || d.ProposedExterior);
        Assert.True(GroundDrawing.Of(club, StadiumViewModel.WholeGround).WholeGroundSelected);
    }

    [Fact(DisplayName = "1d Proposed work is drawn as the ground will be, with what it adds marked; the world is untouched")]
    public void Proposed()
    {
        var (w, club) = Ground();
        club.Ground = new();
        var west = club.Stands.Single(s => s.Side == StandSide.West);
        west.Roof = false;
        var ne = club.Stands.Single(s => s.Side == StandSide.NorthEast);
        ne.Sections.Clear();
        ne.Status = StandStatus.Empty;
        ulong hash = w.ComputeHash();

        var boxes = GroundDrawing.Of(club, (int)StandSide.West, (StadiumWork.Expand, StandSide.West, 200, "boxes")).Parts.Single(p => p.Side == (int)StandSide.West);
        Assert.Equal(west.Capacity + 200, boxes.Capacity);
        Assert.Equal(200, boxes.Bands.Where(b => b.Proposed).Sum(b => b.Seats));
        Assert.All(boxes.Bands.Where(b => b.Proposed), b => Assert.Equal("boxes", b.Kind));

        Assert.True(GroundDrawing.Of(club, 0, (StadiumWork.Roof, StandSide.West, 0, "seated")).Parts.Single(p => p.Side == (int)StandSide.West).ProposedRoof);
        Assert.True(GroundDrawing.Of(club, 0, (StadiumWork.Screen, StandSide.South, 0, "seated")).Parts.Single(p => p.Side == (int)StandSide.South).ProposedScreen);
        Assert.True(GroundDrawing.Of(club, 0, (StadiumWork.Floodlights, StandSide.West, 0, "seated")).ProposedFloodlights);
        Assert.True(GroundDrawing.Of(club, 0, (StadiumWork.Exterior, StandSide.West, 0, "seated")).ProposedExterior);

        Assert.False(GroundDrawing.Of(club, 0).Parts.Single(p => p.Side == (int)StandSide.NorthEast).IsBuilt);
        var corner = GroundDrawing.Of(club, 0, (StadiumWork.Corner, StandSide.NorthEast, 1_500, "seated")).Parts.Single(p => p.Side == (int)StandSide.NorthEast);
        Assert.True(corner.IsBuilt);
        Assert.All(corner.Bands, b => Assert.True(b.Proposed));
        Assert.Equal(1_500, corner.Capacity);

        Assert.Equal(hash, w.ComputeHash());
    }

    [Fact(DisplayName = "1d The preview gives capacity and atmosphere before and after the work")]
    public void Preview()
    {
        var (w, club) = Ground();
        ulong hash = w.ComputeHash();
        var q = Stadium.Price(w, club.Id, StandSide.North, 2_000, "terrace");
        var p = Stadium.PreviewOf(club, q);
        Assert.Equal(club.TotalOpenCapacity, p.Capacity);
        Assert.Equal(p.Capacity + 2_000, p.CapacityAfter);
        Assert.Equal(Stadium.Atmosphere(club), p.Atmosphere, 6);
        Assert.True(p.AtmosphereAfter >= p.Atmosphere);   // terraces are louder than seats
        Assert.Equal(hash, w.ComputeHash());
    }

    [Fact(DisplayName = "1d Stadium page: the plan picks parts, and shows the ground now, with the quoted work, and with the work under way")]
    public async Task Stadium_page()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;

        var st = shell.Stadium;
        st.Refresh(shell.World);
        Assert.Equal(["Now", "Proposed", "Building"], st.SubTabs);
        Assert.NotNull(st.Drawing);
        Assert.Equal(8, st.Drawing!.Parts.Count);
        Assert.StartsWith("Capacity ", st.Preview, StringComparison.Ordinal);
        Assert.StartsWith("Click a stand", st.DrawingNote, StringComparison.Ordinal);

        // Click the South Stand, then the pitch
        st.Drawing.Pick!((int)StandSide.South);
        Assert.Equal((int)StandSide.South, st.Side!.Value);
        Assert.True(st.Drawing.Parts.Single(p => p.Side == (int)StandSide.South).IsSelected);
        st.Drawing.Pick!(StadiumViewModel.WholeGround);
        Assert.Equal("Whole ground", st.Side!.Name);
        Assert.True(st.Drawing.WholeGroundSelected);

        // Proposed: an expansion of the North Stand
        st.Side = st.Sides[0];
        st.Work = st.Works.Single(c => c.Name == "Expand the stand");
        st.Seats = 1_000;
        st.SelectedSubTab = 1;
        Assert.StartsWith("Proposed: 1,000 more seats", st.DrawingNote, StringComparison.Ordinal);
        Assert.Equal(1_000, st.Drawing.Parts.Single(p => p.Side == (int)StandSide.North).Bands.Where(b => b.Proposed).Sum(b => b.Seats));

        // Building: nothing yet, then the work under way
        st.SelectedSubTab = 2;
        Assert.Equal("Nothing is being built.", st.DrawingNote);
        await st.StartCommand.ExecuteAsync(null);
        Assert.Equal("good", st.FeedbackKind);
        st.Refresh(shell.World);
        Assert.StartsWith("Under way: 1,000 more seats", st.DrawingNote, StringComparison.Ordinal);
        var north = st.Drawing.Parts.Single(p => p.Side == (int)StandSide.North);
        Assert.Equal("open", north.State);
        Assert.Equal(1_000, north.Bands.Where(b => b.Proposed).Sum(b => b.Seats));
        st.SelectedSubTab = 0;
        Assert.Equal("building", st.Drawing.Parts.Single(p => p.Side == (int)StandSide.North).State);
    }
}
