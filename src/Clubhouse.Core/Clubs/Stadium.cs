using Clubhouse.Core.Domain;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Core.Clubs;

/// <summary>Stand expansions: quote, board approval above the manager's authority, construction and completion.</summary>
public static class Stadium
{
    public sealed record Quote(StandSide Stand, int Seats, long Cost, int Days, int ClosedSeats);

    /// <summary>Building cost per new seat, by tier (bigger leagues build bigger, dearer stands).</summary>
    public static long CostPerSeat(int tier) => tier switch { 1 => 2_500, 2 => 1_000, 3 => 600, _ => 400 };

    /// <summary>The most the manager may commit without asking the board.</summary>
    public static long Authority(int tier) => tier switch { 1 => 10_000_000, 2 => 2_000_000, 3 => 1_000_000, _ => 500_000 };

    /// <summary>Build time is 40 days plus a day per 25 seats; half the stand is closed while work goes on.</summary>
    public static Quote Price(World world, ClubId clubId, StandSide side, int seats)
    {
        var stand = StandOf(world.Club(clubId), side);
        return new(side, seats, seats * CostPerSeat(world.Tier(clubId)), 40 + seats / 25, stand.Capacity / 2);
    }

    static Stand StandOf(Club club, StandSide side) => club.Stands.First(s => s.Side == side);

    /// <summary>The board's view of a project: it keeps a cash reserve (more for prudent boards) and needs confidence of 40.</summary>
    public static (bool Approved, string Reason) BoardDecision(World world, ClubId clubId, long cost)
    {
        var club = world.Club(clubId);
        var comp = world.Competition(club.Competition);
        long reserve = (long)(Economics.ProjectedSeasonRevenue(club, comp) * (0.1 + club.Board.Prudence / 50.0));
        if (club.Balance - cost < reserve)
            return (false, $"The board rejects it: it would leave £{club.Balance - cost:N0} in the bank, below the £{reserve:N0} reserve they insist on.");
        if (club.Board.Confidence < 40)
            return (false, $"The board rejects it: with confidence at {club.Board.Confidence:0}, they won't commit £{cost:N0} on your say-so.");
        return (true, $"The board approves: the club can afford £{cost:N0} and keep its £{reserve:N0} reserve, and they back your judgement.");
    }

    /// <summary>
    /// Start a stand expansion: paid once from the club's balance, the stand partly closes until completion.
    /// Above the manager's authority the board decides, and the reason is returned either way.
    /// </summary>
    public static CommandResult Expand(World world, ClubId clubId, StandSide side, int seats)
    {
        var club = world.Club(clubId);
        if (club.Stands.All(s => s.Side != side)) return CommandResult.Fail("The ground has no such stand.");
        if (seats is < 500 or > 20_000) return CommandResult.Fail("An expansion adds between 500 and 20,000 seats.");
        if (world.Projects.Any(p => p.Club == clubId && p.Status == ProjectStatus.InProgress))
            return CommandResult.Fail("A building project is already under way.");
        var q = Price(world, clubId, side, seats);
        if (q.Cost > club.Balance) return CommandResult.Fail($"The project costs £{q.Cost:N0}; the club has £{club.Balance:N0}.");
        string approval = "";
        if (q.Cost > Authority(world.Tier(clubId)))
        {
            var (ok, reason) = BoardDecision(world, clubId, q.Cost);
            if (!ok)
            {
                world.Projects.Add(new FacilityProject
                {
                    Id = world.Projects.Count, Club = clubId, Stand = side, Cost = q.Cost, AddedSeats = seats, ClosedSeats = 0,
                    Start = world.Date, End = world.Date, Status = ProjectStatus.Rejected,
                });
                return CommandResult.Fail(reason);
            }
            approval = " " + reason;
        }
        Start(world, club, q);
        return CommandResult.Success($"Work on the {side} Stand starts: £{q.Cost:N0}, {seats:N0} seats, ready by {world.Date.AddDays(q.Days):d MMM yyyy}.{approval}");
    }

    static void Start(World world, Club club, Quote q)
    {
        int id = world.Projects.Count;
        world.Ledger.Run($"project:{id}", () =>
        {
            world.Post(club.Id, FinanceCategory.Construction, -q.Cost, $"project:{id}");
            var stand = StandOf(club, q.Stand);
            stand.Status = StandStatus.UnderConstruction;
            stand.ClosedSeats = q.ClosedSeats;
            world.Projects.Add(new FacilityProject
            {
                Id = id, Club = club.Id, Stand = q.Stand, Cost = q.Cost, AddedSeats = q.Seats, ClosedSeats = q.ClosedSeats,
                Start = world.Date, End = world.Date.AddDays(q.Days),
            });
            world.News.Add($"{world.Date:d MMM yyyy}: {club.Name} start a {q.Seats:N0}-seat expansion of the {q.Stand} Stand (£{q.Cost:N0}).");
        });
    }

    /// <summary>Daily: finish projects whose end date has come.</summary>
    public static void Daily(World world)
    {
        foreach (var p in world.Projects)
        {
            if (p.Status != ProjectStatus.InProgress || p.End > world.Date) continue;
            var club = world.Club(p.Club);
            var stand = StandOf(club, p.Stand);
            stand.Capacity += p.AddedSeats;
            stand.ClosedSeats = 0;
            stand.Status = StandStatus.Open;
            p.Status = ProjectStatus.Complete;
            Staffing.Notify(world, club.Id, InboxCategory.Finance, $"{p.Stand} Stand reopens",
                $"The {p.Stand} Stand expansion is complete: {p.AddedSeats:N0} new seats, ground capacity now {club.TotalOpenCapacity:N0}.", stops: true);
        }
    }

    /// <summary>
    /// Mid-June: AI clubs that sold out last season and can afford it (with the board's reserve) expand their smallest
    /// stand by enough to meet demand.
    /// </summary>
    public static void AiExpansions(World world)
    {
        int season = world.SeasonYear;
        var home = new Dictionary<int, (long Sum, int N, int Full)>();
        foreach (var f in world.Fixtures)
        {
            if (!f.Played || f.SeasonYear != season) continue;
            var club = world.Club(f.Home);
            home.TryGetValue(f.Home.Value, out var a);
            home[f.Home.Value] = (a.Sum + f.Attendance, a.N + 1, a.Full + (f.Attendance >= club.TotalOpenCapacity * 0.95 ? 1 : 0));
        }
        foreach (var club in world.Clubs)
        {
            if (world.Career?.Club == club.Id || club.Stands.Length == 0) continue;
            if (!home.TryGetValue(club.Id.Value, out var a) || a.N == 0 || a.Full * 4 < a.N * 3) continue; // sold out at least 3 games in 4
            if (world.Projects.Any(p => p.Club == club.Id && p.Status == ProjectStatus.InProgress)) continue;
            var comp = world.Competition(club.Competition);
            int demand = (int)(comp.Economics.BaseDemand * Math.Pow(Math.Max(200, club.Reputation) / (double)(comp.Economics.ReputationFloor + 1000), 0.8));
            int seats = Math.Clamp((demand - club.TotalOpenCapacity) / 500 * 500, 0, 10_000);
            if (seats < 500) continue;
            var smallest = club.Stands.MinBy(s => s.Capacity)!;
            var q = Price(world, club.Id, smallest.Side, seats);
            if (!BoardDecision(world, club.Id, q.Cost).Approved) continue;
            Start(world, club, q);
        }
    }
}
