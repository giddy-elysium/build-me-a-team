using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Sessions;
using Clubhouse.Core.Simulation;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 1b: stands made of sections of different kinds of seating.</summary>
public sealed class StandSectionTests
{
    static Stand Part(Club club, StandSide side) => club.Stands.Single(s => s.Side == side);

    /// <summary>A career club with money and a happy board, every stand one seated section, and no fittings.</summary>
    static (World World, GameSimulator Sim, Club Club) AllSeated()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        club.Ground = new();
        foreach (var s in club.Stands)
        {
            int seats = s.Capacity;
            s.Sections.Clear();
            s.Add("seated", 1, seats);
        }
        return (w, sim, club);
    }

    [Fact(DisplayName = "1b Capacity is the sum of a stand's sections, and tiers come from them")]
    public void Capacity_from_sections()
    {
        var s = new Stand { Side = StandSide.North };
        Assert.Equal((0, 1), (s.Capacity, s.Tiers));
        s.Add("terrace", 1, 3_000);
        s.Add("seated", 1, 2_000);
        s.Add("terrace", 1, 500);
        s.Add("seated", 2, 4_000);
        s.Add("boxes", 1, 0);
        Assert.Equal(3, s.Sections.Count);
        Assert.Equal((9_500, 2, 3_500), (s.Capacity, s.Tiers, s.SeatsOf("terrace")));
        s.ClosedSeats = 1_000;
        Assert.Equal(8_500, s.OpenCapacity);
    }

    [Fact(DisplayName = "1b Generated grounds: lower-division ends are terraced, the top division's main stand has premium seats and boxes, and every stand has accessible seating")]
    public void Generated_sections()
    {
        var w = WorldGenerator.Generate(77);
        int bottomTier = w.Competitions.Max(c => c.Tier);
        foreach (var club in w.Clubs)
        {
            int tier = w.Tier(club.Id);
            foreach (var s in club.Stands.Where(s => s.IsBuilt))
            {
                Assert.All(s.Sections, x => Assert.True(x.Seats > 0));
                Assert.All(s.Sections, x => Assert.Equal(x.Kind, Catalogue.Current.Section(x.Kind).Key));
                if (!s.IsCorner) Assert.True(s.SeatsOf("accessible") > 0, $"{club.Name} {s.Name}");
            }
            var west = Part(club, StandSide.West);
            Assert.True(west.SeatsOf("premium") > 0);
            if (tier == 1) Assert.True(west.SeatsOf("boxes") > 0);
            if (tier == bottomTier && bottomTier >= 3) Assert.True(Part(club, StandSide.North).SeatsOf("terrace") > 0);
            if (tier <= 2) Assert.Equal(0, club.Stands.Sum(s => s.SeatsOf("terrace")));
            Assert.All(club.Stands.Where(s => s.Tiers == 2), s => Assert.Contains(s.Sections, x => x.Tier == 2));
        }
    }

    [Fact(DisplayName = "1b An all-seated ground takes what it always did: the crowd times the ticket price")]
    public void Gate_all_seated()
    {
        var (w, _, club) = AllSeated();
        var comp = w.Competition(club.Competition);
        club.Reputation = 10_000;   // demand far above capacity
        var gate = Economics.Gate(club, comp, 1.0);
        Assert.Equal(club.TotalOpenCapacity, gate.Attendance);
        Assert.Equal(gate.Attendance * comp.Economics.TicketPrice, gate.Receipts);
        Assert.Equal(0, gate.Corporate);
        club.Reputation = 0;   // demand below capacity
        var small = Economics.Gate(club, comp, 1.0);
        Assert.True(small.Attendance < club.TotalOpenCapacity);
        Assert.Equal(small.Attendance * comp.Economics.TicketPrice, small.Receipts);
    }

    [Fact(DisplayName = "1b Each kind of seat pays its own price; boxes beyond the corporate market stay empty")]
    public void Gate_by_kind()
    {
        var (w, _, club) = AllSeated();
        var comp = w.Competition(club.Competition);
        club.Reputation = 10_000;
        long price = comp.Economics.TicketPrice;
        var seated = Economics.Gate(club, comp, 1.0);

        // Terraces sell the same crowd for less
        var north = Part(club, StandSide.North);
        int n = north.Capacity;
        north.Sections.Clear();
        north.Add("terrace", 1, n);
        var terraced = Economics.Gate(club, comp, 1.0);
        Assert.Equal(seated.Attendance, terraced.Attendance);
        Assert.Equal(seated.Receipts - (long)Math.Round(n * price * 0.2), terraced.Receipts);

        // A few boxes sell out and pay ten times a seat
        north.Sections.Clear();
        north.Add("seated", 1, n - 200);
        north.Add("boxes", 1, 200);
        var boxes = Economics.Gate(club, comp, 1.0);
        Assert.Equal(200, boxes.Corporate);
        Assert.Equal(seated.Receipts + 200 * price * 9, boxes.Receipts);

        // A whole stand of boxes: only the corporate market buys them, the rest of the stand is empty
        north.Sections.Clear();
        north.Add("boxes", 1, n);
        var stand = Economics.Gate(club, comp, 1.0);
        Assert.True(stand.Corporate < n / 2, $"{stand.Corporate} of {n}");
        Assert.True(stand.Attendance < seated.Attendance);
    }

    [Fact(DisplayName = "1b Closed seats sell nothing, whatever their kind")]
    public void Gate_closed()
    {
        var (w, _, club) = AllSeated();
        var comp = w.Competition(club.Competition);
        club.Reputation = 10_000;
        var west = Part(club, StandSide.West);
        int seats = west.Capacity;
        west.Sections.Clear();
        west.Add("seated", 1, seats - 100);
        west.Add("boxes", 1, 100);
        var open = Economics.Gate(club, comp, 1.0);
        west.Status = StandStatus.Closed;
        var closed = Economics.Gate(club, comp, 1.0);
        Assert.Equal(0, closed.Corporate);
        Assert.Equal(open.Attendance - seats, closed.Attendance);
    }

    [Fact(DisplayName = "1b An expansion adds the chosen kind of seating to the stand's top tier, at that kind's price")]
    public void Expand_by_kind()
    {
        var (w, sim, club) = AllSeated();
        long perSeat = Stadium.CostPerSeat(w.Tier(club.Id));
        Assert.Equal(2_000 * perSeat / 2, Stadium.Price(w, club.Id, StandSide.North, 2_000, "terrace").Cost);
        Assert.Equal(100 * perSeat * 6, Stadium.Price(w, club.Id, StandSide.North, 100, "boxes").Cost);
        Assert.Equal((50, 2_000), Stadium.ExpansionLimits("boxes"));
        Assert.Equal((500, 20_000), Stadium.ExpansionLimits("terrace"));
        Assert.Equal("An expansion of executive boxes adds between 50 and 2,000 seats.", Stadium.Expand(w, club.Id, StandSide.West, 3_000, "boxes").Message);
        Assert.Equal("There is no kind of seating called 'moat'.", Stadium.Expand(w, club.Id, StandSide.West, 1_000, "moat").Message);

        var west = Part(club, StandSide.West);
        west.Add("seated", 2, 2_000);
        var r = Stadium.Expand(w, club.Id, StandSide.West, 120, "boxes");
        Assert.True(r.Ok, r.Message);
        Assert.Contains("120 more seats (executive boxes)", r.Message, StringComparison.Ordinal);
        Assert.Equal("boxes", w.Projects.Single().Section);
        sim.AdvanceTo(w.Projects.Single().End);
        Assert.Equal(120, west.Sections.Single(x => x.Kind == "boxes").Seats);
        Assert.Equal(2, west.Sections.Single(x => x.Kind == "boxes").Tier);
        Assert.Equal(2, west.Tiers);
    }

    [Fact(DisplayName = "1b Terraces make a stand louder and boxes quieter; upkeep follows the kind of seat")]
    public void Atmosphere_and_upkeep()
    {
        var (_, _, club) = AllSeated();
        var north = Part(club, StandSide.North);
        int n = north.Capacity;
        double seated = Stadium.Atmosphere(club, north);
        long upkeep = Stadium.MonthlyUpkeep(club);
        Assert.Equal(club.Stands.Sum(s => s.Capacity) * 2L, upkeep);

        north.Sections.Clear();
        north.Add("terrace", 1, n);
        Assert.Equal(seated + 0.15, Stadium.Atmosphere(club, north), 6);
        Assert.Equal(upkeep - n, Stadium.MonthlyUpkeep(club));

        north.Sections.Clear();
        north.Add("boxes", 1, n);
        Assert.Equal(seated - 0.3, Stadium.Atmosphere(club, north), 6);
        Assert.Equal(upkeep + n * 6L, Stadium.MonthlyUpkeep(club));
    }

    [Fact(DisplayName = "1b Sections and the kind of seating a project adds are saved; a two-tier stand from an older save keeps its tiers")]
    public void Saved_and_migrated()
    {
        using var dir = new TempDir();
        var (w, _, club) = AllSeated();
        Part(club, StandSide.North).Add("terrace", 1, 1_500);
        Assert.True(Stadium.Expand(w, club.Id, StandSide.South, 500, "safe-standing").Ok);
        SaveFile.Write(w, dir.File("s.db"), "test", new DateTime(2026, 12, 16, 0, 0, 0, DateTimeKind.Utc));
        var (loaded, _) = SaveFile.Read(dir.File("s.db"));
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        Assert.Null(WorldComparer.FirstDifference(w, loaded));
        Assert.Equal("safe-standing", loaded.Projects.Single().Section);

        string path = dir.File("m6a.db");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "golden", "v1-m6a.db"), path);
        var (old, _) = SaveFile.Read(path);
        Assert.Equal(33, old.Clubs.Sum(c => c.Stands.Count(s => s.Tiers == 2)));
        Assert.All(old.Clubs.SelectMany(c => c.Stands).SelectMany(s => s.Sections), x => Assert.Equal("seated", x.Kind));
    }

    [Fact(DisplayName = "1b expand-stand names its kind of seating in the journal, and leaves it out for plain seats")]
    public void Journal()
    {
        var d = new DateOnly(2027, 1, 31);
        Assert.Equal("""{"date":"2027-01-31","command":{"cmd":"expand-stand","side":"West","seats":120,"section":"boxes"}}""",
            new JournalEntry(d, new ExpandStand(StandSide.West, 120, "boxes")).ToJson());
        Assert.Equal("""{"date":"2027-01-31","command":{"cmd":"expand-stand","side":"West","seats":1000}}""",
            new JournalEntry(d, new ExpandStand(StandSide.West, 1_000)).ToJson());
    }

    [Fact(DisplayName = "1b Stadium page: choose the kind of seating, see its limits and quote, and start the work")]
    public async Task Stadium_page()
    {
        using var dir = new TempDir();
        using var worker = new App.GameWorker();
        var (shell, game) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var sent = new List<GameCommand>();
        game.Session.CommandRecorded += e => sent.Add(e.Command);
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;

        var st = shell.Stadium;
        st.Refresh(shell.World);
        Assert.Equal(Catalogue.Current.StandSections.Select(k => k.Name), st.SectionKinds.Select(k => k.Name));
        Assert.Equal("Seated", st.SectionKind!.Name);
        Assert.Contains("Seated", st.Stands[0].Seating, StringComparison.Ordinal);
        Assert.Contains("Premium seats", st.Stands.Single(s => s.Name == "West Stand").Seating, StringComparison.Ordinal);

        st.SectionKind = st.SectionKinds.Single(k => k.Name == "Executive boxes");
        Assert.Equal((50m, 2_000m, 2_000m), (st.MinSeats, st.MaxSeats, st.Seats));
        st.Seats = 100;
        Assert.StartsWith("100 seats of executive boxes cost", st.Quote, StringComparison.Ordinal);
        await st.StartCommand.ExecuteAsync(null);
        Assert.Equal("good", st.FeedbackKind);
        Assert.Contains(sent, c => c is ExpandStand { Seats: 100, Section: "boxes" });
        Assert.Equal("100 executive boxes", st.Projects.Single().Seats);
    }
}
