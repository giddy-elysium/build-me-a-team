using Clubhouse.Core.Boards;
using Clubhouse.Core.Competition;
using Clubhouse.Core.Domain;

namespace Clubhouse.Core.Simulation;

/// <summary>
/// Season-end processing as a sequence of ledger-guarded steps. Each step has its own key, so running the
/// rollover again (retry, resume after a crash, or a second call) never duplicates payments, movements or fixtures.
/// </summary>
public static class SeasonRollover
{
    public sealed record Summary(int SeasonYear, IReadOnlyList<Honour> Honours);

    public static bool IsSeasonComplete(World world, int seasonYear)
        => world.Fixtures.Where(f => f.SeasonYear == seasonYear).All(f => f.Played);

    public static Summary Run(World world)
    {
        int year = world.SeasonYear;
        if (!IsSeasonComplete(world, year))
            throw new InvalidOperationException($"Season {year} has unplayed fixtures; rollover refused.");

        // Final tables are computed once and reused by every step (ledger guards make re-runs no-ops).
        var finals = world.Competitions.ToDictionary(c => c.Id,
            c => LeagueTable.Build(c, world.Fixtures.Where(f => f.SeasonYear == year && f.Competition == c.Id), world.Seed, year));

        world.Ledger.Run($"rollover:{year}:finalise", () =>
        {
            foreach (var comp in world.Competitions)
            {
                var table = finals[comp.Id];
                var rows = table.Select((r, i) => new SeasonTableRow(r.Club, i + 1, r.Played, r.Won, r.Drawn, r.Lost, r.GoalsFor, r.GoalsAgainst, r.Points)).ToList();
                var top = TopScorer(world, comp);
                world.SeasonRecords.Add(new SeasonRecord(year, comp.Id, rows, top.Id, top.Goals));
                world.Honours.Add(new Honour(year, comp.Id, table[0].Club, HonourKind.Champion));
                world.News.Add($"{year}/{(year + 1) % 100:00}: {world.Club(table[0].Club).Name} are {comp.Name} champions.");
            }
        });

        world.Ledger.Run($"rollover:{year}:merit", () =>
        {
            foreach (var comp in world.Competitions)
            {
                var table = finals[comp.Id];
                for (int i = 0; i < table.Count; i++)
                    world.Post(table[i].Club, FinanceCategory.MeritPayment, comp.Economics.MeritPerPlace * (table.Count - i), $"rollover:{year}:merit");
            }
        });

        // Board season-end review: objective outcomes, rule 3 dismissals, manager reputations (judged in the division just played).
        world.Ledger.Run($"rollover:{year}:board", () => BoardRoom.SeasonEnd(world, finals));

        world.Ledger.Run($"rollover:{year}:movement", () =>
        {
            var moves = new List<(ClubId Club, CompetitionId From, CompetitionId To, HonourKind Kind)>();
            var refused = new List<(ClubId Club, CompetitionId To)>();
            foreach (var rule in world.Movements)
            {
                var upper = finals[rule.Upper]; var lower = finals[rule.Lower];
                foreach (var r in upper.Skip(upper.Count - rule.Relegated)) moves.Add((r.Club, rule.Upper, rule.Lower, HonourKind.Relegated));
                // A club whose ground fails the higher division's entry minimums stays down; the next club goes up instead
                // (if too few qualify, the best of the rest go up all the same).
                int upperTier = world.Competition(rule.Upper).Tier;
                var eligible = lower.Where(r => Clubs.GroundRules.FailsEntry(world, r.Club, upperTier).Count == 0).Take(rule.Promoted).ToList();
                var up = eligible.Concat(lower.Where(r => !eligible.Contains(r))).Take(rule.Promoted).ToList();
                foreach (var r in lower.Take(rule.Promoted).Where(r => !up.Contains(r))) refused.Add((r.Club, rule.Upper));
                foreach (var r in up) moves.Add((r.Club, rule.Lower, rule.Upper, HonourKind.Promoted));
            }
            foreach (var (club, to) in refused)
            {
                var c = world.Club(club);
                var fails = Clubs.GroundRules.FailsEntry(world, club, world.Competition(to).Tier);
                string why = string.Join(", ", fails.Select(f => Clubs.GroundRules.Requirement(f, f.Entry).ToLowerInvariant()));
                world.News.Add($"{c.Name} are refused promotion to {world.Competition(to).Name}: the ground doesn't have {why}.");
                Clubs.Staffing.Notify(world, club, InboxCategory.Board, "Promotion refused",
                    $"The league has refused us promotion to {world.Competition(to).Name}: the ground doesn't have {why}. The next club in the table goes up instead.", stops: true);
            }
            // Apply after computing everything so a club cannot move twice in one rollover.
            foreach (var m in moves)
            {
                world.Competition(m.From).Clubs.Remove(m.Club);
                world.Competition(m.To).Clubs.Add(m.Club);
                world.Club(m.Club).Competition = m.To;
                world.Honours.Add(new Honour(year, m.From, m.Club, m.Kind));
                world.News.Add($"{world.Club(m.Club).Name} {(m.Kind == HonourKind.Promoted ? "promoted to" : "relegated to")} {world.Competition(m.To).Name}.");
            }
            foreach (var comp in world.Competitions)
            {
                comp.Clubs.Sort((a, b) => a.Value.CompareTo(b.Value));
                if (comp.Clubs.Count != comp.Rules.Size)
                    throw new InvalidOperationException($"{comp.Name} has {comp.Clubs.Count} clubs after movement, expected {comp.Rules.Size}.");
            }
        });

        world.Ledger.Run($"rollover:{year}:reputation", () =>
        {
            foreach (var comp in world.Competitions)
            {
                var table = finals[comp.Id];
                for (int i = 0; i < table.Count; i++)
                {
                    var club = world.Club(table[i].Club);
                    var now = world.Competition(club.Competition).Economics;
                    double posBonus = (table.Count / 2.0 - i) * 25;
                    int target = now.ReputationFloor + 1200;
                    club.Reputation = Math.Clamp((int)(club.Reputation + posBonus + (target - club.Reputation) * 0.1), 100, 10_000);
                }
            }
        });

        world.Ledger.Run($"rollover:{year}:budgets", () =>
        {
            foreach (var club in world.Clubs) Economics.SetBudgets(world, club);
        });

        // Every club as it stands at the season's end, for its history (G10b).
        world.Ledger.Run($"rollover:{year}:snapshot", () => Clubs.SeasonSnapshots.Take(world, year));

        foreach (var comp in world.Competitions)
            world.Ledger.Run($"fixtures:{year + 1}:{comp.Id}", () =>
                world.Fixtures.AddRange(FixtureGenerator.Generate(comp, year + 1, world.Seed, world.NextFixtureId)));

        return new Summary(year, world.Honours.Where(h => h.SeasonYear == year).ToList());
    }

    private static (PersonId? Id, int Goals) TopScorer(World world, LeagueCompetition comp)
    {
        Player? best = null;
        foreach (var c in comp.Clubs)
            foreach (var p in world.Squad(c))
                if (best is null || p.Goals > best.Goals) best = p;
        return (best?.Id, best?.Goals ?? 0);
    }

    /// <summary>1 July: the new season begins. Archive last season's fixtures and reset season counters.</summary>
    public static void StartNewSeason(World world)
    {
        int next = world.SeasonYear + 1;
        world.Ledger.Run($"newseason:{next}", () =>
        {
            world.SeasonYear = next;
            // Fixtures of finished seasons move to cold storage (S2: SQLite); summaries live in SeasonRecords.
            world.Fixtures.RemoveAll(f => f.SeasonYear < next);
            foreach (var p in world.Players)
                if (p is not null) { p.Apps = 0; p.Goals = 0; p.SeasonYellows = 0; }
        });
    }
}
