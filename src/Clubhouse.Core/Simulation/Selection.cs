using Clubhouse.Core.Domain;
using Clubhouse.Core.Match;

namespace Clubhouse.Core.Simulation;

/// <summary>Team selection used by AI clubs (and, later, by the player's delegated assistant).</summary>
public static class Selection
{
    /// <param name="fitnessWeight">How much fitness counts against ability (0..1). Poor assistants weigh it too little.</param>
    public static TeamSheet Pick(World world, Club club, DateOnly date, int benchSize = 7, double fitnessWeight = 0.4)
    {
        var available = world.Squad(club.Id).Where(p => p.IsAvailable(date)).ToList();
        var (df, mf, fw) = club.Tactic.Shape;
        var chosen = new HashSet<PersonId>();
        var starters = new List<Player>(11);

        double Score(Player p) => p.Ability * (1 - fitnessWeight + fitnessWeight * p.Fitness / 100.0);

        void Take(Position pos, int count)
        {
            int added = 0;
            foreach (var p in available.Where(p => p.Position == pos && !chosen.Contains(p.Id))
                                       .OrderByDescending(Score).ThenBy(p => p.Id.Value).Take(count).ToList())
            {
                starters.Add(p); chosen.Add(p.Id); added++;
            }
            // Fill shortages out of position (never with a goalkeeper outfield).
            for (int i = added; i < count; i++)
            {
                var fill = available.Where(p => !chosen.Contains(p.Id) && (pos == Position.GK || p.Position != Position.GK))
                                    .OrderByDescending(Score).ThenBy(p => p.Id.Value).FirstOrDefault();
                if (fill is null) return;
                starters.Add(fill); chosen.Add(fill.Id);
            }
        }

        Take(Position.GK, 1); Take(Position.DF, df); Take(Position.MF, mf); Take(Position.FW, fw);

        var bench = new List<Player>(benchSize);
        var gk = available.Where(p => p.Position == Position.GK && !chosen.Contains(p.Id)).OrderByDescending(Score).FirstOrDefault();
        if (gk is not null) { bench.Add(gk); chosen.Add(gk.Id); }
        bench.AddRange(available.Where(p => !chosen.Contains(p.Id) && p.Position != Position.GK)
                                .OrderByDescending(Score).ThenBy(p => p.Id.Value).Take(benchSize - bench.Count));
        return new TeamSheet(club.Id, club.Tactic, starters, bench);
    }
}
