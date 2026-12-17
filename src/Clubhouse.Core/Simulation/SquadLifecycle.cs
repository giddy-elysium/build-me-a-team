using Clubhouse.Core.Careers;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Random;

namespace Clubhouse.Core.Simulation;

/// <summary>Contracts, retirements, youth intake, development and AI free-agent recruitment.</summary>
public static class SquadLifecycle
{
    public static readonly IReadOnlyDictionary<Position, int> MinByPosition = new Dictionary<Position, int>
    {
        [Position.GK] = 2, [Position.DF] = 7, [Position.MF] = 6, [Position.FW] = 4,
    };
    public const int TargetSquad = 24, MaxSquad = 32;

    /// <summary>1 May: AI clubs decide which expiring contracts to renew.</summary>
    public static void Renewals(World world)
    {
        int year = world.SeasonYear;
        var expiry = new DateOnly(year + 1, 6, 30);
        foreach (var club in world.Clubs)
        {
            var rng = Rng.For(world.Seed, "renewals", year, club.Id.Value);
            var squad = world.Squad(club.Id).OrderByDescending(p => p.Ability).ToList();
            if (squad.Count == 0) continue;
            double median = squad[squad.Count / 2].Ability;
            int tier = world.Competition(club.Competition).Tier;
            int keep = squad.Count(p => world.ActiveContract(p.Id)?.End > expiry);
            // Wages already committed beyond this summer (players, key staff, manager); renewals must fit the budget around them.
            long committed = Economics.StaffWageBill(world, club.Id)
                             + squad.Sum(p => world.ActiveContract(p.Id) is { } k && k.End > expiry ? k.WeeklyWage : 0);
            bool human = world.Career?.Club == club.Id;
            var wanted = new List<(Player, long, int)>();
            var expiring = new List<Player>();
            foreach (var p in squad)
            {
                var c = world.ActiveContract(p.Id);
                if (c is null || c.End > expiry) continue;
                expiring.Add(p);
                int age = p.Age(expiry);
                bool valuable = p.Ability >= median - 1.0 || (age <= 21 && p.Potential >= median);
                bool needed = keep < TargetSquad - 2;
                // New terms are set at the club's current division rate, so relegated clubs reset wages downward.
                long wage = Economics.MarketWage(world, p.Ability, club.Id);
                bool affordable = committed + wage <= club.WageBudget || needed;
                if (age <= 32 && (valuable || needed) && affordable && keep < MaxSquad - 4 && rng.Chance(0.85))
                {
                    int years = rng.Next(1, 4);
                    if (human) wanted.Add((p, wage, years));
                    else
                    {
                        c.End = new DateOnly(year + 1 + years, 6, 30);
                        c.WeeklyWage = wage;
                    }
                    committed += wage;
                    keep++;
                }
            }
            // The player's club: the contracts delegate acts according to the delegation settings.
            if (human) Delegates.ProposeRenewals(world, club.Id, wanted, expiring);
        }
    }

    /// <summary>30 June: contracts ending today expire; players become free agents.</summary>
    public static void Expiries(World world)
    {
        foreach (var p in world.Players)
        {
            if (p is null || p.Retired || p.Club is null) continue;
            var c = world.ActiveContract(p.Id);
            if (c is not null && c.End <= world.Date) world.Release(p, ContractStatus.Expired);
        }
    }

    /// <summary>30 June: older players retire; long-term free agents drift out of the game.</summary>
    public static void Retirements(World world)
    {
        var rng = Rng.For(world.Seed, "retire", world.SeasonYear);
        foreach (var p in world.Players)
        {
            if (p is null || p.Retired) continue;
            int age = p.Age(world.Date);
            double prob = age >= 38 ? 1 : age >= 33 ? (age - 32) * 0.18 : 0;
            if (p.Club is null)
            {
                if (age >= 30) prob = Math.Max(prob, 0.5);
                if (p.Ability < Economics.TierLevel(world.Competitions.Max(c => c.Tier)) - 2) prob = Math.Max(prob, 0.7); // drops out of pro football
                if (p.FreeAgentSince is { } since && world.Date.DayNumber - since.DayNumber > 360) prob = Math.Max(prob, 0.6);
            }
            if (prob > 0 && rng.Chance(prob))
            {
                if (p.Club is not null) world.Release(p, ContractStatus.Terminated);
                p.Retired = true;
            }
        }
        world.InvalidateRosters();
    }

    /// <summary>
    /// 15 March: each club's academy produces two or three sixteen-year-olds, more with a higher academy grade or good
    /// scouting. Their level follows the division, the club's reputation, its head of youth and its academy; a better
    /// academy elsewhere may take the best of them (see <see cref="Academy"/>).
    /// </summary>
    public static void YouthIntake(World world)
    {
        var ratings = world.Clubs.ToDictionary(c => c.Id, c => Academy.Rating(world, c.Id));
        foreach (var club in world.Clubs)
        {
            var rng = Rng.For(world.Seed, "youth", world.Date.Year, club.Id.Value);
            int tier = world.Competition(club.Competition).Tier;
            int n = rng.Next(2, 4) + Academy.GradeProspects(world, club.Id) + (rng.Chance(Academy.ExtraProspectChance(world, club.Id)) ? 1 : 0);
            double bonus = Academy.LevelBonus(world, club.Id), exceptional = Academy.ExceptionalChance(world, club.Id);
            var intake = new List<Player>();
            for (int i = 0; i < n; i++)
            {
                var pos = (Position)rng.PickWeighted([1, 3, 3, 2.5]);
                double level = Economics.TierLevel(tier) - 5 + rng.NextGaussian() * 1.2 + club.Reputation / 4000.0 + Staffing.YouthBonus(world, club.Id) + bonus;
                var p = WorldGenerator.NewPlayer(world, rng, pos, world.Date.Year - 16, level);
                p.Potential = Math.Min(20, p.Ability + 2 + rng.NextDouble() * 5 + (rng.Chance(exceptional) ? 3 : 0));
                intake.Add(p);
            }
            // The best prospect may choose a better academy.
            var best = intake.MaxBy(p => p.Potential);
            ClubId? suitor = best is { Potential: >= Academy.SoughtAfter } && rng.Chance(Academy.LoseBestChance(world, club.Id))
                ? Academy.Suitor(world, club.Id, ratings) : null;
            foreach (var p in intake)
            {
                var to = p == best && suitor is { } s ? s : club.Id;
                world.Sign(p, to, new DateOnly(world.SeasonYear + 3, 6, 30), Math.Max(250, Economics.MarketWage(world, p.Ability, to) / 4));
            }
            if (best is not null && suitor is { } went)
            {
                var other = world.Club(went);
                string text = $"{best.FirstName} {best.LastName}, 16, joins {other.Name}'s academy rather than {club.Name}'s.";
                if (world.Career?.Club == club.Id)
                    Staffing.Notify(world, club.Id, InboxCategory.Recruitment, "Prospect lost to another academy",
                        $"{text} A better academy (education, welfare, coaching) keeps more of the best prospects.");
                else if (world.Career?.Club == went)
                    Staffing.Notify(world, went, InboxCategory.Recruitment, "Prospect joins the academy",
                        $"{text} The academy's standing drew them in.");
            }
        }
    }

    /// <summary>During transfer windows, AI clubs sign free agents to cover short squads or positions.</summary>
    public static void SignFreeAgents(World world)
    {
        var pool = world.Players.Where(p => p is { Retired: false, Club: null }).Select(p => p!).OrderByDescending(p => p.Ability).ToList();
        if (pool.Count == 0) return;
        var end = new DateOnly(world.SeasonYear + 2, 6, 30);
        foreach (var club in world.Clubs)
        {
            var squad = world.Squad(club.Id);
            if (squad.Count >= MaxSquad) continue;
            Position? need = null;
            foreach (var (pos, min) in MinByPosition)
                if (squad.Count(p => p.Position == pos) < min) { need = pos; break; }
            if (need is null && squad.Count >= TargetSquad) continue;

            int tier = world.Competition(club.Competition).Tier;
            long headroom = club.WageBudget - Economics.WeeklyWageBill(world, club.Id);
            // Better free agents prefer higher-tier clubs. Fixed per tier on purpose: tying it to the division's
            // current level would let lower divisions keep absorbing better players and feed ability creep.
            double ceiling = Economics.TierLevel(tier) + 2.5;
            var pick = pool.FirstOrDefault(p => (need is null || p.Position == need) && p.Ability <= ceiling
                                                && Economics.MarketWage(world, p.Ability, club.Id) <= Math.Max(headroom, Economics.MarketWage(1, tier) * 2));
            pick ??= pool.LastOrDefault(p => need is null || p.Position == need); // the cheapest option if nothing affordable
            if (pick is null) continue;
            if (world.Career?.Club == club.Id)
            {
                // The player's club: the recruitment delegate proposes or signs within the approval limit.
                Delegates.ProposeSigning(world, club.Id, pick, Economics.MarketWage(world, pick.Ability, club.Id), 2);
                if (pick.Club is not null) pool.Remove(pick);
                continue;
            }
            world.Sign(pick, club.Id, end, Economics.MarketWage(world, pick.Ability, club.Id));
            Market.Transfers.RecordFree(world, pick, club.Id);
            pool.Remove(pick);
        }
    }

    /// <summary>Weekly development: young players grow toward potential; veterans decline.</summary>
    public static void Develop(World world)
    {
        var coach = world.Clubs.Select(c => Staffing.TrainingMultiplier(world, c.Id) * TrainingCentre.DevelopmentFactor(world, c.Id)).ToArray();
        foreach (var p in world.Players)
        {
            if (p is null || p.Retired) continue;
            var rng = Rng.For(world.Seed, "develop", world.Date.DayNumber, p.Id.Value);
            int age = p.Age(world.Date);
            double gap = p.Potential - p.Ability;
            double grow = 0;
            if (gap > 0)
            {
                double ageFactor = age < 24 ? Math.Clamp((24 - age) / 5.0, 0.3, 1.2) : age < 29 ? 0.25 : 0;
                double playing = p.Club is not { } c ? 0.4 : (1.0 + Math.Min(p.Apps, 30) / 60.0) * coach[c.Value];
                grow = Math.Clamp(gap / 6.0 * ageFactor * playing * 0.25, 0, 0.4);
            }
            if (grow > 0 && rng.Chance(grow)) Bump(p, rng, +1);
            if (age >= 30 && rng.Chance(Math.Min(0.4, (age - 29) * 0.035))) Bump(p, rng, -1, declining: true);
        }
    }

    private static void Bump(Player p, Rng rng, int delta, bool declining = false)
    {
        // Pick a position-relevant attribute (declines hit physical attributes first).
        int which = declining && rng.Chance(0.7) ? rng.Next(3, 5) : p.Position switch
        {
            Position.GK => rng.Chance(0.7) ? 6 : 5,
            Position.DF => rng.Pick([2, 5, 3, 4]),
            Position.MF => rng.Pick([1, 2, 4, 0]),
            _ => rng.Pick([0, 3, 5, 1]),
        };
        ref byte a = ref p.Finishing;
        switch (which)
        {
            case 0: a = ref p.Finishing; break;
            case 1: a = ref p.Passing; break;
            case 2: a = ref p.Tackling; break;
            case 3: a = ref p.Pace; break;
            case 4: a = ref p.Stamina; break;
            case 5: a = ref p.Positioning; break;
            case 6: a = ref p.Goalkeeping; break;
        }
        a = (byte)Math.Clamp(a + delta, 1, 20);
    }
}
