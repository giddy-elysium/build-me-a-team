using Clubhouse.Core.Domain;

namespace Clubhouse.Core.Simulation;

/// <summary>World sanity checks used by the headless benchmark and by long-run acceptance tests.</summary>
public static class Plausibility
{
    public sealed record Snapshot(
        int SeasonYear, int ActivePlayers, int FreeAgents, int MinSquad, int MaxSquad, double AvgAbilityTier1, double AvgAbilityTier3,
        int ClubsInDebt, long MinBalance, long MaxBalance, int ClubsWithoutManager, double GoalsPerGame, IReadOnlyList<string> Problems);

    /// <summary>Checks that apply at any time.</summary>
    public static List<string> Structural(World world)
    {
        var problems = new List<string>();
        foreach (var comp in world.Competitions)
        {
            if (comp.Clubs.Count != comp.Rules.Size) problems.Add($"{comp.Name}: {comp.Clubs.Count} clubs, expected {comp.Rules.Size}");
            if (comp.Clubs.Any(c => world.Club(c).Competition != comp.Id)) problems.Add($"{comp.Name}: club/competition mismatch");
        }
        if (world.Clubs.Select(c => c.Competition).Distinct().Count() != world.Competitions.Count) problems.Add("A division is empty");
        if (world.Competitions.Sum(c => c.Clubs.Count) != world.Clubs.Count) problems.Add("A club is in no division or in two");

        foreach (var g in world.Fixtures.GroupBy(f => (f.SeasonYear, f.Competition)))
        {
            var comp = world.Competition(g.Key.Competition);
            int n = comp.Rules.Size;
            int expected = n * (n - 1) / 2 * comp.Rules.Legs;
            if (g.Count() != expected) problems.Add($"{comp.Name} {g.Key.SeasonYear}: {g.Count()} fixtures, expected {expected}");
            var pairs = g.Select(f => (f.Home, f.Away)).Distinct().Count();
            if (pairs != g.Count()) problems.Add($"{comp.Name} {g.Key.SeasonYear}: duplicate home/away pairing");
        }
        return problems;
    }

    /// <summary>Season-level snapshot (call shortly after the summer window closes).</summary>
    public static Snapshot Take(World world, int initialPopulation, IReadOnlyList<(int Home, int Away)>? lastSeasonScores = null)
    {
        var problems = Structural(world);
        var squads = world.Clubs.Select(c => world.Squad(c.Id).Count).ToList();
        int active = world.ActivePlayers.Count();
        int free = world.ActivePlayers.Count(p => p.Club is null);
        int minSquad = squads.Min(), maxSquad = squads.Max();
        if (minSquad < 18) problems.Add($"Smallest squad has {minSquad} players (< 18)");
        if (maxSquad > 40) problems.Add($"Largest squad has {maxSquad} players (> 40)");
        double drift = (active - initialPopulation) / (double)initialPopulation;
        if (Math.Abs(drift) > 0.25) problems.Add($"Player population drifted {drift:+0%;-0%} (limit ±25%)");
        foreach (var club in world.Clubs)
        {
            long revenue = Economics.ProjectedSeasonRevenue(club, world.Competition(club.Competition));
            if (club.Balance < -revenue) problems.Add($"{club.Name} debt {club.Balance:N0} exceeds a season's revenue ({revenue:N0})");
        }
        int noManager = world.Clubs.Count(c => c.Manager is null);
        if (noManager > 0) problems.Add($"{noManager} clubs without a manager");

        double AvgAbility(int tier) => world.Clubs.Where(c => world.Competition(c.Competition).Tier == tier)
            .Select(c => world.Squad(c.Id).OrderByDescending(p => p.Ability).Take(11).DefaultIfEmpty().Average(p => p?.Ability ?? 0)).Average();

        double gpg = lastSeasonScores is { Count: > 0 } s ? s.Average(x => x.Home + x.Away) : double.NaN;
        if (!double.IsNaN(gpg) && (gpg < 2.0 || gpg > 3.4)) problems.Add($"Goals per game {gpg:0.00} outside 2.0–3.4");
        double t1 = AvgAbility(1), t3 = AvgAbility(world.Competitions.Max(c => c.Tier));
        if (t1 <= t3) problems.Add($"Top tier XI ability ({t1:0.0}) not above bottom tier ({t3:0.0})");

        return new Snapshot(world.SeasonYear, active, free, minSquad, maxSquad, t1, t3,
            world.Clubs.Count(c => c.Balance < 0), world.Clubs.Min(c => c.Balance), world.Clubs.Max(c => c.Balance), noManager, gpg, problems);
    }
}
