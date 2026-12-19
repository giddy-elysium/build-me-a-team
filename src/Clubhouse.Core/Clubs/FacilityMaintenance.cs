using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Core.Clubs;

/// <summary>
/// Facilities wear, and are looked after. Each month a facility's condition falls: at standard care, from new to worn
/// out over its catalogue lifespan; minimal care costs less upkeep and wears it twice as fast, thorough care costs more
/// and wears it half as fast. A worn facility gives less (<see cref="EffectShare"/>). A repair brings it back to new
/// at once, for half its level's price times the wear; once it is worn out it can't be repaired and has to be
/// refurbished, a project at half its level's price that takes half its building time. The operations team can do all
/// this as it's needed; clubs the computer runs always leave it to them, and add a level or two each summer.
/// </summary>
public static class FacilityMaintenance
{
    /// <summary>Below this a facility is worn out: it can only be refurbished.</summary>
    public const double WornOut = 0.4;
    /// <summary>The lowest a facility's condition goes.</summary>
    public const double Floor = 0.1;
    /// <summary>The operations team repairs a facility that falls below this.</summary>
    public const double RepairAt = 0.7;
    /// <summary>Refurbishment can be started below this; above it a repair does the job for less.</summary>
    public const double RefurbishBelow = 0.7;
    /// <summary>The <see cref="FacilityProject.Section"/> of a refurbishment.</summary>
    public const string Refurbishment = "refurbish";

    /// <summary>Upkeep times this, by the level of care.</summary>
    public static double CostFactor(MaintenanceLevel level) => level switch { MaintenanceLevel.Minimal => 0.6, MaintenanceLevel.Thorough => 1.5, _ => 1.0 };

    /// <summary>Wear times this, by the level of care.</summary>
    public static double WearFactor(MaintenanceLevel level) => level switch { MaintenanceLevel.Minimal => 2.0, MaintenanceLevel.Thorough => 0.5, _ => 1.0 };

    /// <summary>What a level of care is called, and what it does.</summary>
    public static (string Name, string Hint) Describe(MaintenanceLevel level) => level switch
    {
        MaintenanceLevel.Minimal => ("Minimal", "60% of the upkeep; facilities wear twice as fast"),
        MaintenanceLevel.Thorough => ("Thorough", "150% of the upkeep; facilities wear half as fast"),
        _ => ("Standard", "The full upkeep; facilities last their lifespan"),
    };

    /// <summary>How much of a facility's effect it gives at a condition: all of it when new, 64% when worn out.</summary>
    public static double EffectShare(double condition) => 0.4 + 0.6 * Math.Clamp(condition, 0, 1);

    /// <summary>A month's wear on a facility at a level, under a level of care.</summary>
    public static double MonthlyWear(FacilityDef def, int level, MaintenanceLevel care)
        => (1 - WornOut) / (Math.Max(1, def.Level(Math.Clamp(level, 1, def.MaxLevel)).Lifespan) * 12.0) * WearFactor(care);

    static long Round100(double v) => (long)Math.Round(v / 100) * 100;

    /// <summary>What a repair to new would cost, or why it can't be done.</summary>
    public static (long Cost, string? Why) RepairQuote(World world, ClubId clubId, string key)
    {
        if (Catalogue.Current.Find(key) is not { } def) return (0, $"There is no facility called '{key}'.");
        var club = world.Club(clubId);
        if (club.Facilities.FirstOrDefault(f => f.Key == def.Key) is not { } f) return (0, "The ground doesn't have one yet.");
        if (StadiumFacilities.Building(world, clubId, def.Key) is { Status: ProjectStatus.InProgress } p)
            return (0, p.Section == Refurbishment ? $"Being refurbished, ready on {p.End:d MMM yyyy}." : $"Level {p.FacilityLevel} is being built, ready on {p.End:d MMM yyyy}.");
        if (f.Condition < WornOut) return (0, $"Worn out at {f.Condition:0%}: it needs refurbishing, not repairs.");
        if (f.Condition >= 0.995) return (0, "In good repair.");
        return (RepairCost(def, f), null);
    }

    static long RepairCost(FacilityDef def, Facility f) => Math.Max(100, Round100(def.Level(Math.Min(f.Level, def.MaxLevel)).Cost * (1 - f.Condition) * 0.5));

    /// <summary>Repair a facility to new, paid now.</summary>
    public static CommandResult Repair(World world, ClubId clubId, string key)
    {
        var (cost, why) = RepairQuote(world, clubId, key);
        if (why is not null) return CommandResult.Fail(why);
        var club = world.Club(clubId);
        if (cost > club.Balance) return CommandResult.Fail($"It costs £{cost:N0}; the club has £{club.Balance:N0}.");
        var def = Catalogue.Current.Facility(key);
        DoRepair(world, club, def, club.Facilities.First(f => f.Key == def.Key), cost);
        return CommandResult.Success($"The {def.Name.ToLowerInvariant()} is repaired, as new: £{cost:N0}.");
    }

    static void DoRepair(World world, Club club, FacilityDef def, Facility f, long cost)
    {
        string op = $"repair:{club.Id.Value}:{def.Key}:{world.Date.DayNumber}";
        world.Ledger.Run(op, () =>
        {
            world.Post(club.Id, FinanceCategory.FacilityUpkeep, -cost, op);
            f.Condition = 1;
        });
    }

    /// <summary>What refurbishing a facility would cost and take, or why it can't be done.</summary>
    public static (long Cost, int Days, string? Why) RefurbishQuote(World world, ClubId clubId, string key)
    {
        if (Catalogue.Current.Find(key) is not { } def) return (0, 0, $"There is no facility called '{key}'.");
        var club = world.Club(clubId);
        if (club.Facilities.FirstOrDefault(f => f.Key == def.Key) is not { } f) return (0, 0, "The ground doesn't have one yet.");
        if (StadiumFacilities.Building(world, clubId, def.Key) is { Status: ProjectStatus.InProgress } p)
            return (0, 0, p.Section == Refurbishment ? $"Being refurbished, ready on {p.End:d MMM yyyy}." : $"Level {p.FacilityLevel} is being built, ready on {p.End:d MMM yyyy}.");
        var level = def.Level(Math.Min(f.Level, def.MaxLevel));
        long cost = Math.Max(100, Round100(level.Cost * 0.5));
        int days = Math.Max(7, level.Days / 2);
        if (f.Condition >= RefurbishBelow) return (cost, days, $"In fair repair at {f.Condition:0%}: a repair does the job for less.");
        return (cost, days, null);
    }

    /// <summary>Start refurbishing a facility: paid now, approved by the board above the manager's authority.</summary>
    public static CommandResult Refurbish(World world, ClubId clubId, string key)
    {
        var (cost, days, why) = RefurbishQuote(world, clubId, key);
        if (why is not null) return CommandResult.Fail(why);
        var club = world.Club(clubId);
        if (cost > club.Balance) return CommandResult.Fail($"It costs £{cost:N0}; the club has £{club.Balance:N0}.");
        var def = Catalogue.Current.Facility(key);
        string approval = "";
        if (cost > Stadium.Authority(world.Tier(clubId)))
        {
            var (ok, reason) = Stadium.BoardDecision(world, clubId, cost);
            if (!ok) return CommandResult.Fail(reason);
            approval = " " + reason;
        }
        StartRefurbishment(world, club, def, cost, days, news: true);
        return CommandResult.Success($"Refurbishing the {def.Name.ToLowerInvariant()}: £{cost:N0}, ready by {world.Date.AddDays(days):d MMM yyyy}.{approval}");
    }

    static void StartRefurbishment(World world, Club club, FacilityDef def, long cost, int days, bool news)
    {
        int id = world.Projects.Count;
        int level = club.Facilities.First(f => f.Key == def.Key).Level;
        world.Ledger.Run($"project:{id}", () =>
        {
            world.Post(club.Id, FinanceCategory.Construction, -cost, $"project:{id}");
            world.Projects.Add(new FacilityProject
            {
                Id = id, Club = club.Id, Stand = StandSide.West, Work = StadiumWork.Facility, Section = Refurbishment,
                Facility = def.Key, FacilityLevel = level, Cost = cost, AddedSeats = 0, ClosedSeats = 0,
                Start = world.Date, End = world.Date.AddDays(days), Status = ProjectStatus.InProgress,
            });
            if (news) world.News.Add($"{world.Date:d MMM yyyy}: {club.Name} start refurbishing their {def.Name.ToLowerInvariant()} (£{cost:N0}).");
        });
    }

    /// <summary>Choose how well the facilities are looked after, and whether the operations team repairs them.</summary>
    public static CommandResult Set(World world, ClubId clubId, MaintenanceLevel level, bool delegated)
    {
        var club = world.Club(clubId);
        club.Maintenance = level;
        club.MaintenanceDelegated = delegated;
        var (name, hint) = Describe(level);
        return CommandResult.Success($"{name} care: {hint.ToLowerInvariant()}. "
            + (delegated ? "The operations team repairs and refurbishes facilities as they need it." : "Repairs and refurbishment are yours to order."));
    }

    /// <summary>
    /// Monthly: every facility wears, except one being refurbished; then the operations team looks after the
    /// facilities of every club that leaves it to them (and every club the computer runs).
    /// </summary>
    public static void Monthly(World world)
    {
        var cat = Catalogue.Current;
        var closed = world.Projects.Where(p => p.Status == ProjectStatus.InProgress && p.Work == StadiumWork.Facility && p.Facility is not null)
            .Select(p => (p.Club, p.Facility!)).ToHashSet();
        foreach (var club in world.Clubs)
        {
            bool mine = world.Career?.Club == club.Id;
            var wornOut = new List<string>();
            foreach (var f in club.Facilities)
            {
                if (cat.Find(f.Key) is not { } def || closed.Contains((club.Id, def.Key))) continue;
                double before = f.Condition;
                f.Condition = Math.Max(Floor, Math.Round(f.Condition - MonthlyWear(def, f.Level, club.Maintenance), 4));
                if (before >= WornOut && f.Condition < WornOut) wornOut.Add(def.Name.ToLowerInvariant());
            }
            if (!mine || club.MaintenanceDelegated) LookAfter(world, club, closed, mine);
            else if (wornOut.Count > 0)
                Staffing.Notify(world, club.Id, InboxCategory.Finance, "Facilities worn out",
                    $"Worn out and needing refurbishment: {string.Join(", ", wornOut)}. Until then they give less.");
        }
    }

    /// <summary>
    /// The operations team: refurbish what is worn out (within the manager's authority, if the club can spare a
    /// quarter of its money), then repair the most worn of the rest (if the club can spare a tenth).
    /// </summary>
    static void LookAfter(World world, Club club, HashSet<(ClubId, string)> closed, bool mine)
    {
        var cat = Catalogue.Current;
        long authority = Stadium.Authority(world.Tier(club.Id));
        long repaired = 0, refurbishing = 0;
        var started = new List<string>();
        foreach (var f in club.Facilities.OrderBy(f => f.Condition).ToList())
        {
            if (cat.Find(f.Key) is not { } def || closed.Contains((club.Id, def.Key)) || club.Balance <= 0) continue;
            var level = def.Level(Math.Min(f.Level, def.MaxLevel));
            if (f.Condition < WornOut)
            {
                long cost = Math.Max(100, Round100(level.Cost * 0.5));
                if (cost > authority || cost > club.Balance / 4) continue;
                StartRefurbishment(world, club, def, cost, Math.Max(7, level.Days / 2), news: mine);
                refurbishing += cost;
                started.Add(def.Name.ToLowerInvariant());
            }
            else if (f.Condition < RepairAt)
            {
                long cost = RepairCost(def, f);
                if (cost > club.Balance / 10) continue;
                DoRepair(world, club, def, f, cost);
                repaired += cost;
            }
        }
        if (mine && (repaired > 0 || started.Count > 0))
            Staffing.Notify(world, club.Id, InboxCategory.Finance, "Facilities looked after",
                (repaired > 0 ? $"The operations team repaired worn facilities for £{repaired:N0}. " : "")
                + (started.Count > 0 ? $"They started refurbishing the {string.Join(", ", started)} (£{refurbishing:N0})." : ""));
    }

    /// <summary>
    /// Each summer, every club the computer runs adds a level or two: the lowest-level facilities first, those within
    /// the manager's authority and its budget (3% of a season's revenue, and no more than a quarter of its money).
    /// </summary>
    public static void AiUpgrades(World world)
    {
        var cat = Catalogue.Current;
        foreach (var club in world.Clubs)
        {
            if (world.Career?.Club == club.Id || club.Balance <= 0) continue;
            TrainingGround.AiBuild(world, club);
            var comp = world.Competition(club.Competition);
            long budget = Math.Min(club.Balance / 4, (long)(Simulation.Economics.ProjectedSeasonRevenue(club, comp) * 0.03));
            long authority = Stadium.Authority(comp.Tier);
            var options = cat.Facilities
                .Select(def => (def, Level: StadiumFacilities.LevelOf(club, def.Key), Next: StadiumFacilities.Next(world, club.Id, def.Key).Next))
                .Where(o => o.Next is { } n && n.Cost <= authority)
                .OrderBy(o => o.Level).ThenBy(o => o.Next!.Cost).ToList();
            int done = 0;
            foreach (var (def, _, next) in options)
            {
                if (done >= 2) break;
                if (next!.Cost > budget) continue;
                if (!StadiumFacilities.Upgrade(world, club.Id, def.Key, news: false).Ok) continue;
                budget -= next.Cost;
                done++;
            }
        }
    }
}
