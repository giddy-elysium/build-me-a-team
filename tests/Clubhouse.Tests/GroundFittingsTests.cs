using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Sessions;
using Clubhouse.Core.Simulation;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 1e: floodlights, video screens and the ground's exterior.</summary>
public sealed class GroundFittingsTests
{
    /// <summary>A career club with money, a happy board, and no fittings or facilities.</summary>
    static (World World, GameSimulator Sim, Club Club) Bare()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        club.Ground = new();
        club.Facilities.Clear();
        return (w, sim, club);
    }

    [Fact(DisplayName = "1e Generated grounds: the top division has broadcast floodlights, screens and a fine exterior; the bottom has basic lights")]
    public void Generated_fittings()
    {
        var w = WorldGenerator.Generate(77);
        foreach (var club in w.Clubs)
        {
            var g = club.Ground;
            switch (w.Tier(club.Id))
            {
                case 1: Assert.Equal((2, 2, 2), (g.Floodlights, g.ScreenCount, g.Exterior)); break;
                case 2: Assert.Equal((2, 1, 1), (g.Floodlights, g.ScreenCount, g.Exterior)); Assert.True(g.HasScreen(StandSide.South)); break;
                case 3: Assert.Equal((1, 0, 1), (g.Floodlights, g.ScreenCount, g.Exterior)); break;
                default: Assert.Equal((1, 0, 0), (g.Floodlights, g.ScreenCount, g.Exterior)); break;
            }
        }
    }

    [Fact(DisplayName = "1e Floodlights and the exterior are work on the whole ground: quoted by level, with limits")]
    public void Ground_wide_quotes()
    {
        var (w, _, club) = Bare();
        long perSeat = Stadium.CostPerSeat(w.Tier(club.Id));
        Assert.True(Stadium.IsGroundWide(StadiumWork.Floodlights));
        Assert.True(Stadium.IsGroundWide(StadiumWork.Exterior));
        Assert.False(Stadium.IsGroundWide(StadiumWork.Screen));

        var lights = Stadium.Plan(w, club.Id, StandSide.North, StadiumWork.Floodlights).Quote!;
        Assert.Equal((StandSide.West, perSeat * 300, 60, 0), (lights.Stand, lights.Cost, lights.Days, lights.ClosedSeats));
        club.Ground.Floodlights = 1;
        lights = Stadium.Plan(w, club.Id, StandSide.West, StadiumWork.Floodlights).Quote!;
        Assert.Equal((perSeat * 1_200, 120), (lights.Cost, lights.Days));
        club.Ground.Floodlights = Stadium.MaxFloodlights;
        Assert.Equal("The floodlights are already of broadcast standard.", Stadium.Plan(w, club.Id, StandSide.West, StadiumWork.Floodlights).Why);

        int seats = club.Stands.Sum(s => s.Capacity);
        var outside = Stadium.Plan(w, club.Id, StandSide.West, StadiumWork.Exterior).Quote!;
        Assert.Equal((Math.Max(5_000, seats) * perSeat / 25, 120), (outside.Cost, outside.Days));
        club.Ground.Exterior = 2;
        Assert.Equal(Math.Max(5_000, seats) * perSeat * 3 / 25, Stadium.Plan(w, club.Id, StandSide.West, StadiumWork.Exterior).Quote!.Cost);
        club.Ground.Exterior = Stadium.MaxExterior;
        Assert.Equal("The exterior is already a landmark.", Stadium.Plan(w, club.Id, StandSide.West, StadiumWork.Exterior).Why);
    }

    [Fact(DisplayName = "1e A video screen goes on a built stand, one per stand and two at most")]
    public void Screen_limits()
    {
        var (w, _, club) = Bare();
        long perSeat = Stadium.CostPerSeat(w.Tier(club.Id));
        Assert.Equal((perSeat * 250, 45), (Stadium.Plan(w, club.Id, StandSide.North, StadiumWork.Screen).Quote!.Cost, Stadium.Plan(w, club.Id, StandSide.North, StadiumWork.Screen).Quote!.Days));
        Assert.Equal("Video screens go on the stands, not the corners.", Stadium.Plan(w, club.Id, StandSide.NorthEast, StadiumWork.Screen).Why);

        var east = club.Stands.Single(s => s.Side == StandSide.East);
        east.Sections.Clear();
        east.Status = StandStatus.Empty;
        Assert.Equal("There is nothing in the East Stand to mount a screen on.", Stadium.Plan(w, club.Id, StandSide.East, StadiumWork.Screen).Why);

        club.Ground.Screens = 1 << (int)StandSide.North;
        Assert.Equal("The North Stand already has a video screen.", Stadium.Plan(w, club.Id, StandSide.North, StadiumWork.Screen).Why);
        club.Ground.Screens |= 1 << (int)StandSide.South;
        Assert.Equal("The ground already has 2 video screens.", Stadium.Plan(w, club.Id, StandSide.West, StadiumWork.Screen).Why);
    }

    [Fact(DisplayName = "1e Finished fittings raise the ground's levels and leave the stands open; each is logged and announced")]
    public void Completion()
    {
        var (w, sim, club) = Bare();
        var west = club.Stands.Single(s => s.Side == StandSide.West);
        int before = west.Capacity;

        var r = Stadium.Build(w, club.Id, StandSide.North, StadiumWork.Floodlights);
        Assert.True(r.Ok, r.Message);
        Assert.Contains("the ground", r.Message, StringComparison.Ordinal);
        Assert.Equal(StandStatus.Open, west.Status);
        sim.AdvanceTo(w.Projects[^1].End);
        Assert.Equal(1, club.Ground.Floodlights);
        Assert.Equal((StandStatus.Open, before), (west.Status, west.Capacity));
        Assert.Equal(InfraChangeKind.Floodlights, w.InfraChanges[^1].Kind);
        Assert.Contains(w.Career!.Inbox, m => m.Title == "Floodlights finished");

        Assert.True(Stadium.Build(w, club.Id, StandSide.South, StadiumWork.Screen).Ok);
        Assert.Equal(StandStatus.Open, club.Stands.Single(s => s.Side == StandSide.South).Status);
        sim.AdvanceTo(w.Projects[^1].End);
        Assert.True(club.Ground.HasScreen(StandSide.South));
        Assert.Equal((1, StandSide.South), (club.Ground.ScreenCount, w.InfraChanges[^1].Stand));
        Assert.Equal(InfraChangeKind.Screen, w.InfraChanges[^1].Kind);

        Assert.True(Stadium.Build(w, club.Id, StandSide.West, StadiumWork.Exterior).Ok);
        sim.AdvanceTo(w.Projects[^1].End);
        Assert.Equal(1, club.Ground.Exterior);
        Assert.Equal(InfraChangeKind.Exterior, w.InfraChanges[^1].Kind);
        // other clubs may be building by now; the career club's fittings are all done
        Assert.All(w.Projects.Where(p => p.Club == club.Id && p.Work != StadiumWork.Facility), p => Assert.Equal(ProjectStatus.Complete, p.Status));
    }

    [Fact(DisplayName = "1e Fittings lift commercial income, crowds and atmosphere, and cost upkeep")]
    public void Effects()
    {
        var (w, _, club) = Bare();
        int seats = club.Stands.Sum(s => s.Capacity);
        double atmosphere = Stadium.Atmosphere(club);
        double attendance = Stadium.AttendanceFactor(club);
        long upkeep = Stadium.MonthlyUpkeep(club);
        Assert.Equal(1.0, Stadium.CommercialFactor(club), 6);
        Assert.Equal(0, Stadium.FittingsValue(w, club));

        club.Ground.Floodlights = 1;
        Assert.Equal(1.02, Stadium.CommercialFactor(club), 6);
        club.Ground.Floodlights = 2;
        club.Ground.Screens = (1 << (int)StandSide.North) | (1 << (int)StandSide.South);
        club.Ground.Exterior = 3;
        Assert.Equal(1.10, Stadium.CommercialFactor(club), 6);
        Assert.Equal(Math.Min(1, atmosphere + 0.04), Stadium.Atmosphere(club), 6);
        Assert.True(Stadium.AttendanceFactor(club) > attendance * 1.04);
        Assert.Equal(upkeep + 2 * 1_500 + 2 * 1_000 + seats * 3L / 10, Stadium.MonthlyUpkeep(club));
        Assert.True(Stadium.FittingsValue(w, club) > 0);
    }

    [Fact(DisplayName = "1e Fittings are saved; older saves get floodlights (broadcast standard in the top division) and nothing else")]
    public void Saved_and_migrated()
    {
        using var dir = new TempDir();
        var (w, _, club) = Bare();
        club.Ground.Floodlights = 2;
        club.Ground.Screens = 1 << (int)StandSide.East;
        club.Ground.Exterior = 1;
        SaveFile.Write(w, dir.File("s.db"), "test", new DateTime(2026, 12, 16, 0, 0, 0, DateTimeKind.Utc));
        var (loaded, _) = SaveFile.Read(dir.File("s.db"));
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        Assert.Null(WorldComparer.FirstDifference(w, loaded));
        Assert.True(loaded.Club(club.Id).Ground.HasScreen(StandSide.East));

        club.Ground.Exterior = 2;
        Assert.NotEqual(loaded.ComputeHash(), w.ComputeHash());

        foreach (var file in new[] { "v1-s3c.db", "v1-m6a.db", "v2-infra-1a.db" })
        {
            string path = dir.File(file);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "golden", file), path);
            var (old, _) = SaveFile.Read(path);
            Assert.All(old.Clubs, c => Assert.Equal((old.Tier(c.Id) == 1 ? 2 : 1, 0, 0), (c.Ground.Floodlights, c.Ground.Screens, c.Ground.Exterior)));
        }
    }

    [Fact(DisplayName = "1e build-stand carries the fitting in the journal")]
    public void Journal()
    {
        var (w, _, _) = Bare();
        var session = new GameSession(w);
        Assert.True(session.Execute(new BuildStand(StandSide.West, StadiumWork.Floodlights)).Ok);
        Assert.Equal(StadiumWork.Floodlights, w.Projects.Single().Work);
        Assert.Equal("""{"date":"2027-01-31","command":{"cmd":"build-stand","side":"South","work":"Screen"}}""",
            new JournalEntry(new DateOnly(2027, 1, 31), new BuildStand(StandSide.South, StadiumWork.Screen)).ToJson());
    }

    [Fact(DisplayName = "1e Stadium page: the whole ground offers floodlights and the exterior; a stand offers a video screen")]
    public async Task Stadium_page()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, game) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var sent = new List<GameCommand>();
        game.Session.CommandRecorded += e => sent.Add(e.Command);
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        club.Ground = new();

        var st = shell.Stadium;
        st.Refresh(shell.World);
        Assert.Equal("Whole ground", st.Sides[^1].Name);
        Assert.Contains("Add a video screen", st.Works.Select(c => c.Name));
        Assert.DoesNotContain("Put up floodlights", st.Works.Select(c => c.Name));

        st.Side = st.Sides[^1];
        Assert.Equal(["Put up floodlights", "Rebuild the exterior"], st.Works.Select(c => c.Name));
        Assert.All(st.Stands, s => Assert.False(s.IsSelected));
        Assert.StartsWith("A new set of floodlights costs", st.Quote, StringComparison.Ordinal);
        Assert.Contains("Matches go on as normal.", st.Quote, StringComparison.Ordinal);

        await st.StartCommand.ExecuteAsync(null);
        Assert.Equal("good", st.FeedbackKind);
        Assert.Contains(sent, c => c is BuildStand { Work: StadiumWork.Floodlights, Side: StandSide.West });
        Assert.Equal(("The ground", "Floodlights"), (st.Projects.Single().Stand, st.Projects.Single().Seats));
        Assert.StartsWith("Work on a new set of floodlights finishes", st.Busy, StringComparison.Ordinal);
    }
}
