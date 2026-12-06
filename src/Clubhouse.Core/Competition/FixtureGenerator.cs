using Clubhouse.Core.Domain;
using Clubhouse.Core.Random;

namespace Clubhouse.Core.Competition;

public static class FixtureGenerator
{
    /// <summary>
    /// Circle-method round robin (Legs times), shuffled with a seed derived from (world seed, season, competition),
    /// placed on Saturdays with midweek (Tuesday) rounds inserted when there are more rounds than weekends.
    /// </summary>
    public static List<Fixture> Generate(LeagueCompetition comp, int seasonYear, ulong worldSeed, Func<FixtureId> nextId)
    {
        var rules = comp.Rules;
        var rng = Rng.For(worldSeed, "fixtures", seasonYear, comp.Id.Value);
        var teams = comp.Clubs.ToList();
        if (teams.Count % 2 != 0) throw new InvalidOperationException($"{comp.Name}: odd club count {teams.Count} not supported in M1.");
        rng.Shuffle(teams);

        int n = teams.Count;
        var singleLeg = new List<List<(ClubId Home, ClubId Away)>>();
        var rot = teams.ToArray();
        for (int r = 0; r < n - 1; r++)
        {
            var round = new List<(ClubId, ClubId)>();
            for (int i = 0; i < n / 2; i++)
            {
                ClubId a = rot[i], b = rot[n - 1 - i];
                // Fixed team alternates by round; others alternate by pair index and round parity.
                bool aHome = i == 0 ? r % 2 == 0 : (i + r) % 2 == 1;
                round.Add(aHome ? (a, b) : (b, a));
            }
            singleLeg.Add(round);
            // rotate all but the first element
            var last = rot[n - 1];
            Array.Copy(rot, 1, rot, 2, n - 2);
            rot[1] = last;
        }

        var rounds = new List<List<(ClubId Home, ClubId Away)>>();
        for (int leg = 0; leg < rules.Legs; leg++)
            foreach (var round in singleLeg)
                rounds.Add(leg % 2 == 0 ? round : round.Select(m => (m.Away, m.Home)).ToList());

        var dates = MatchDates(rules, seasonYear, rounds.Count);
        var fixtures = new List<Fixture>(rounds.Count * n / 2);
        for (int r = 0; r < rounds.Count; r++)
            foreach (var (home, away) in rounds[r])
                fixtures.Add(new Fixture
                {
                    Id = nextId(), Competition = comp.Id, SeasonYear = seasonYear, Round = r + 1,
                    Date = dates[r], Home = home, Away = away,
                });
        return fixtures;
    }

    public static List<DateOnly> MatchDates(CompetitionRules rules, int seasonYear, int roundCount)
    {
        var start = new DateOnly(seasonYear, rules.SeasonStartMonth, rules.SeasonStartDay);
        while (start.DayOfWeek != DayOfWeek.Saturday) start = start.AddDays(1);
        var end = new DateOnly(seasonYear + 1, rules.SeasonEndMonth, rules.SeasonEndDay);

        var saturdays = new List<DateOnly>();
        for (var d = start; d <= end; d = d.AddDays(7)) saturdays.Add(d);

        if (saturdays.Count >= roundCount)
        {
            // Spread rounds evenly across available Saturdays, always including the last one.
            var picked = new List<DateOnly>(roundCount);
            for (int i = 0; i < roundCount; i++)
            {
                int idx = roundCount == 1 ? 0 : (int)Math.Round(i * (saturdays.Count - 1) / (double)(roundCount - 1));
                picked.Add(saturdays[idx]);
            }
            return picked;
        }

        // Need midweek rounds: put Tuesdays after evenly spaced Saturdays (avoiding the first two weeks).
        int midweeks = roundCount - saturdays.Count;
        var midweekAfter = new HashSet<int>();
        int span = saturdays.Count - 3;
        for (int i = 0; i < midweeks; i++)
            midweekAfter.Add(2 + (int)Math.Floor((i + 0.5) * span / midweeks));
        if (midweekAfter.Count != midweeks) throw new InvalidOperationException("Season too short for the number of rounds.");

        var dates = new List<DateOnly>(roundCount);
        for (int i = 0; i < saturdays.Count; i++)
        {
            dates.Add(saturdays[i]);
            if (midweekAfter.Contains(i)) dates.Add(saturdays[i].AddDays(3));
        }
        return dates;
    }
}
