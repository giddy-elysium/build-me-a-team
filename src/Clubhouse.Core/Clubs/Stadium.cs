using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Core.Clubs;

/// <summary>
/// The ground: four sides and four corners. Projects expand a stand, add a second tier or a roof, or fill a corner; each is
/// quoted, approved by the board above the manager's authority, built over time and finished on its end date.
/// Roofs, tiers and filled corners raise atmosphere, which adds a little to home advantage and attendance.
/// </summary>
public static class Stadium
{
    public sealed record Quote(StandSide Stand, int Seats, long Cost, int Days, int ClosedSeats, StadiumWork Work = StadiumWork.Expand, string Section = "seated");

    /// <summary>The most tiers a stand can have.</summary>
    public const int MaxTiers = 2;

    /// <summary>The four sides, then the four corners, in the order the ground lists them.</summary>
    public static readonly StandSide[] Layout =
        [StandSide.North, StandSide.East, StandSide.South, StandSide.West,
         StandSide.NorthEast, StandSide.SouthEast, StandSide.SouthWest, StandSide.NorthWest];

    /// <summary>The two sides a corner joins.</summary>
    public static (StandSide A, StandSide B) Neighbours(StandSide corner) => corner switch
    {
        StandSide.NorthEast => (StandSide.North, StandSide.East),
        StandSide.SouthEast => (StandSide.South, StandSide.East),
        StandSide.SouthWest => (StandSide.South, StandSide.West),
        StandSide.NorthWest => (StandSide.North, StandSide.West),
        _ => throw new ArgumentOutOfRangeException(nameof(corner), "Only corners have neighbours."),
    };

    /// <summary>The corners next to a side.</summary>
    public static IEnumerable<StandSide> CornersOf(StandSide side)
        => Layout.Skip(4).Where(c => Neighbours(c).A == side || Neighbours(c).B == side);

    /// <summary>Building cost per new seat, by tier (bigger leagues build bigger, dearer stands).</summary>
    public static long CostPerSeat(int tier) => tier switch { 1 => 2_500, 2 => 1_000, 3 => 600, _ => 400 };

    /// <summary>The most the manager may commit without asking the board.</summary>
    public static long Authority(int tier) => tier switch { 1 => 10_000_000, 2 => 2_000_000, 3 => 1_000_000, _ => 500_000 };

    /// <summary>Build time is 40 days plus a day per 25 seats; half the stand is closed while work goes on.</summary>
    /// <remarks>The kind of seating sets the cost per seat (terraces are cheap, boxes dear).</remarks>
    public static Quote Price(World world, ClubId clubId, StandSide side, int seats, string section = "seated")
    {
        var stand = StandOf(world.Club(clubId), side);
        var kind = Catalogue.Current.Section(section);
        return new(side, seats, (long)Math.Round(seats * CostPerSeat(world.Tier(clubId)) * kind.CostFactor), 40 + seats / 25, stand.Capacity / 2,
                   StadiumWork.Expand, kind.Key);
    }

    /// <summary>The fewest and most seats one expansion can add: smaller for boxes, premium and accessible seating.</summary>
    public static (int Min, int Max) ExpansionLimits(string section)
        => Catalogue.Current.Section(section) is { Market: "corporate" } or { Key: "accessible" } ? (50, 2_000) : (500, 20_000);

    /// <summary>
    /// Quote a second tier, a roof or a corner infill, or say why it can't be built. The size follows from the ground:
    /// a tier adds 60% of the stand, a corner a tenth of the two stands it joins.
    /// </summary>
    public static (Quote? Quote, string? Why) Plan(World world, ClubId clubId, StandSide side, StadiumWork work)
    {
        var club = world.Club(clubId);
        if (club.Stands.FirstOrDefault(s => s.Side == side) is not { } stand) return (null, "The ground has no such stand.");
        long perSeat = CostPerSeat(world.Tier(clubId));
        switch (work)
        {
            case StadiumWork.Corner:
                {
                    if (!stand.IsCorner) return (null, "Only a corner can be filled in.");
                    if (stand.IsBuilt) return (null, $"The {stand.Name} is already filled in.");
                    if (stand.Status == StandStatus.UnderConstruction) return (null, $"The {stand.Name} is already being built.");
                    var (a, b) = Neighbours(side);
                    var sa = StandOf(club, a);
                    var sb = StandOf(club, b);
                    if (sa.Status != StandStatus.Open || sb.Status != StandStatus.Open)
                        return (null, $"Both stands next to the {stand.Name} must be open before it can be filled in.");
                    int seats = Math.Clamp(Round100((sa.Capacity + sb.Capacity) / 10), 500, 4_000);
                    return (new(side, seats, seats * perSeat, 150, 0, work), null);
                }
            case StadiumWork.Tier:
                {
                    if (stand.IsCorner) return (null, "Corners are a single tier.");
                    if (stand.Tiers >= MaxTiers) return (null, $"The {stand.Name} already has {MaxTiers} tiers.");
                    if (stand.Status != StandStatus.Open) return (null, $"The {stand.Name} must be open to add a tier.");
                    int seats = Math.Clamp(Round100(stand.Capacity * 6 / 10), 1_000, 20_000);
                    return (new(side, seats, seats * perSeat * 4 / 3, 270, stand.Capacity / 2, work), null);
                }
            case StadiumWork.Roof:
                {
                    if (!stand.IsBuilt) return (null, $"There is nothing in the {stand.Name} to put a roof on.");
                    if (stand.Roof) return (null, $"The {stand.Name} already has a roof.");
                    if (stand.Status != StandStatus.Open) return (null, $"The {stand.Name} must be open to add a roof.");
                    return (new(side, 0, Math.Max(1_000, stand.Capacity) * perSeat / 4, 90, 0, work), null);
                }
            default:
                if (stand.IsCorner) return (null, "A corner is filled in, not expanded.");
                return (Price(world, clubId, side, 0), null);
        }
    }

    static int Round100(int n) => n / 100 * 100;

    static Stand StandOf(Club club, StandSide side) => club.Stands.First(s => s.Side == side);

    /// <summary>Atmosphere of one stand, 0..1: roofs, a second tier and filled corners next to it raise it.</summary>
    public static double Atmosphere(Club club, Stand stand)
    {
        if (!stand.IsBuilt) return 0;
        double a = SectionAtmosphere(stand) + (stand.Roof ? 0.25 : 0) + (stand.Tiers > 1 ? 0.1 : 0);
        if (stand.IsCorner) a += 0.1;   // it joins two stands
        else a += 0.1 * CornersOf(stand.Side).Count(c => club.Stands.FirstOrDefault(s => s.Side == c) is { IsBuilt: true, Status: StandStatus.Open });
        return Math.Min(1, a);
    }

    /// <summary>What the stand's seating adds by itself: each kind's atmosphere, weighted by its seats (terraces are loudest).</summary>
    public static double SectionAtmosphere(Stand stand)
    {
        int seats = stand.Capacity;
        if (seats == 0) return 0;
        var cat = Catalogue.Current;
        return stand.Sections.Sum(s => s.Seats * cat.Section(s.Kind).Atmosphere) / seats;
    }

    /// <summary>The ground's atmosphere: each open stand's, weighted by its open seats.</summary>
    public static double Atmosphere(Club club)
    {
        double seats = 0, sum = 0;
        foreach (var s in club.Stands)
        {
            int open = s.OpenCapacity;
            seats += open;
            sum += open * Atmosphere(club, s);
        }
        return seats == 0 ? 0.35 : sum / seats;
    }

    /// <summary>The ground's monthly upkeep: each seat's, by its kind (a box costs more to run than a terrace step).</summary>
    public static long MonthlyUpkeep(Club club)
    {
        var cat = Catalogue.Current;
        return club.Stands.Sum(s => s.Sections.Sum(x => (long)x.Seats * cat.Section(x.Kind).UpkeepPerSeat));
    }

    /// <summary>The home side's edge in winning possession: 2 points at an average ground, 1 to 3 from the quietest to the loudest.</summary>
    public static double HomeEdge(Club club) => 0.01 + 0.02 * Atmosphere(club);

    /// <summary>Atmosphere draws a few more people in: 0.9 to 1.1 times the usual demand.</summary>
    public static double AttendanceFactor(Club club) => 0.9 + 0.2 * Atmosphere(club);

    /// <summary>A part of the ground as it was on a past date.</summary>
    public sealed record PastStand(StandSide Side, int Capacity, int Tiers, bool Roof)
    {
        public bool IsBuilt => Capacity > 0;
    }

    /// <summary>
    /// The club's ground as it stood at the end of <paramref name="date"/>: today's parts with every later change undone,
    /// newest first. Work still being built is shown as it was before it started.
    /// </summary>
    public static IReadOnlyList<PastStand> AsOf(World world, ClubId clubId, DateOnly date)
    {
        var parts = world.Club(clubId).Stands.ToDictionary(s => s.Side, s => new PastStand(s.Side, s.Capacity, s.Tiers, s.Roof));
        for (int i = world.InfraChanges.Count - 1; i >= 0; i--)
        {
            var x = world.InfraChanges[i];
            if (x.Date <= date) break;
            if (x.Club != clubId) continue;
            var p = parts[x.Stand];
            parts[x.Stand] = p with
            {
                Capacity = x.SeatsBefore,
                Tiers = x.Kind == InfraChangeKind.SecondTier ? p.Tiers - 1 : p.Tiers,
                Roof = x.Kind != InfraChangeKind.Roof && p.Roof,
            };
        }
        return [.. Layout.Where(parts.ContainsKey).Select(s => parts[s])];
    }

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
    public static CommandResult Expand(World world, ClubId clubId, StandSide side, int seats, string section = "seated")
    {
        var club = world.Club(clubId);
        if (club.Stands.FirstOrDefault(s => s.Side == side) is not { } stand) return CommandResult.Fail("The ground has no such stand.");
        if (stand.IsCorner) return CommandResult.Fail("A corner is filled in, not expanded.");
        if (Catalogue.Current.StandSections.All(k => k.Key != Catalogue.Current.Resolve(section)))
            return CommandResult.Fail($"There is no kind of seating called '{section}'.");
        var kind = Catalogue.Current.Section(section);
        var (min, max) = ExpansionLimits(section);
        if (seats < min || seats > max)
            return CommandResult.Fail($"An expansion of {kind.Name.ToLowerInvariant()} adds between {min:N0} and {max:N0} seats.");
        return Commission(world, club, Price(world, clubId, side, seats, section));
    }

    /// <summary>Start a second tier, a roof or a corner infill, as quoted by <see cref="Plan"/>.</summary>
    public static CommandResult Build(World world, ClubId clubId, StandSide side, StadiumWork work)
    {
        if (work == StadiumWork.Expand) return CommandResult.Fail("Say how many seats to add to expand a stand.");
        var (q, why) = Plan(world, clubId, side, work);
        return q is null ? CommandResult.Fail(why!) : Commission(world, world.Club(clubId), q);
    }

    static CommandResult Commission(World world, Club club, Quote q)
    {
        var clubId = club.Id;
        if (world.Projects.Any(p => p.Club == clubId && p.Status == ProjectStatus.InProgress))
            return CommandResult.Fail("A building project is already under way.");
        if (q.Cost > club.Balance) return CommandResult.Fail($"The project costs £{q.Cost:N0}; the club has £{club.Balance:N0}.");
        string approval = "";
        if (q.Cost > Authority(world.Tier(clubId)))
        {
            var (ok, reason) = BoardDecision(world, clubId, q.Cost);
            if (!ok)
            {
                world.Projects.Add(new FacilityProject
                {
                    Id = world.Projects.Count, Club = clubId, Stand = q.Stand, Work = q.Work, Section = q.Section, Cost = q.Cost, AddedSeats = q.Seats, ClosedSeats = 0,
                    Start = world.Date, End = world.Date, Status = ProjectStatus.Rejected,
                });
                return CommandResult.Fail(reason);
            }
            approval = " " + reason;
        }
        Start(world, club, q);
        return CommandResult.Success($"Work on the {Names.Stand(q.Stand)} starts: {Describe(q.Work, q.Seats, q.Section)}, £{q.Cost:N0}, ready by {world.Date.AddDays(q.Days):d MMM yyyy}.{approval}");
    }

    /// <summary>"2,000 more seats", "a second tier of 3,000 seats", "a roof", "900 seats in the corner".</summary>
    public static string Describe(StadiumWork work, int seats, string section = "seated") => work switch
    {
        StadiumWork.Tier => $"a second tier of {seats:N0} seats",
        StadiumWork.Roof => "a roof",
        StadiumWork.Corner => $"{seats:N0} seats in the corner",
        _ when section != "seated" => $"{seats:N0} more seats ({Catalogue.Current.Section(section).Name.ToLowerInvariant()})",
        _ => $"{seats:N0} more seats",
    };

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
                Id = id, Club = club.Id, Stand = q.Stand, Work = q.Work, Section = q.Section, Cost = q.Cost, AddedSeats = q.Seats, ClosedSeats = q.ClosedSeats,
                Start = world.Date, End = world.Date.AddDays(q.Days),
            });
            world.News.Add($"{world.Date:d MMM yyyy}: {club.Name} start work on the {Names.Stand(q.Stand)}: {Describe(q.Work, q.Seats, q.Section)} (£{q.Cost:N0}).");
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
            world.InfraChanges.Add(new InfraChange(world.Date, club.Id, p.Stand, p.Work switch
            {
                StadiumWork.Tier => InfraChangeKind.SecondTier,
                StadiumWork.Roof => InfraChangeKind.Roof,
                StadiumWork.Corner => InfraChangeKind.CornerFilled,
                _ => InfraChangeKind.Expanded,
            }, stand.Capacity, stand.Capacity + p.AddedSeats));
            // New seating goes on the top tier, a new tier above it, or the corner's single tier.
            stand.Add(p.Section, p.Work == StadiumWork.Tier ? stand.Tiers + 1 : stand.Tiers, p.AddedSeats);
            if (p.Work == StadiumWork.Roof) stand.Roof = true;
            stand.ClosedSeats = 0;
            stand.Status = StandStatus.Open;
            p.Status = ProjectStatus.Complete;
            string done = p.Work switch
            {
                StadiumWork.Roof => $"The {stand.Name} now has a roof, and the atmosphere is better for it.",
                StadiumWork.Corner => $"The {stand.Name} is filled in: {p.AddedSeats:N0} new seats joining the stands either side, ground capacity now {club.TotalOpenCapacity:N0}.",
                StadiumWork.Tier => $"The {stand.Name}'s second tier is complete: {p.AddedSeats:N0} new seats, ground capacity now {club.TotalOpenCapacity:N0}.",
                _ => $"The {stand.Name} expansion is complete: {p.AddedSeats:N0} new seats, ground capacity now {club.TotalOpenCapacity:N0}.",
            };
            Staffing.Notify(world, club.Id, InboxCategory.Finance, p.Work == StadiumWork.Corner ? $"{stand.Name} opens" : $"{stand.Name} reopens", done, stops: true);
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
            var smallest = club.Stands.Where(s => !s.IsCorner).MinBy(s => s.Capacity)!;
            var q = Price(world, club.Id, smallest.Side, seats);
            if (!BoardDecision(world, club.Id, q.Cost).Approved) continue;
            Start(world, club, q);
        }
    }
}
