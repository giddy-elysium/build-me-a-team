using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Core.Clubs;

/// <summary>
/// The youth academy: its facilities, the standard the league grades it at, and what they do for the March intake.
/// Better facilities bring better young players, from further away, and keep the best of them from going elsewhere; as
/// with training, each only shifts the odds the intake already rolls.
/// </summary>
/// <remarks>
/// <para><b>Quality</b> raises every prospect's level. <b>Reach</b> (scouting, boarding) brings an extra prospect now and
/// then and makes an exceptional one likelier. <b>Retention</b> (coaching, the building, education and welfare) keeps
/// the intake's best prospect, whom a club with a better academy may otherwise take.</para>
/// <para>Each is measured against a typical second-division academy (see <see cref="ChannelCurve"/>), and the academy's
/// facilities need a head of youth development: without one they give <see cref="ChannelCurve.Unstaffed"/> of their
/// effect.</para>
/// <para>The academy's <b>grade</b> is the best standard in <see cref="Catalogue.AcademyGrades"/> whose facility levels
/// (and head of youth) it has; higher grades add prospects and lift the whole intake.</para>
/// </remarks>
public static class Academy
{
    public static IReadOnlyList<(string Key, string Name)> Categories => Catalogue.AcademyCategories;

    public static readonly ChannelCurve.Spec Quality = new("youth.intake.quality", 0.9, StaffRole.HeadOfYouth, "head of youth development");
    public static readonly ChannelCurve.Spec Reach = new("youth.intake.reach", 1.2, StaffRole.HeadOfYouth, "head of youth development");
    public static readonly ChannelCurve.Spec Retention = new("youth.retention", 0.8, StaffRole.HeadOfYouth, "head of youth development");

    /// <summary>Levels a prospect gains for each point of quality above the typical academy's.</summary>
    public const double LevelPerQuality = 5;

    /// <summary>The chance of an exceptional prospect (more potential) at a typical academy.</summary>
    public const double GemChance = 0.05;

    /// <summary>The chance a typical academy loses its best prospect to a better one.</summary>
    public const double LeaveChance = 0.15;

    /// <summary>The potential at which a prospect is worth another club's while.</summary>
    public const double SoughtAfter = 14;

    /// <summary>The standard the academy meets: the best grade whose facility levels (and head of youth) it has.</summary>
    public static AcademyGrade? Grade(World world, ClubId club)
    {
        var c = world.Club(club);
        bool head = c.StaffIn(StaffRole.HeadOfYouth) is not null;
        return Catalogue.Current.AcademyGrades.FirstOrDefault(g => (!g.NeedsHead || head) && Missing(c, g).Count == 0);
    }

    /// <summary>
    /// What closing the gap to a grade takes, requirement by requirement, in the grade's order: each facility it needs,
    /// the level it has (counting a level already being built), the cost of the levels still to build, and when the last
    /// of them would be ready if each were built one after another starting today (or when the level under way is
    /// finished). <c>Blocked</c> says why a level can't be built yet: no room at the stadium, or another facility first.
    /// Requirements already met are listed too, with nothing to pay.
    /// </summary>
    public static List<GradeStep> Gap(World world, ClubId id, AcademyGrade grade)
    {
        var club = world.Club(id);
        var steps = new List<GradeStep>();
        foreach (var n in grade.Needs)
        {
            if (Catalogue.Current.Find(n.Key) is not { } def) continue;
            int have = StadiumFacilities.LevelOf(club, def.Key), from = have;
            var start = world.Date;
            if (StadiumFacilities.Building(world, id, def.Key) is { } work && work.Section != FacilityMaintenance.Refurbishment && work.FacilityLevel > have)
            {
                from = work.FacilityLevel;
                start = work.End;
            }
            long cost = 0;
            int days = 0;
            string? blocked = null;
            for (int level = from + 1; level <= Math.Min(n.Level, def.MaxLevel); level++)
            {
                var l = def.Level(level);
                cost += l.Cost;
                days += l.Days;
                if (blocked is null && def.SiteLimit > 0 && level > def.SiteLimit && club.TrainingGround is null)
                    blocked = $"Level {level} needs a training ground of the club's own.";
                foreach (var need in l.Needs)
                    if (blocked is null && StadiumFacilities.LevelOf(club, need.Key) < need.Level
                        && !grade.Needs.Any(g => g.Key == need.Key && g.Level >= need.Level))
                        blocked = $"Level {level} needs {Catalogue.Current.Facility(need.Key).Name.ToLowerInvariant()} at level {need.Level} first.";
            }
            steps.Add(new GradeStep(def, n.Level, have, from, cost, have >= n.Level ? null : start.AddDays(days), blocked));
        }
        return steps;
    }

    /// <summary>What the club's academy lacks for a grade: each facility below the level it needs, with the level it has.</summary>
    public static List<(FacilityDef Def, int Need, int Have)> Missing(Club club, AcademyGrade grade)
    {
        var missing = new List<(FacilityDef, int, int)>();
        foreach (var n in grade.Needs)
            if (Catalogue.Current.Find(n.Key) is { } def && StadiumFacilities.LevelOf(club, def.Key) is var have && have < n.Level)
                missing.Add((def, n.Level, have));
        return missing;
    }

    /// <summary>Added to the level of every prospect in the club's intake: its quality against a typical academy, and its grade.</summary>
    public static double LevelBonus(World world, ClubId club)
        => LevelPerQuality * ChannelCurve.Gain(world, club, Quality) + (Grade(world, club)?.Level ?? 0);

    /// <summary>Prospects the academy's grade adds to each intake.</summary>
    public static int GradeProspects(World world, ClubId club) => Grade(world, club)?.Prospects ?? 0;

    /// <summary>The chance of one more prospect than usual, from reach above a typical academy's.</summary>
    public static double ExtraProspectChance(World world, ClubId club) => Math.Clamp(ChannelCurve.Gain(world, club, Reach), 0, 0.6);

    /// <summary>The chance a prospect is exceptional.</summary>
    public static double ExceptionalChance(World world, ClubId club)
        => Math.Clamp(GemChance * (1 + 2 * ChannelCurve.Gain(world, club, Reach)), 0.02, 0.15);

    /// <summary>The chance the intake's best prospect goes to a better academy, if one wants them.</summary>
    public static double LoseBestChance(World world, ClubId club)
        => Math.Clamp(LeaveChance - ChannelCurve.Gain(world, club, Retention), 0.02, 0.4);

    /// <summary>How far the academy's scouts look, in miles.</summary>
    public static int ReachMiles(World world, ClubId club) => (int)Math.Round(10 + 90 * ChannelCurve.Share(world, club, Reach));

    /// <summary>The academy's rating, 0..100: its quality, reach and retention against the most the catalogue can give.</summary>
    public static int Rating(World world, ClubId club)
        => (int)Math.Round(100 * (0.4 * ChannelCurve.Share(world, club, Quality) + 0.3 * ChannelCurve.Share(world, club, Reach)
                                  + 0.3 * ChannelCurve.Share(world, club, Retention)));

    /// <summary>
    /// Where a club's best prospect could go instead: the club with the best-rated academy in a higher division (or, for
    /// a top-division club, the best-rated academy that is better than its own), or null if no academy is better.
    /// </summary>
    public static ClubId? Suitor(World world, ClubId club, IReadOnlyDictionary<ClubId, int> ratings)
    {
        int tier = world.Tier(club), mine = ratings[club];
        ClubId? best = null;
        int bestRating = mine;
        foreach (var c in world.Clubs)
        {
            if (c.Id == club) continue;
            int t = world.Tier(c.Id);
            if (t > tier || (t == tier && tier != 1)) continue;
            if (ratings[c.Id] > bestRating) { best = c.Id; bestRating = ratings[c.Id]; }
        }
        return best;
    }
}

/// <summary>
/// One requirement of an academy grade and what meeting it takes: the facility, the level needed, the level it has, the
/// level it will have once work under way is done, the cost of the rest, when it would be ready, and what stands in the way.
/// </summary>
public sealed record GradeStep(FacilityDef Def, int Need, int Have, int Building, long Cost, DateOnly? Ready, string? Blocked)
{
    public bool Met => Have >= Need;
    /// <summary>Levels still to go, counting those being built.</summary>
    public int Upgrades => Math.Max(0, Need - Have);
}
