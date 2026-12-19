using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Core.Estate;

/// <summary>
/// Buildings on the club's land: placed on squares the club owns, turned either way, built as a project, and knocked
/// down when the land is wanted for something else. A building gives what its catalogue entry says through the same
/// channels as the facilities, and costs its upkeep every month.
/// </summary>
/// <remarks>
/// A building can't go on protected land, on a square another building (or one being built) covers, or off the club's
/// land. Some need a road next to one of their squares; some must be within a few squares of the ground. Knocking one
/// down costs a tenth of its building cost and frees the land at once.
/// </remarks>
public static class EstateBuildings
{
    /// <summary>The <see cref="FacilityProject.Section"/> of a building project: where it goes, as "x,y,turned".</summary>
    public static string Place(int x, int y, bool turned) => FormattableString.Invariant($"{x},{y},{(turned ? 1 : 0)}");

    /// <summary>Where a building project puts its building.</summary>
    public static (int X, int Y, bool Turned) Where(FacilityProject p)
    {
        var parts = p.Section.Split(',');
        return (int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), parts[2] == "1");
    }

    public static (int W, int H) Size(BuildingDef def, bool turned) => turned ? (def.H, def.W) : (def.W, def.H);

    /// <summary>Buildings being built for a club: what, where.</summary>
    public static IEnumerable<(FacilityProject Project, BuildingDef Def, int X, int Y, bool Turned)> Building(World world, ClubId clubId)
    {
        foreach (var p in world.Projects)
            if (p.Club == clubId && p.Booked && p.Work == StadiumWork.Building && p.Facility is { } key
                && Catalogue.Current.FindBuilding(key) is { } def)
            {
                var (x, y, t) = Where(p);
                yield return (p, def, x, y, t);
            }
    }

    /// <summary>Whether a square is covered by one of the club's buildings, or one being built.</summary>
    public static bool Covered(World world, Club club, int x, int y)
    {
        foreach (var b in club.Buildings)
            if (Catalogue.Current.FindBuilding(b.Key) is { } def)
            {
                var (w, h) = Size(def, b.Turned);
                if (x >= b.X && x < b.X + w && y >= b.Y && y < b.Y + h) return true;
            }
        foreach (var (_, def, bx, by, t) in Building(world, club.Id))
        {
            var (w, h) = Size(def, t);
            if (x >= bx && x < bx + w && y >= by && y < by + h) return true;
        }
        return false;
    }

    /// <summary>Why a building can't go with its top-left corner on a square, or null if it can.</summary>
    public static string? CantPlace(World world, Club club, BuildingDef def, int x, int y, bool turned)
    {
        var map = EstateMap.Of(world, club);
        var (w, h) = Size(def, turned);
        if (!EstateMap.InBounds(x, y) || !EstateMap.InBounds(x + w - 1, y + h - 1)) return "It runs off the map.";
        bool road = false;
        int notOurs = 0;
        for (int yy = y; yy < y + h; yy++)
            for (int xx = x; xx < x + w; xx++)
            {
                var p = map.ParcelAt(xx, yy);
                if (p is null) return $"It would cover {EstateMap.Name(map[xx, yy].Use).ToLowerInvariant()}.";
                if (!LandDeals.Owns(club, p.Id)) { notOurs++; continue; }
                if (p.Protected) return "Protected land can't be built on.";
                if (Covered(world, club, xx, yy)) return "Another building is in the way.";
                road |= map.NearRoad(xx, yy);
            }
        if (notOurs > 0) return notOurs == 1 ? "1 square isn't the club's land." : $"{notOurs} squares aren't the club's land.";
        if (def.NeedsRoad && !road) return "It needs a road next to it.";
        if (def.NearGround > 0)
        {
            var (gx, gy, gw, gh) = map.Ground;
            int dx = Math.Max(0, Math.Max(gx - (x + w - 1), x - (gx + gw - 1))), dy = Math.Max(0, Math.Max(gy - (y + h - 1), y - (gy + gh - 1)));
            if (Math.Max(dx, dy) > def.NearGround) return $"It must be within {def.NearGround} squares of the ground.";
        }
        return null;
    }

    /// <summary>Start a building on the club's land: paid now, approved by the board above the manager's authority.</summary>
    public static CommandResult Build(World world, ClubId clubId, string key, int x, int y, bool turned, ProjectTerms terms = default)
    {
        if (Catalogue.Current.FindBuilding(key) is not { } def) return CommandResult.Fail($"There is no building called '{key}'.");
        var club = world.Club(clubId);
        if (CantPlace(world, club, def, x, y, turned) is { } why) return CommandResult.Fail(why);
        if (!terms.Propose && def.Cost > club.Balance) return CommandResult.Fail($"It costs £{def.Cost:N0}; the club has £{club.Balance:N0}.");
        if (Projects.CantSchedule(world, terms) is { } when) return CommandResult.Fail(when);
        if (terms.Propose) return Projects.Propose(world, Project(world, club, def, x, y, turned, terms), terms);
        string approval = "";
        if (def.Cost > Stadium.Authority(world.Tier(clubId)))
        {
            var (ok, reason) = Stadium.BoardDecision(world, clubId, def.Cost);
            if (!ok) return CommandResult.Fail(reason);
            approval = " " + reason;
        }
        var project = Project(world, club, def, x, y, turned, terms);
        Projects.Commit(world, project, terms, () =>
            world.News.Add($"{world.Date:d MMM yyyy}: {club.Name} start building next to their ground: {def.Name.ToLowerInvariant()} (£{def.Cost:N0})."));
        if (project.Status == ProjectStatus.Scheduled)
            return CommandResult.Success($"The {def.Name.ToLowerInvariant()} is planned to start on {project.Start:d MMM yyyy}: £{def.Cost:N0}, ready by {project.End:d MMM yyyy}.{Stadium.Paying(terms)}{approval}");
        return CommandResult.Success($"Work on the {def.Name.ToLowerInvariant()} starts: £{def.Cost:N0}, ready by {world.Date.AddDays(def.Days):d MMM yyyy}.{Stadium.Paying(terms)}{approval}");
    }

    static FacilityProject Project(World world, Club club, BuildingDef def, int x, int y, bool turned, ProjectTerms terms) => new()
    {
        Id = Projects.NewId(world, terms), Club = club.Id, Stand = StandSide.West, Work = StadiumWork.Building, Section = Place(x, y, turned), Facility = def.Key,
        FacilityLevel = 1, Cost = def.Cost, AddedSeats = 0, ClosedSeats = 0, Start = world.Date, End = world.Date.AddDays(def.Days),
        Status = ProjectStatus.InProgress,
    };

    /// <summary>What a building project is building: "club shop on the estate".</summary>
    public static string Describe(FacilityProject p)
        => p.Facility is { } key && Catalogue.Current.FindBuilding(key) is { } def ? $"{def.Name.ToLowerInvariant()} on the estate" : "a building on the estate";

    /// <summary>A building project is done: the building stands, as new.</summary>
    internal static void Finish(World world, FacilityProject p)
    {
        p.Status = ProjectStatus.Complete;
        if (p.Facility is not { } key || Catalogue.Current.FindBuilding(key) is not { } def) return;
        var club = world.Club(p.Club);
        var (x, y, turned) = Where(p);
        club.Buildings.Add(new EstateBuilding { Key = def.Key, X = x, Y = y, Turned = turned, Built = world.Date, Condition = 1 });
        Staffing.Notify(world, club.Id, InboxCategory.Finance, $"{def.Name} open", $"The {def.Name.ToLowerInvariant()} is finished and open.", stops: true);
    }

    /// <summary>What knocking a building down costs: a tenth of what it cost to build.</summary>
    public static long DemolitionCost(BuildingDef def) => Math.Max(1_000, def.Cost / 10 / 1_000 * 1_000);

    /// <summary>Knock down the building that covers a square, paid now; the land is free at once.</summary>
    public static CommandResult Demolish(World world, ClubId clubId, int x, int y)
    {
        var club = world.Club(clubId);
        var b = club.Buildings.FirstOrDefault(b => Catalogue.Current.FindBuilding(b.Key) is { } d && Size(d, b.Turned) is var (w, h)
                                                   && x >= b.X && x < b.X + w && y >= b.Y && y < b.Y + h);
        if (b is null) return CommandResult.Fail("There is no building there to knock down.");
        var def = Catalogue.Current.FindBuilding(b.Key)!;
        long cost = DemolitionCost(def);
        if (cost > club.Balance) return CommandResult.Fail($"Knocking it down costs £{cost:N0}; the club has £{club.Balance:N0}.");
        string op = $"demolish:{club.Id.Value}:{b.X}:{b.Y}:{world.Date.DayNumber}";
        world.Ledger.Run(op, () =>
        {
            world.Post(club.Id, FinanceCategory.Construction, -cost, op);
            club.Buildings.Remove(b);
        });
        return CommandResult.Success($"The {def.Name.ToLowerInvariant()} is knocked down (£{cost:N0}); the land is free to build on.");
    }

    /// <summary>The club's buildings' upkeep a year.</summary>
    public static long UpkeepPerYear(Club club) => club.Buildings.Sum(b => Catalogue.Current.FindBuilding(b.Key)?.Upkeep ?? 0);
}
