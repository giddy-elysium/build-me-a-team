using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;
using Microsoft.Data.Sqlite;

namespace Clubhouse.Tests;

/// <summary>M6a: the stadium model. Corners, second tiers, roofs and atmosphere.</summary>
public sealed class GroundTests
{
    static Stand Part(Club club, StandSide side) => club.Stands.Single(s => s.Side == side);

    /// <summary>A career club with money, a happy board and a bare ground: no roofs, single tiers, empty corners.</summary>
    static (World World, Clubhouse.Core.Simulation.GameSimulator Sim, Club Club) Bare()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        foreach (var s in club.Stands)
        {
            s.Roof = false;
            s.Tiers = 1;
            if (s.IsCorner) { s.Capacity = 0; s.Status = StandStatus.Empty; }
        }
        return (w, sim, club);
    }

    [Fact(DisplayName = "AC-80 Corners join stands: filling one adds its seats and lifts the atmosphere of both stands next to it")]
    public void AC80_corners_join_stands()
    {
        // Given an empty corner between the North and East stands
        var (w, sim, club) = Bare();
        var corner = Part(club, StandSide.NorthEast);
        Assert.False(corner.IsBuilt);
        int capacity = club.TotalOpenCapacity;
        double north = Stadium.Atmosphere(club, Part(club, StandSide.North)), east = Stadium.Atmosphere(club, Part(club, StandSide.East));
        double south = Stadium.Atmosphere(club, Part(club, StandSide.South));
        var (q, why) = Stadium.Plan(w, club.Id, StandSide.NorthEast, StadiumWork.Corner);
        Assert.Null(why);
        Assert.Equal((Part(club, StandSide.North).Capacity + Part(club, StandSide.East).Capacity) / 10 / 100 * 100, q!.Seats);
        Assert.Equal(0, q.ClosedSeats);   // the stands either side stay open

        // When the infill completes
        var r = Stadium.Build(w, club.Id, StandSide.NorthEast, StadiumWork.Corner);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(StandStatus.UnderConstruction, corner.Status);
        Assert.Equal(capacity, club.TotalOpenCapacity);
        sim.AdvanceTo(w.Projects.Single().End);

        // Then capacity rises by the project's seats
        Assert.True(corner.IsBuilt);
        Assert.Equal(capacity + q.Seats, club.TotalOpenCapacity);
        Assert.Contains(w.Career!.Inbox, i => i.Title == "North-East corner opens");
        // and the corner is part of both stands' atmosphere, and not of the stand opposite
        Assert.Equal(north + 0.1, Stadium.Atmosphere(club, Part(club, StandSide.North)), 6);
        Assert.Equal(east + 0.1, Stadium.Atmosphere(club, Part(club, StandSide.East)), 6);
        Assert.Equal(south, Stadium.Atmosphere(club, Part(club, StandSide.South)), 6);
        // and it can't be filled twice
        Assert.Contains("already filled in", Stadium.Plan(w, club.Id, StandSide.NorthEast, StadiumWork.Corner).Why, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "M6a A second tier closes half the stand, then adds 60% more seats; a stand has at most two tiers")]
    public void Second_tier()
    {
        var (w, sim, club) = Bare();
        var north = Part(club, StandSide.North);
        int seats = north.Capacity;
        var r = Stadium.Build(w, club.Id, StandSide.North, StadiumWork.Tier);
        Assert.True(r.Ok, r.Message);
        Assert.Contains("a second tier of", r.Message, StringComparison.Ordinal);
        Assert.Equal(seats / 2, north.ClosedSeats);
        var project = w.Projects.Single();
        Assert.Equal(StadiumWork.Tier, project.Work);
        Assert.Equal(270, project.End.DayNumber - project.Start.DayNumber);

        sim.AdvanceTo(project.End);
        Assert.Equal((2, seats + project.AddedSeats, 0), (north.Tiers, north.Capacity, north.ClosedSeats));
        Assert.Equal(Math.Clamp(seats * 6 / 10 / 100 * 100, 1_000, 20_000), project.AddedSeats);
        Assert.Contains("already has 2 tiers", Stadium.Plan(w, club.Id, StandSide.North, StadiumWork.Tier).Why, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "M6a A roof raises the atmosphere; a louder ground gives the home side more of the ball and draws bigger crowds")]
    public void Roof_and_atmosphere()
    {
        var (w, sim, club) = Bare();
        double quiet = Stadium.Atmosphere(club);
        Assert.Equal(0.35, quiet, 6);
        Assert.Equal(0.017, Stadium.HomeEdge(club), 6);

        var r = Stadium.Build(w, club.Id, StandSide.West, StadiumWork.Roof);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(0, Part(club, StandSide.West).ClosedSeats);
        sim.AdvanceTo(w.Projects.Single().End);
        Assert.True(Part(club, StandSide.West).Roof);
        Assert.Equal(0.6, Stadium.Atmosphere(club, Part(club, StandSide.West)), 6);
        Assert.Contains("already has a roof", Stadium.Plan(w, club.Id, StandSide.West, StadiumWork.Roof).Why, StringComparison.Ordinal);

        // Every part roofed, tiered and filled: the loudest ground
        foreach (var s in club.Stands)
        {
            s.Roof = true;
            if (!s.IsCorner) s.Tiers = 2;
            else { s.Capacity = 1_000; s.Status = StandStatus.Open; }
        }
        double loud = Stadium.Atmosphere(club);
        Assert.True(loud > 0.8, $"{loud}");
        Assert.True(Stadium.HomeEdge(club) > 0.026);
        Assert.True(Stadium.AttendanceFactor(club) > 1.06);
        Assert.Equal(0.97, 0.9 + 0.2 * quiet, 6);   // a bare ground puts a few people off
    }

    [Fact(DisplayName = "M6a Planning says why a project can't be built")]
    public void Plan_refusals()
    {
        var (w, _, club) = Bare();
        string Why(StandSide side, StadiumWork work) => Stadium.Plan(w, club.Id, side, work).Why ?? "";
        Assert.Equal("Only a corner can be filled in.", Why(StandSide.North, StadiumWork.Corner));
        Assert.Equal("Corners are a single tier.", Why(StandSide.NorthEast, StadiumWork.Tier));
        Assert.StartsWith("There is nothing in the North-East corner", Why(StandSide.NorthEast, StadiumWork.Roof), StringComparison.Ordinal);
        Assert.Equal("A corner is filled in, not expanded.", Why(StandSide.NorthEast, StadiumWork.Expand));
        Assert.Equal("A corner is filled in, not expanded.", Stadium.Expand(w, club.Id, StandSide.NorthEast, 1_000).Message);
        Assert.Equal("Say how many seats to add to expand a stand.", Stadium.Build(w, club.Id, StandSide.North, StadiumWork.Expand).Message);
        Assert.Null(Stadium.Plan(w, club.Id, StandSide.North, StadiumWork.Expand).Why);

        // A corner needs both stands next to it open, and a tier or roof needs its stand open
        Assert.True(Stadium.Expand(w, club.Id, StandSide.North, 1_000).Ok);
        Assert.StartsWith("Both stands next to the North-West corner", Why(StandSide.NorthWest, StadiumWork.Corner), StringComparison.Ordinal);
        Assert.Equal("The North Stand must be open to add a tier.", Why(StandSide.North, StadiumWork.Tier));
        Assert.Equal("The North Stand must be open to add a roof.", Why(StandSide.North, StadiumWork.Roof));
        Assert.Contains("already under way", Stadium.Build(w, club.Id, StandSide.South, StadiumWork.Roof).Message, StringComparison.Ordinal);

        // A corner being built can't be started again
        w.Projects.Clear();
        Part(club, StandSide.North).Status = StandStatus.Open;
        Part(club, StandSide.SouthWest).Status = StandStatus.UnderConstruction;
        Assert.Equal("The South-West corner is already being built.", Why(StandSide.SouthWest, StadiumWork.Corner));
    }

    [Fact(DisplayName = "M6a Above the manager's authority the board decides, and a refusal is recorded with its work")]
    public void Board_decides_big_projects()
    {
        var (w, _, club) = Bare();
        club.Board.Confidence = 20;
        club.Balance = 50_000_000;
        var q = Stadium.Plan(w, club.Id, StandSide.South, StadiumWork.Tier).Quote!;
        Assert.True(q.Cost > Stadium.Authority(w.Tier(club.Id)), $"{q.Cost}");
        var r = Stadium.Build(w, club.Id, StandSide.South, StadiumWork.Tier);
        Assert.False(r.Ok);
        Assert.Contains("confidence", r.Message, StringComparison.Ordinal);
        Assert.Equal((ProjectStatus.Rejected, StadiumWork.Tier), (w.Projects.Single().Status, w.Projects.Single().Work));
        club.Balance = 10;
        Assert.StartsWith("The project costs", Stadium.Build(w, club.Id, StandSide.West, StadiumWork.Roof).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "M6a Generated grounds have four sides and four corners; top-division grounds are roofed and filled in, lower ones barer")]
    public void Generated_grounds()
    {
        var w = WorldGenerator.Generate(77);
        foreach (var club in w.Clubs)
        {
            Assert.Equal(Stadium.Layout, club.Stands.Select(s => s.Side));
            Assert.All(club.Stands.Where(s => s.IsCorner && s.IsBuilt), s => Assert.True(s.Capacity >= 300));
            Assert.All(club.Stands.Where(s => s.IsCorner), s => Assert.Equal(1, s.Tiers));
        }
        var top = w.Clubs.Where(c => w.Tier(c.Id) == 1).ToList();
        var bottom = w.Clubs.Where(c => w.Tier(c.Id) == w.Competitions.Max(k => k.Tier)).ToList();
        Assert.All(top, c => Assert.All(c.Stands.Where(s => !s.IsCorner), s => Assert.True(s.Roof)));
        Assert.Contains(top, c => c.Stands.Any(s => s.IsCorner && s.IsBuilt));
        static int Corners(Club c) => c.Stands.Count(s => s.IsCorner && s.IsBuilt);
        Assert.True(top.Average(Corners) > bottom.Average(Corners));
        Assert.True(top.Average(Stadium.Atmosphere) > bottom.Average(Stadium.Atmosphere));
    }

    [Fact(DisplayName = "M6a Tiers, roofs, corners and the kind of work are saved; an older save gets single-tier stands and empty corners")]
    public void Saved_and_old_saves()
    {
        using var dir = new TempDir();
        var (w, _, club) = Bare();
        Part(club, StandSide.North).Tiers = 2;
        Part(club, StandSide.South).Roof = true;
        Assert.True(Stadium.Build(w, club.Id, StandSide.NorthEast, StadiumWork.Corner).Ok);
        SaveFile.Write(w, dir.File("new.db"), "test", new DateTime(2026, 12, 16, 0, 0, 0, DateTimeKind.Utc));
        var (loaded, _) = SaveFile.Read(dir.File("new.db"));
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        Assert.Null(WorldComparer.FirstDifference(w, loaded));
        Assert.Equal(StadiumWork.Corner, loaded.Projects.Single().Work);

        // A save from before M6a: four stands a club, no tiers, roofs or kinds of work
        using (var c = new SqliteConnection($"Data Source={dir.File("new.db")};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                DELETE FROM stand WHERE ord >= 4;
                ALTER TABLE stand DROP COLUMN tiers;
                ALTER TABLE stand DROP COLUMN roof;
                ALTER TABLE facility_project DROP COLUMN work;
                DROP TABLE infra_change;
                PRAGMA user_version = 1;
                """;
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
        var (old, _) = SaveFile.Read(dir.File("new.db"));
        var oldClub = old.Club(club.Id);
        Assert.Equal(Stadium.Layout, oldClub.Stands.Select(s => s.Side));
        Assert.All(oldClub.Stands, s => Assert.Equal((1, false), (s.Tiers, s.Roof)));
        Assert.All(oldClub.Stands.Where(s => s.IsCorner), s => Assert.Equal(StandStatus.Empty, s.Status));
        Assert.Equal(StadiumWork.Expand, old.Projects.Single().Work);
        Assert.All(old.Clubs, c => Assert.Equal(8, c.Stands.Length));
    }

    [Fact(DisplayName = "M6a Stadium page: the ground plan, picking a corner, and starting the work")]
    public async Task Stadium_page()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        var ne = Part(club, StandSide.NorthEast);
        (ne.Capacity, ne.Status, ne.Roof) = (0, StandStatus.Empty, false);
        Part(club, StandSide.North).Roof = false;

        var st = shell.Stadium;
        st.Refresh(shell.World);
        Assert.Equal(8, st.Stands.Count);
        Assert.Equal(4, st.Tiles.Count);
        Assert.Equal("Atmosphere", st.Tiles[3].Caption);
        Assert.NotNull(st.North);
        Assert.True(st.North!.IsSelected);
        Assert.Equal(["Expand the stand", "Add a second tier", "Put a roof on"], st.Works.Select(c => c.Name).Take(3));
        Assert.True(st.IsExpand);
        Assert.Contains("seats cost", st.Quote, StringComparison.Ordinal);

        // Pick the empty corner on the plan
        st.NorthEast!.Pick!.Execute(null);
        Assert.Equal((int)StandSide.NorthEast, st.Side!.Value);
        Assert.True(st.NorthEast!.IsSelected);
        Assert.False(st.NorthEast.IsBuilt);
        Assert.Equal("Nothing built", st.NorthEast.Features);
        Assert.Equal(["Fill in the corner"], st.Works.Select(c => c.Name));
        Assert.False(st.IsExpand);
        Assert.StartsWith("1", st.Quote.TrimStart(), StringComparison.Ordinal);
        Assert.Contains("seats in the corner costs", st.Quote, StringComparison.Ordinal);
        Assert.Contains("stays open", st.Quote, StringComparison.Ordinal);

        await st.StartCommand.ExecuteAsync(null);
        Assert.Equal("good", st.FeedbackKind);
        Assert.Contains("North-East corner", st.Feedback, StringComparison.Ordinal);
        Assert.Equal("Building", st.NorthEast!.Status);
        Assert.True(st.NorthEast.ShowStatus);
        Assert.Equal("Nothing more can be built on the North-East corner for now.", st.NoWork);
        Assert.False(st.CanBuild);
        Assert.Equal("North-East corner", st.Projects.Single().Stand);

        // A roof on the North Stand is quoted as keeping it open
        st.North!.Pick!.Execute(null);
        st.Work = st.Works.Single(c => c.Name == "Put a roof on");
        Assert.Contains("A roof costs", st.Quote, StringComparison.Ordinal);
        Assert.Equal("No roof", st.North!.Features);
    }

    [Fact(DisplayName = "M6a build-stand is journalled and replays")]
    public void Build_stand_command()
    {
        var (w, _, _) = Bare();
        var session = new GameSession(w);
        var r = session.Execute(new BuildStand(StandSide.SouthEast, StadiumWork.Corner));
        Assert.True(r.Ok, r.Message);
        Assert.Equal(StadiumWork.Corner, w.Projects.Single().Work);
        Assert.Equal("""{"date":"2027-01-31","command":{"cmd":"build-stand","side":"SouthEast","work":"Corner"}}""",
            new JournalEntry(new DateOnly(2027, 1, 31), new BuildStand(StandSide.SouthEast, StadiumWork.Corner)).ToJson());
    }
}
