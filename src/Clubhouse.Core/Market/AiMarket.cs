using Clubhouse.Core.Careers;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Random;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Core.Market;

/// <summary>
/// AI clubs in the transfer market: they list surplus players, buy to strengthen their weakest position, and loan
/// young fringe players to lower divisions. Runs on market days only (weekly in a window, plus deadline day), so the
/// cost stays small as the world grows.
/// </summary>
public static class AiMarket
{
    /// <summary>Permanent signings an AI club makes in one window at most.</summary>
    public const int MaxBuysPerWindow = 2;
    /// <summary>Candidates each buying club shortlists (and has scouted) per market day.</summary>
    const int Shortlist = 6;

    public static bool IsMarketDay(DateOnly d)
        => GameSimulator.InTransferWindow(d) && (d.DayOfWeek == DayOfWeek.Wednesday || d is { Month: 8, Day: 31 } or { Month: 1, Day: 31 });

    static DateOnly WindowStart(DateOnly d) => d.Month == 1 ? new DateOnly(d.Year, 1, 1) : new DateOnly(d.Year, 7, 1);

    public static void Run(World world)
    {
        var d = world.Date;
        var rng = Rng.For(world.Seed, "market", d.DayNumber);
        var start = WindowStart(d);

        // Per-club summaries, computed once per market day.
        var squads = world.Clubs.Select(c => world.ContractedPlayers(c.Id).OrderByDescending(p => p.Ability).ThenBy(p => p.Id.Value).ToList()).ToArray();
        var key = new HashSet<int>(squads.SelectMany(s => s.Take(3)).Select(p => p.Id.Value));
        var buys = new int[world.Clubs.Count];
        var loansOut = new int[world.Clubs.Count];
        for (int i = world.Transfers.Count - 1; i >= 0 && world.Transfers[i].Date >= start; i--)
        {
            var t = world.Transfers[i];
            if (t.Kind == TransferKind.Permanent) buys[t.To.Value]++;
            if (t.Kind == TransferKind.Loan && t.From is { } f) loansOut[f.Value]++;
        }

        // 1. Listing: surplus players at the bottom of a big squad, and the best-paid non-key player at an over-budget club.
        foreach (var club in world.Clubs)
        {
            if (world.Career?.Club == club.Id) continue; // the player's list is the player's business
            var squad = squads[club.Id.Value];
            foreach (var p in squad.Skip(SquadLifecycle.TargetSquad)) if (p.Age(d) >= 22) p.Listed = true;
            if (Economics.WeeklyWageBill(world, club.Id) > club.WageBudget
                && squad.Where(p => !key.Contains(p.Id.Value)).MaxBy(p => world.ActiveContract(p.Id)?.WeeklyWage ?? 0) is { } earner)
                earner.Listed = true;
        }

        // 2. Buying: each club with money targets its weakest position.
        var byPosition = world.Players.Where(p => p is { Retired: false, Club: not null, LoanId: null } && !key.Contains(p.Id.Value))
            .Select(p => p!).GroupBy(p => p.Position).ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.Ability).ThenBy(p => p.Id.Value).ToList());
        foreach (var club in world.Clubs)
        {
            if (buys[club.Id.Value] >= MaxBuysPerWindow || club.TransferBudget < 50_000) continue;
            var squad = squads[club.Id.Value];
            if (squad.Count >= SquadLifecycle.MaxSquad - 2 || squad.Count < 11) continue;
            if (!rng.Chance(0.4)) continue; // not every club is active every week
            var (need, weakest) = WeakestPosition(squad);
            if (need is null) continue;
            var comp = world.Competition(club.Competition);
            double level = comp.Level > 0 ? comp.Level : Economics.TierLevel(comp.Tier);
            long headroom = club.WageBudget - Economics.WeeklyWageBill(world, club.Id);
            if (!byPosition.TryGetValue(need.Value, out var pool)) continue;

            // Shortlist players who look an upgrade but not out of reach (the asking price is a rough first filter).
            var shortlist = new List<(Player P, double Judged)>();
            foreach (var p in pool)
            {
                if (p.Ability > level + 3) continue;
                if (p.Ability < weakest) break;
                if (world.ContractClub(p) == club.Id) continue;
                if (Valuation.Value(world, p) > club.TransferBudget) continue;
                if (Economics.MarketWage(world, p.Ability, club.Id) > headroom) continue;
                var est = Scouting.Judge(world, club.Id, p);
                if (est.Ability >= weakest + 1) shortlist.Add((p, est.Ability));
                if (shortlist.Count >= Shortlist) break;
            }
            foreach (var (p, _) in shortlist.OrderByDescending(s => s.Judged).ThenBy(s => s.P.Id.Value))
            {
                long fee = Valuation.AskingPrice(world, p);
                if (fee > club.TransferBudget) continue;
                long wage = Economics.MarketWage(world, p.Ability, club.Id);
                if (world.Career?.Club == club.Id) { Delegates.ProposeBid(world, club.Id, p, fee, wage, 3); break; }
                var result = Transfers.Bid(world, club.Id, p.Id, fee, wage, 3);
                if (result.Outcome is BidOutcome.Accepted or BidOutcome.Pending)
                {
                    pool.Remove(p);
                    buys[club.Id.Value]++;
                    break;
                }
            }
        }

        // 3. Loans: young fringe players at AI clubs go to lower-division clubs with room.
        var hosts = world.Clubs.Where(c => world.Career?.Club != c.Id && world.Squad(c.Id).Count < SquadLifecycle.TargetSquad + 2).ToList();
        foreach (var club in world.Clubs)
        {
            if (world.Career?.Club == club.Id || loansOut[club.Id.Value] >= 2 || hosts.Count == 0) continue;
            int tier = world.Tier(club.Id);
            var squad = squads[club.Id.Value];
            var young = squad.Skip(16).FirstOrDefault(p => p.LoanId is null && p.Club == club.Id && p.Age(d) <= 21);
            if (young is null || !rng.Chance(0.5)) continue;
            var host = hosts.Where(h => world.Tier(h.Id) > tier).OrderBy(h => world.Squad(h.Id).Count).ThenBy(h => h.Id.Value).FirstOrDefault();
            if (host is null) continue;
            if (Transfers.RequestLoan(world, host.Id, young.Id, 0.5).Ok)
            {
                loansOut[club.Id.Value]++;
                if (world.Squad(host.Id).Count >= SquadLifecycle.TargetSquad + 2) hosts.Remove(host);
            }
        }
    }

    /// <summary>The position whose worst first-choice player is weakest, and that player's ability.</summary>
    static (Position? Need, double Weakest) WeakestPosition(List<Player> squad)
    {
        Position? need = null;
        double weakest = double.MaxValue;
        foreach (var (pos, starters) in new[] { (Position.GK, 1), (Position.DF, 4), (Position.MF, 4), (Position.FW, 2) })
        {
            var group = squad.Where(p => p.Position == pos).Take(starters).ToList();
            double worst = group.Count < starters ? 0 : group.Min(p => p.Ability);
            if (worst < weakest) { weakest = worst; need = pos; }
        }
        return (need, weakest);
    }
}
