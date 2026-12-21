using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Core.Clubs;

/// <summary>
/// The stadium's facilities (pitch, players, media, safety, supporters, corporate, sustainability), level by level from
/// the catalogue. Each level is quoted, approved by the board above the manager's authority, paid for at the start and
/// finished on its end date. Several facilities can be built at once, and alongside work on the stands; one facility
/// can't have two levels under way.
/// </summary>
public static class StadiumFacilities
{
    /// <summary>The level a club has of a facility, 0 if none.</summary>
    public static int LevelOf(Club club, string key)
    {
        string k = Catalogue.Current.Resolve(key);
        return club.Facilities.FirstOrDefault(f => f.Key == k)?.Level ?? 0;
    }

    /// <summary>The facilities a ground in a division starts with, in catalogue order.</summary>
    public static List<Facility> Starting(int tier, double condition)
        => [.. Catalogue.Current.Facilities.Where(f => f.StartLevel(tier) > 0)
                .Select(f => new Facility { Key = f.Key, Level = f.StartLevel(tier), Condition = condition })];

    /// <summary>The facility's project under way, or scheduled to start, if one is.</summary>
    public static FacilityProject? Building(World world, ClubId clubId, string key)
        => world.Projects.FirstOrDefault(p => p.Club == clubId && p.Booked && p.Work == StadiumWork.Facility && p.Facility == key);

    /// <summary>The next level of a facility, or why it can't be built now.</summary>
    public static (FacilityLevel? Next, string? Why) Next(World world, ClubId clubId, string key)
    {
        if (Catalogue.Current.Find(key) is not { } def) return (null, $"There is no facility called '{key}'.");
        var club = world.Club(clubId);
        int level = LevelOf(club, def.Key);
        if (Building(world, clubId, def.Key) is { Status: ProjectStatus.Scheduled } planned)
            return (null, $"Level {planned.FacilityLevel} is planned, to start on {planned.Start:d MMM yyyy}.");
        if (Building(world, clubId, def.Key) is { } p)
            return (null, p.Section == FacilityMaintenance.Refurbishment
                ? $"Being refurbished, ready on {p.End:d MMM yyyy}."
                : $"Level {p.FacilityLevel} is being built, ready on {p.End:d MMM yyyy}.");
        if (level >= def.MaxLevel) return (null, $"Already at the top level: {def.Level(def.MaxLevel).Name.ToLowerInvariant()}.");
        if (def.SiteLimit > 0 && level + 1 > def.SiteLimit && club.TrainingGround is null)
            return (null, $"Level {level + 1} needs a training ground of the club's own: there isn't room for more at the stadium.");
        var next = def.Level(level + 1);
        foreach (var n in next.Needs)
            if (LevelOf(club, n.Key) < n.Level)
            {
                var need = Catalogue.Current.Facility(n.Key);
                return (null, $"Needs {need.Name.ToLowerInvariant()} at level {n.Level} ({need.Level(n.Level).Name.ToLowerInvariant()}) first.");
            }
        return (next, null);
    }

    /// <summary>
    /// Start building the next level of a facility; <paramref name="news"/> puts it in the news (not for every
    /// computer-run club). A campus building going up for the first time is put on <paramref name="plot"/>, or on the
    /// first free plot that fits (<see cref="Campus.Place"/>).
    /// </summary>
    public static CommandResult Upgrade(World world, ClubId clubId, string key, bool news = true, ProjectTerms terms = default, string? plot = null)
    {
        var (next, why) = Next(world, clubId, key);
        if (next is null) return CommandResult.Fail(why!);
        if (Projects.CantSchedule(world, terms) is { } when) return CommandResult.Fail(when);
        var def = Catalogue.Current.Facility(key);
        var club = world.Club(clubId);
        int level = LevelOf(club, def.Key) + 1;
        if (plot is not null && Campus.CantPlace(club, def.Key, plot) is { } noPlot) return CommandResult.Fail(noPlot);
        if (plot is null && Campus.Needs.ContainsKey(def.Key) && Campus.PlacementOf(club, def.Key) is null && Campus.FreePlots(club, def.Key).Count == 0)
            return CommandResult.Fail($"There is no free plot big enough for it at {Campus.LayoutOf(club, Campus.KindOf(def.Key)).Name.ToLowerInvariant()}.");
        if (terms.Propose) return Projects.Propose(world, Project(Projects.NewId(world, terms), world, clubId, def, level, next, ProjectStatus.InProgress), terms);
        if (next.Cost > club.Balance) return CommandResult.Fail($"It costs £{next.Cost:N0}; the club has £{club.Balance:N0}.");
        string approval = "";
        if (next.Cost > Stadium.Authority(world.Tier(clubId)))
        {
            var (ok, reason) = Stadium.BoardDecision(world, clubId, next.Cost);
            if (!ok)
            {
                Projects.Store(world, Project(Projects.NewId(world, terms), world, clubId, def, level, next, ProjectStatus.Rejected));
                return CommandResult.Fail(reason);
            }
            approval = " " + reason;
        }
        var project = Project(Projects.NewId(world, terms), world, clubId, def, level, next, ProjectStatus.InProgress);
        Projects.Commit(world, project, terms, () =>
        {
            if (news) world.News.Add($"{world.Date:d MMM yyyy}: {club.Name} start work on {Describe(def, level)} (£{next.Cost:N0}).");
        });
        Campus.Place(club, def.Key, plot);
        if (project.Status == ProjectStatus.Scheduled)
            return CommandResult.Success($"Work on {Describe(def, level)} is planned to start on {project.Start:d MMM yyyy}: £{next.Cost:N0}, ready by {project.End:d MMM yyyy}.{Stadium.Paying(terms)}{approval}");
        return CommandResult.Success($"Work starts on {Describe(def, level)}: £{next.Cost:N0}, ready by {world.Date.AddDays(next.Days):d MMM yyyy}.{Stadium.Paying(terms)}{approval}");
    }

    static FacilityProject Project(int id, World world, ClubId clubId, FacilityDef def, int level, FacilityLevel next, ProjectStatus status) => new()
    {
        Id = id, Club = clubId, Stand = StandSide.West, Work = StadiumWork.Facility, Facility = def.Key, FacilityLevel = level,
        Cost = next.Cost, AddedSeats = 0, ClosedSeats = 0, Start = world.Date,
        End = status == ProjectStatus.InProgress ? world.Date.AddDays(next.Days) : world.Date, Status = status,
    };

    /// <summary>"electronic turnstiles (turnstiles and access control, level 2)".</summary>
    public static string Describe(FacilityDef def, int level)
        => level == 1 && string.Equals(def.Level(1).Name, def.Name, StringComparison.OrdinalIgnoreCase)
            ? def.Name.ToLowerInvariant()
            : $"{def.Level(level).Name.ToLowerInvariant()} ({def.Name.ToLowerInvariant()}, level {level})";

    /// <summary>What a facility project builds, in words; for projects of other kinds, null.</summary>
    public static string? Describe(FacilityProject p)
        => p.Work == StadiumWork.Facility && p.Facility is { } key && Catalogue.Current.Find(key) is { } def && p.FacilityLevel >= 1 && p.FacilityLevel <= def.MaxLevel
            ? p.Section == FacilityMaintenance.Refurbishment ? $"refurbishing the {def.Name.ToLowerInvariant()}" : Describe(def, p.FacilityLevel)
            : p.Work == StadiumWork.Facility ? "a facility"
            : p.Work == StadiumWork.Building ? Estate.EstateBuildings.Describe(p)
            : p.Work == StadiumWork.TrainingGround ? TrainingGround.Description : null;

    /// <summary>Daily, from <see cref="Stadium.Daily"/>: a facility project whose end date has come is finished.</summary>
    internal static void Finish(World world, FacilityProject p)
    {
        p.Status = ProjectStatus.Complete;
        var club = world.Club(p.Club);
        if (p.Facility is not { } key || Catalogue.Current.Find(key) is not { } def) return;
        int level = Math.Min(p.FacilityLevel, def.MaxLevel);
        if (club.Facilities.FirstOrDefault(f => f.Key == def.Key) is { } have) have.Level = Math.Max(have.Level, level);
        else
        {
            club.Facilities.Add(new Facility { Key = def.Key, Level = level });
            var order = Catalogue.Current.Facilities.Select((f, i) => (f.Key, i)).ToDictionary(x => x.Key, x => x.i);
            club.Facilities.Sort((a, b) => order.GetValueOrDefault(a.Key, int.MaxValue).CompareTo(order.GetValueOrDefault(b.Key, int.MaxValue)));
        }
        var done = club.Facilities.First(f => f.Key == def.Key);
        done.Condition = 1;
        Campus.Place(club, def.Key);
        if (p.Section == FacilityMaintenance.Refurbishment)
        {
            Staffing.Notify(world, club.Id, InboxCategory.Finance, $"{def.Name} refurbished", $"The {def.Name.ToLowerInvariant()} is refurbished and as good as new.");
            return;
        }
        done.Built = world.Date;
        string what = Describe(def, level);
        Staffing.Notify(world, club.Id, InboxCategory.Finance, $"{def.Name} finished",
                        $"Work on {what} is finished.", stops: true);
    }

    /// <summary>What the club's facilities cost to run a year, at their current levels and its level of care.</summary>
    public static long UpkeepPerYear(Club club)
        => (long)Math.Round(club.Facilities.Sum(f => Catalogue.Current.Find(f.Key) is { } def && f.Level >= 1 ? def.Level(Math.Min(f.Level, def.MaxLevel)).Upkeep : 0)
                            * FacilityMaintenance.CostFactor(club.Maintenance));

    /// <summary>The staff the club's facilities need, at their current levels.</summary>
    public static int StaffNeeded(Club club)
        => club.Facilities.Sum(f => Catalogue.Current.Find(f.Key) is { } def && f.Level >= 1 ? def.Level(Math.Min(f.Level, def.MaxLevel)).Staff : 0);
}
