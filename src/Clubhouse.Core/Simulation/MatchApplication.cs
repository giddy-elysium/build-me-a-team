using Clubhouse.Core.Competition;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Match;
using Clubhouse.Core.Random;

namespace Clubhouse.Core.Simulation;

/// <summary>
/// Applies a finished match to the world. Everything here derives from the single event stream
/// (plus physical end-of-match fitness), so table, stats, bans and injuries agree with the commentary.
/// </summary>
public static class MatchApplication
{
    public static void Apply(World world, Fixture fixture, MatchResult result)
    {
        var comp = world.Competition(fixture.Competition);
        fixture.Result = result;
        fixture.HomeGoals = result.HomeGoals;
        fixture.AwayGoals = result.AwayGoals;
        fixture.Played = true;

        // Gate receipts for the home club (seeded noise so replays match).
        var home = world.Club(fixture.Home);
        var rng = Rng.For(world.Seed, "gate", fixture.Id.Value);
        fixture.Attendance = Economics.Attendance(home, comp, 0.9 + rng.NextDouble() * 0.2);
        world.Post(home.Id, FinanceCategory.GateReceipts, fixture.Attendance * comp.Economics.TicketPrice, $"gate:{fixture.Id}");

        ServeExistingBans(world, result);
        ApplyAppearancesAndGoals(world, result);
        Discipline(world, comp.Rules, result);
        Medical(world, result, club => Clubs.Staffing.RecoveryMultiplier(world, club));

        foreach (var (id, fit) in result.FinalFitness) world.Player(id).Fitness = fit;

        int diff = result.HomeGoals - result.AwayGoals;
        AdjustMorale(world, result.Home, Math.Sign(diff));
        AdjustMorale(world, result.Away, -Math.Sign(diff));
    }

    /// <summary>Players already banned before this match have now served one match of it.</summary>
    private static void ServeExistingBans(World world, MatchResult r)
    {
        foreach (var club in new[] { r.Home, r.Away })
            foreach (var p in world.Squad(club))
                if (p.BanMatches > 0) p.BanMatches--;
    }

    private static void ApplyAppearancesAndGoals(World world, MatchResult r)
    {
        foreach (var p in r.HomeSheet.Starters.Concat(r.AwaySheet.Starters)) p.Apps++;
        foreach (var e in r.Events)
        {
            if (e.Kind == MatchEventKind.Substitution && e.Player is { } on) world.Player(on).Apps++;
            if (e.Kind == MatchEventKind.Goal && e.Player is { } scorer) world.Player(scorer).Goals++;
        }
    }

    public static void Discipline(World world, CompetitionRules rules, MatchResult r)
    {
        foreach (var e in r.Events)
        {
            if (e.Player is not { } pid) continue;
            var p = world.Player(pid);
            switch (e.Kind)
            {
                case MatchEventKind.YellowCard:
                    p.SeasonYellows++;
                    if (p.SeasonYellows % rules.YellowBanThreshold == 0) p.BanMatches += p.SeasonYellows / rules.YellowBanThreshold;
                    break;
                case MatchEventKind.SecondYellow:
                    p.BanMatches += rules.RedCardBan;
                    break;
                case MatchEventKind.RedCard:
                    p.BanMatches += e.Detail == "violent conduct" ? rules.ViolentConductBan : rules.RedCardBan;
                    break;
            }
        }
    }

    /// <param name="recoveryMultiplier">Lay-off multiplier per club (the medical department); 1.0 when null.</param>
    public static void Medical(World world, MatchResult r, Func<ClubId, double>? recoveryMultiplier = null)
    {
        foreach (var e in r.Events)
        {
            if (e.Kind != MatchEventKind.Injury || e.Player is not { } pid) continue;
            int days = int.Parse(e.Detail!.Split('|')[0]);
            var club = e.Side == 0 ? r.Home : r.Away;
            var until = world.Date.AddDays((int)Math.Ceiling(days * (recoveryMultiplier?.Invoke(club) ?? 1.0)));
            var p = world.Player(pid);
            if (p.InjuredUntil is null || p.InjuredUntil < until) p.InjuredUntil = until;
        }
    }

    private static void AdjustMorale(World world, ClubId club, int outcome)
    {
        foreach (var p in world.Squad(club)) p.Morale = Math.Clamp(p.Morale + outcome * 4, 5, 95);
    }
}
