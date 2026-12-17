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
        var gate = Economics.Gate(home, comp, 0.9 + rng.NextDouble() * 0.2);
        fixture.Attendance = gate.Attendance;
        world.Post(home.Id, FinanceCategory.GateReceipts, gate.Receipts, $"gate:{fixture.Id}");
        if (gate.Spending > 0) world.Post(home.Id, FinanceCategory.MatchdaySpending, gate.Spending, $"spend:{fixture.Id}");

        ServeExistingBans(world, result);
        ApplyAppearancesAndGoals(world, result);
        Discipline(world, comp.Rules, result);
        Medical(world, result, club => Clubs.Staffing.RecoveryMultiplier(world, club) * Clubs.TrainingCentre.RecoveryFactor(world, club));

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
        Records(world, r);
    }

    /// <summary>
    /// Add the match to each player's record at their club this season: an appearance, a start, minutes (from kick-off
    /// or coming on, to the final whistle, going off or a red card), goals, and a clean sheet for the goalkeeper who
    /// played longest when the side kept one.
    /// </summary>
    private static void Records(World world, MatchResult r)
    {
        const int FullTime = 90;
        var played = new Dictionary<int, (int Side, int From, int To, bool Started)>();
        TeamSheet[] sheets = [r.HomeSheet, r.AwaySheet];
        for (int side = 0; side < 2; side++)
            foreach (var p in sheets[side].Starters) played[p.Id.Value] = (side, 0, FullTime, true);
        foreach (var e in r.Events)
        {
            int minute = Math.Min(FullTime, (int)e.Minute);
            switch (e.Kind)
            {
                case MatchEventKind.Substitution:
                    if (e.Other is { } off && played.TryGetValue(off.Value, out var o)) played[off.Value] = o with { To = minute };
                    if (e.Player is { } on && e.Side is 0 or 1) played[on.Value] = (e.Side, minute, FullTime, false);
                    break;
                case MatchEventKind.RedCard or MatchEventKind.SecondYellow when e.Player is { } sent && played.TryGetValue(sent.Value, out var s):
                    played[sent.Value] = s with { To = minute };
                    break;
            }
        }

        int season = world.SeasonYear;
        foreach (var (id, x) in played)
        {
            var rec = world.Record(new PersonId(id), sheets[x.Side].Club, season);
            rec.Apps++;
            if (x.Started) rec.Starts++;
            rec.Minutes += Math.Max(0, x.To - x.From);
        }
        foreach (var e in r.Events)
            if (e.Kind == MatchEventKind.Goal && e.Player is { } scorer && played.TryGetValue(scorer.Value, out var g))
                world.Record(scorer, sheets[g.Side].Club, season).Goals++;
        int[] conceded = [r.AwayGoals, r.HomeGoals];
        for (int side = 0; side < 2; side++)
        {
            if (conceded[side] != 0) continue;
            int keeper = -1, longest = -1;
            foreach (var (id, x) in played)
                if (x.Side == side && world.Player(new PersonId(id)).Position == Position.GK && x.To - x.From > longest)
                    (keeper, longest) = (id, x.To - x.From);
            if (keeper >= 0) world.Record(new PersonId(keeper), sheets[side].Club, season).CleanSheets++;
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
