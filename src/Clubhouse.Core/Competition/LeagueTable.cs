using Clubhouse.Core.Domain;
using Clubhouse.Core.Random;

namespace Clubhouse.Core.Competition;

public sealed class TableRow
{
    public required ClubId Club { get; init; }
    public int Played, Won, Drawn, Lost, GoalsFor, GoalsAgainst, AwayGoals, Points;
    public int GoalDifference => GoalsFor - GoalsAgainst;
}

/// <summary>
/// League tables are always derived from results (never edited directly), so a table can be rebuilt at any time.
/// </summary>
public static class LeagueTable
{
    public static List<TableRow> Build(LeagueCompetition comp, IEnumerable<Fixture> seasonFixtures, ulong worldSeed, int seasonYear,
                                       IReadOnlyList<ClubId>? clubs = null)
    {
        var rules = comp.Rules;
        var played = seasonFixtures.Where(f => f.Played && f.Competition == comp.Id).ToList();
        var rows = (clubs ?? comp.Clubs).ToDictionary(c => c, c => new TableRow { Club = c });

        foreach (var f in played)
        {
            if (!rows.TryGetValue(f.Home, out var h) || !rows.TryGetValue(f.Away, out var a)) continue;
            Apply(h, f.HomeGoals, f.AwayGoals, rules, away: false);
            Apply(a, f.AwayGoals, f.HomeGoals, rules, away: true);
        }

        var list = rows.Values.ToList();
        list.Sort((x, y) => Compare(x, y, rules, played, worldSeed, seasonYear, list));
        return list;
    }

    private static void Apply(TableRow r, int gf, int ga, CompetitionRules rules, bool away)
    {
        r.Played++; r.GoalsFor += gf; r.GoalsAgainst += ga;
        if (away) r.AwayGoals += gf;
        if (gf > ga) { r.Won++; r.Points += rules.PointsWin; }
        else if (gf == ga) { r.Drawn++; r.Points += rules.PointsDraw; }
        else { r.Lost++; r.Points += rules.PointsLoss; }
    }

    private static int Compare(TableRow x, TableRow y, CompetitionRules rules, List<Fixture> played, ulong seed, int season, List<TableRow> all)
    {
        foreach (var tb in rules.TieBreakers)
        {
            int c = tb switch
            {
                TieBreaker.Points => y.Points.CompareTo(x.Points),
                TieBreaker.GoalDifference => y.GoalDifference.CompareTo(x.GoalDifference),
                TieBreaker.GoalsFor => y.GoalsFor.CompareTo(x.GoalsFor),
                TieBreaker.HeadToHeadPoints => HeadToHead(x, y, rules, played, all).pts,
                TieBreaker.HeadToHeadGoalDifference => HeadToHead(x, y, rules, played, all).gd,
                TieBreaker.AwayGoals => y.AwayGoals.CompareTo(x.AwayGoals),
                TieBreaker.Lots => Lots(x.Club, seed, season).CompareTo(Lots(y.Club, seed, season)),
                _ => 0,
            };
            if (c != 0) return c;
        }
        return x.Club.Value.CompareTo(y.Club.Value);
    }

    /// <summary>Head-to-head among all clubs level on points with x and y (mini-league).</summary>
    private static (int pts, int gd) HeadToHead(TableRow x, TableRow y, CompetitionRules rules, List<Fixture> played, List<TableRow> all)
    {
        if (x.Points != y.Points) return (0, 0);
        var group = all.Where(r => r.Points == x.Points).Select(r => r.Club).ToHashSet();
        int xp = 0, yp = 0, xgd = 0, ygd = 0;
        foreach (var f in played)
        {
            if (!group.Contains(f.Home) || !group.Contains(f.Away)) continue;
            Accumulate(f, x.Club, rules, ref xp, ref xgd);
            Accumulate(f, y.Club, rules, ref yp, ref ygd);
        }
        return (yp.CompareTo(xp), ygd.CompareTo(xgd));
    }

    private static void Accumulate(Fixture f, ClubId club, CompetitionRules rules, ref int pts, ref int gd)
    {
        int gf, ga;
        if (f.Home == club) { gf = f.HomeGoals; ga = f.AwayGoals; }
        else if (f.Away == club) { gf = f.AwayGoals; ga = f.HomeGoals; }
        else return;
        gd += gf - ga;
        pts += gf > ga ? rules.PointsWin : gf == ga ? rules.PointsDraw : rules.PointsLoss;
    }

    /// <summary>Deterministic "drawing of lots" so a recomputed table always orders the same way.</summary>
    public static ulong Lots(ClubId club, ulong seed, int season) => Rng.Mix(seed, 0x4C4F5453UL, (ulong)season, (ulong)club.Value);
}
