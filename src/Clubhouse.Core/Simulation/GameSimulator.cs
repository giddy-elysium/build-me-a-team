using Clubhouse.Core.Boards;
using Clubhouse.Core.Careers;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Competition;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Market;
using Clubhouse.Core.Match;
using Clubhouse.Core.Random;

namespace Clubhouse.Core.Simulation;

public sealed record SimulationOptions(bool ParallelMatches = true);

/// <summary>
/// The daily pipeline. Runs in a fixed, deterministic order; the desktop app and headless runner both use it.
/// </summary>
public sealed class GameSimulator(World world, SimulationOptions? options = null)
{
    private readonly SimulationOptions _options = options ?? new();
    public World World { get; } = world;

    /// <summary>Raised after each match is applied (headless reporting, UI notifications).</summary>
    public event Action<Fixture>? MatchPlayed;
    public event Action<SeasonRollover.Summary>? SeasonRolledOver;
    /// <summary>Raised at the end of every simulated day (replay prints a world hash per day from here).</summary>
    public event Action? DayAdvanced;

    public void AdvanceDays(int days) { for (int i = 0; i < days; i++) AdvanceDay(); }

    public void AdvanceDay()
    {
        var w = World;
        w.Date = w.Date.AddDays(1);
        var d = w.Date;
        w.ClubDays += w.Clubs.Count;
        foreach (var c in w.Clubs) if (c.Manager is null) w.ManagerlessClubDays++;

        // 1. Scheduled jobs (each ledger-guarded, so a replayed or resumed day cannot double-apply).
        if (d.Day == 1) MonthlyJobs(d);
        if (d is { Month: 3, Day: 15 }) w.Ledger.Run($"youth:{d.Year}", () => SquadLifecycle.YouthIntake(w));
        if (d is { Month: 5, Day: 1 }) w.Ledger.Run($"renewals:{w.SeasonYear}", () => SquadLifecycle.Renewals(w));
        if (d is { Month: 6, Day: 1 } && SeasonRollover.IsSeasonComplete(w, w.SeasonYear))
        {
            var summary = SeasonRollover.Run(w); // must run whether or not anyone listens to the event
            SeasonRolledOver?.Invoke(summary);
        }
        if (d is { Month: 6, Day: 15 }) w.Ledger.Run($"stadiums:{w.SeasonYear}", () => Stadium.AiExpansions(w));
        if (d is { Month: 6, Day: 30 })
        {
            w.Ledger.Run($"loans:{w.SeasonYear}", () => Transfers.EndSeasonLoans(w));
            w.Ledger.Run($"contracts:{w.SeasonYear}", () => SquadLifecycle.Expiries(w));
            w.Ledger.Run($"retirements:{w.SeasonYear}", () => SquadLifecycle.Retirements(w));
            w.Ledger.Run($"staffcontracts:{w.SeasonYear}", () => Staffing.Expiries(w));
            w.Ledger.Run($"managercontracts:{w.SeasonYear}", () => ManagerMarket.RenewContracts(w));
            w.Ledger.Run($"staffretire:{w.SeasonYear}", () => { Staffing.Retirements(w); ManagerMarket.Retirements(w); });
        }
        if (d is { Month: 7, Day: 1 })
        {
            SeasonRollover.StartNewSeason(w);
            w.Ledger.Run($"staffpool:{w.SeasonYear}", () => Staffing.TopUpPool(w));
            w.Ledger.Run($"levels:{w.SeasonYear}", () => Economics.UpdateDivisionLevels(w));
            w.Ledger.Run($"board:objectives:{w.SeasonYear}", () => BoardRoom.SetAllObjectives(w));
        }

        // 2–4. Medical recovery, conditioning, training/development.
        foreach (var p in w.Players)
        {
            if (p is null || p.Retired) continue;
            if (p.InjuredUntil is { } until && until <= d) p.InjuredUntil = null;
            if (p.InjuredUntil is null) p.Fitness = Math.Min(100, p.Fitness + 6 + p.Stamina * 0.3);
            p.Morale += (60 - p.Morale) * 0.02;
        }
        if (d.DayOfWeek == DayOfWeek.Monday) SquadLifecycle.Develop(w);

        // 5. Transfers & contracts: the AI market on market days, free agents to fill gaps, building work.
        if (AiMarket.IsMarketDay(d)) w.Ledger.Run($"market:{d.DayNumber}", () => AiMarket.Run(w));
        if (InTransferWindow(d)) SquadLifecycle.SignFreeAgents(w);
        Stadium.Daily(w);

        // 5b. Jobs market (vacancy decisions, offers) and the player's delegates (decision expiry, tomorrow's team).
        ManagerMarket.Daily(w);
        Delegates.Daily(w);

        // 6–7. Matches.
        PlayMatches(d);

        // 8. Weekly: board confidence, AI staff vacancies; the player's vacancy reminders on Mondays.
        if (d.DayOfWeek == DayOfWeek.Sunday)
        {
            BoardRoom.WeeklyReview(w);
            Staffing.FillAiVacancies(w);
        }
        if (d.DayOfWeek == DayOfWeek.Monday) Staffing.WarnVacancies(w);
        DayAdvanced?.Invoke();
    }

    public static bool InTransferWindow(DateOnly d) => d.Month is 7 or 8 || d.Month == 1;

    private void MonthlyJobs(DateOnly d)
    {
        var w = World;
        string month = $"{d.Year}-{d.Month:00}";
        w.Ledger.Run($"wages:{month}", () =>
        {
            foreach (var club in w.Clubs)
            {
                long weekly = Economics.PlayerWageBill(w, club.Id);
                w.Post(club.Id, FinanceCategory.PlayerWages, -weekly * 52 / 12, $"wages:{month}");
            }
        });
        if (d.Month is >= 8 or <= 5)
            w.Ledger.Run($"central:{month}", () =>
            {
                foreach (var club in w.Clubs)
                {
                    var comp = w.Competition(club.Competition);
                    w.Post(club.Id, FinanceCategory.CentralDistribution, comp.Economics.CentralIncomePerSeason / 10, $"central:{month}");
                }
            });
        w.Ledger.Run($"commercial:{month}", () =>
        {
            foreach (var club in w.Clubs)
                w.Post(club.Id, FinanceCategory.Commercial, Economics.SeasonCommercial(club, w.Competition(club.Competition)) / 12, $"commercial:{month}");
        });
        w.Ledger.Run($"staffwages:{month}", () =>
        {
            foreach (var club in w.Clubs)
                w.Post(club.Id, FinanceCategory.StaffWages, -Economics.StaffWageBill(w, club.Id) * 52 / 12, $"staffwages:{month}");
        });
        w.Ledger.Run($"running:{month}", () =>
        {
            foreach (var club in w.Clubs)
                w.Post(club.Id, FinanceCategory.RunningCosts,
                       -(long)(Economics.ProjectedSeasonRevenue(club, w.Competition(club.Competition)) * Economics.RunningCostShare / 12), $"running:{month}");
        });
        w.Ledger.Run($"maintenance:{month}", () =>
        {
            foreach (var club in w.Clubs)
                w.Post(club.Id, FinanceCategory.Maintenance, -club.Stands.Sum(s => s.Capacity) * 2L, $"maintenance:{month}");
        });
        w.Ledger.Run($"board-month:{month}", () => BoardRoom.MonthEnd(w));
    }

    private void PlayMatches(DateOnly d)
    {
        var w = World;
        var today = new List<Fixture>();
        foreach (var f in w.Fixtures) if (f.Date == d && !f.Played) today.Add(f);
        if (today.Count == 0) return;

        // Selection is serial (reads shared state); simulation is independent per match (own RNG stream,
        // engine reads only), so it can run in parallel without affecting results; application is serial in ID order.
        var sheets = today.Select(f => (Home: Delegates.PickTeam(w, w.Club(f.Home), d), Away: Delegates.PickTeam(w, w.Club(f.Away), d))).ToArray();
        var results = new MatchResult[today.Count];
        void Sim(int i)
        {
            var f = today[i];
            var engine = new MatchEngine(sheets[i].Home, sheets[i].Away, Rng.For(w.Seed, "match", f.Id.Value),
                                         maxSubs: w.Competition(f.Competition).Rules.MaxSubstitutions);
            results[i] = engine.SimulateInstant();
        }
        if (_options.ParallelMatches) Parallel.For(0, today.Count, Sim);
        else for (int i = 0; i < today.Count; i++) Sim(i);

        for (int i = 0; i < today.Count; i++)
        {
            MatchApplication.Apply(w, today[i], results[i]);
            BoardRoom.OnLeagueMatch(w, today[i]);
            MatchPlayed?.Invoke(today[i]);
        }
    }

    /// <summary>Advance until the given date (inclusive).</summary>
    public void AdvanceTo(DateOnly date) { while (World.Date < date) AdvanceDay(); }

    /// <summary>Advance through one full season cycle: from the current date to the next 1 July.</summary>
    public void AdvanceSeason()
    {
        var target = new DateOnly(World.SeasonYear + 1, 7, 1);
        AdvanceTo(target);
    }
}
