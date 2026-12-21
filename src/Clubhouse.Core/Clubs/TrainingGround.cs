using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Core.Clubs;

/// <summary>
/// A training ground of the club's own, away from the stadium. At the stadium there is only room for the training
/// centre's and academy's facilities up to a point (each facility's <see cref="FacilityDef.SiteLimit"/>); a training
/// ground lifts that limit. It is bought and built as one project, approved by the board above the manager's authority,
/// and costs upkeep every month once open.
/// </summary>
/// <remarks>
/// Grounds that start with more than the stadium has room for (the higher divisions') start with a training ground,
/// opened before the game began (<see cref="Founded"/>).
/// </remarks>
public static class TrainingGround
{
    /// <summary>When the training grounds clubs start with were opened: before the game began.</summary>
    public static readonly DateOnly Founded = new(2000, 7, 1);

    /// <summary>Days to buy the land and build it.</summary>
    public const int Days = 300;

    /// <summary>Upkeep a year once open: the grounds, the buildings and the people who run them.</summary>
    public const long UpkeepPerYear = 120_000;

    /// <summary>What buying the land and building a training ground costs in a division (1 = top): land is dearer higher up.</summary>
    public static long Cost(int tier) => tier switch { 1 => 8_000_000, 2 => 3_000_000, _ => 1_200_000 };

    /// <summary>Whether the club has facilities beyond what the stadium has room for, so it must have a training ground.</summary>
    public static bool NeedsOne(Club club)
        => club.Facilities.Any(f => Catalogue.Current.Find(f.Key) is { SiteLimit: > 0 } def && f.Level > def.SiteLimit);

    /// <summary>The club's training ground project under way, or scheduled to start, if there is one.</summary>
    public static FacilityProject? Building(World world, ClubId club)
        => world.Projects.FirstOrDefault(p => p.Club == club && p.Booked && p.Work == StadiumWork.TrainingGround);

    /// <summary>The club's training ground upkeep a year: nothing without one.</summary>
    public static long Upkeep(Club club) => club.TrainingGround is null ? 0 : UpkeepPerYear;

    /// <summary>Why the club can't start a training ground now, or null if it can.</summary>
    public static string? CantBuild(World world, ClubId clubId)
    {
        if (CantPropose(world, clubId) is { } why) return why;
        var club = world.Club(clubId);
        long cost = Cost(world.Tier(clubId));
        if (cost > club.Balance) return $"It costs £{cost:N0}; the club has £{club.Balance:N0}.";
        return null;
    }

    /// <summary>Why a training ground can't even be proposed (the club has one, or one is booked), or null.</summary>
    public static string? CantPropose(World world, ClubId clubId)
    {
        var club = world.Club(clubId);
        if (club.TrainingGround is { } opened) return $"The club has had a training ground of its own since {opened:yyyy}.";
        if (Building(world, clubId) is { } p)
            return p.Status == ProjectStatus.Scheduled
                ? $"The training ground is planned, to start on {p.Start:d MMM yyyy}."
                : $"The training ground is being built, ready on {p.End:d MMM yyyy}.";
        return null;
    }

    /// <summary>
    /// Start a training ground: paid now; approved by the board above the manager's authority. Computer-run clubs decide
    /// for themselves (<paramref name="board"/> false) and stay out of the news.
    /// </summary>
    public static CommandResult Build(World world, ClubId clubId, bool board = true, ProjectTerms terms = default)
    {
        if ((terms.Propose ? CantPropose(world, clubId) : CantBuild(world, clubId)) is { } why) return CommandResult.Fail(why);
        if (Projects.CantSchedule(world, terms) is { } when) return CommandResult.Fail(when);
        var club = world.Club(clubId);
        long cost = Cost(world.Tier(clubId));
        if (terms.Propose) return Projects.Propose(world, Project(world, clubId, cost, terms), terms);
        string approval = "";
        if (board && cost > Stadium.Authority(world.Tier(clubId)))
        {
            var (ok, reason) = Stadium.BoardDecision(world, clubId, cost);
            if (!ok) return CommandResult.Fail(reason);
            approval = " " + reason;
        }
        var project = Project(world, clubId, cost, terms);
        Projects.Commit(world, project, terms, () =>
        {
            if (board) world.News.Add($"{world.Date:d MMM yyyy}: {club.Name} buy land for a training ground of their own (£{cost:N0}).");
        });
        if (project.Status == ProjectStatus.Scheduled)
            return CommandResult.Success($"The training ground is planned to start on {project.Start:d MMM yyyy}: £{cost:N0}, ready by {project.End:d MMM yyyy}.{Stadium.Paying(terms)}{approval}");
        return CommandResult.Success($"Work on the training ground starts: £{cost:N0}, ready by {world.Date.AddDays(Days):d MMM yyyy}.{Stadium.Paying(terms)}{approval}");
    }

    static FacilityProject Project(World world, ClubId clubId, long cost, ProjectTerms terms) => new()
    {
        Id = Projects.NewId(world, terms), Club = clubId, Stand = StandSide.West, Work = StadiumWork.TrainingGround, Cost = cost, AddedSeats = 0, ClosedSeats = 0,
        Start = world.Date, End = world.Date.AddDays(Days), Status = ProjectStatus.InProgress,
    };

    /// <summary>What a training ground project builds, in words.</summary>
    public const string Description = "a training ground of the club's own";

    /// <summary>Daily, from <see cref="Stadium.Daily"/>: the training ground is finished and open.</summary>
    internal static void Finish(World world, FacilityProject p)
    {
        p.Status = ProjectStatus.Complete;
        var club = world.Club(p.Club);
        club.TrainingGround ??= world.Date;
        Campus.Relocate(world, club);
        Staffing.Notify(world, club.Id, InboxCategory.Finance, "Training ground open",
            "The club's own training ground is finished. The training centre and academy have room to grow beyond what fitted at the stadium.", stops: true);
    }

    /// <summary>
    /// Each summer, a computer-run club in the top two divisions that has outgrown the stadium's room buys a training
    /// ground when it can easily afford one (three times its cost in the bank).
    /// </summary>
    internal static void AiBuild(World world, Club club)
    {
        int tier = world.Tier(club.Id);
        if (tier > 2 || club.TrainingGround is not null || Building(world, club.Id) is not null) return;
        if (club.Balance < 3 * Cost(tier)) return;
        bool outgrown = Catalogue.Current.Facilities.Any(def => def.SiteLimit > 0 && StadiumFacilities.LevelOf(club, def.Key) >= def.SiteLimit);
        if (outgrown) Build(world, club.Id, board: false);
    }
}
