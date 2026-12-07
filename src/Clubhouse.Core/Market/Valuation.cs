using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Random;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Core.Market;

/// <summary>What players are worth, what selling clubs ask, and whether a player will move.</summary>
public static class Valuation
{
    /// <summary>
    /// Market value: exponential in ability (young players are valued partly on potential), scaled by age and by
    /// how long the contract has left. Rounded to £5,000.
    /// </summary>
    public static long Value(World world, Player p)
    {
        int age = p.Age(world.Date);
        double ability = age <= 23 ? Math.Max(p.Ability, (p.Ability + p.Potential) / 2) : p.Ability;
        double value = 60_000 * Math.Pow(1.6, ability - 6);
        value *= age <= 23 ? 1.2 : age <= 28 ? 1.0 : age <= 30 ? 0.7 : age <= 32 ? 0.45 : 0.25;
        var c = world.ActiveContract(p.Id);
        double years = c is null ? 0 : (c.End.DayNumber - world.Date.DayNumber) / 365.25;
        value *= Math.Clamp(0.35 + years * 0.3, 0.35, 1.0);
        return Math.Max(5_000, (long)Math.Round(value / 5_000) * 5_000);
    }

    /// <summary>A key player: one of the club's three best by ability.</summary>
    public static bool IsKey(World world, Player p)
        => world.ContractClub(p) is { } club
           && world.ContractedPlayers(club).OrderByDescending(x => x.Ability).ThenBy(x => x.Id.Value).Take(3).Any(x => x.Id == p.Id);

    /// <summary>The fee the selling club wants: more for key players, less for listed players or when in debt.</summary>
    public static long AskingPrice(World world, Player p)
    {
        double factor = IsKey(world, p) ? 1.6 : p.Listed ? 0.8 : 1.15;
        if (world.ContractClub(p) is { } club && world.Club(club).Balance < 0) factor *= 0.85;
        return Math.Max(5_000, (long)Math.Round(Value(world, p) * factor / 5_000) * 5_000);
    }

    /// <summary>A player refuses to drop to a lower division when clearly too good for it.</summary>
    public static bool WillingToJoin(World world, Player p, ClubId buyer)
    {
        if (world.ContractClub(p) is not { } current) return true;
        var to = world.Competition(world.Club(buyer).Competition);
        int fromTier = world.Tier(current);
        double level = to.Level > 0 ? to.Level : Economics.TierLevel(to.Tier);
        return to.Tier <= fromTier || p.Ability <= level + 1.5;
    }
}

/// <summary>Scouting: how well a club can judge players it doesn't own depends on its chief scout.</summary>
public static class Scouting
{
    public sealed record Estimate(double Ability, double Potential, double Confidence);

    /// <summary>Standard deviation of the estimate error: about 3.4 with no scout, 2.2 at quality 10, 0.6 at 18.</summary>
    public static double ErrorSd(double scoutQuality) => (21 - scoutQuality) / 5;

    /// <summary>
    /// The club's estimate of a player. Exact for its own players. Otherwise a stable per-season error
    /// (the same report every time it is asked), scaled by the chief scout's judging.
    /// </summary>
    public static Estimate Judge(World world, ClubId observer, Player p)
    {
        if (world.ContractClub(p) == observer) return new(p.Ability, p.Potential, 1);
        double q = Staffing.Quality(world, observer, StaffRole.ChiefScout);
        var rng = Rng.For(world.Seed, "scout", observer.Value, (long)p.Id.Value << 16 | (uint)world.SeasonYear);
        double sd = ErrorSd(q);
        return new(Math.Clamp(p.Ability + rng.NextGaussian() * sd, 1, 20), Math.Clamp(p.Potential + rng.NextGaussian() * sd * 1.3, 1, 20), q / 20);
    }
}
