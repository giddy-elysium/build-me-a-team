using Clubhouse.Core.Competition;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Tests;

/// <summary>Given/When/Then acceptance criteria covered by slice S1 (IDs match the wiki).</summary>
public class AcceptanceTests
{
    [Fact(DisplayName = "AC-01 Season completes and the table equals a rebuild from results")]
    public void AC01_season_completes()
    {
        // Given a new world on 1 July 2026
        var (w, sim) = TestWorlds.New();
        // When time advances to the end of the season
        sim.AdvanceTo(new DateOnly(2027, 5, 31));
        // Then every division has played a complete double round-robin
        foreach (var comp in w.Competitions)
        {
            var fx = w.Fixtures.Where(f => f.SeasonYear == 2026 && f.Competition == comp.Id).ToList();
            Assert.All(fx, f => Assert.True(f.Played));
            Assert.Equal(comp.Rules.Size * (comp.Rules.Size - 1), fx.Count);
            foreach (var club in comp.Clubs)
            {
                Assert.Equal(comp.Rules.Size - 1, fx.Count(f => f.Home == club));
                Assert.Equal(comp.Rules.Size - 1, fx.Count(f => f.Away == club));
            }
            // and the table equals a table rebuilt from results (independent recomputation)
            var table = LeagueTable.Build(comp, fx, w.Seed, 2026);
            foreach (var row in table)
            {
                int pts = fx.Sum(f => f.Home == row.Club ? Pts(f.HomeGoals, f.AwayGoals) : f.Away == row.Club ? Pts(f.AwayGoals, f.HomeGoals) : 0);
                Assert.Equal(pts, row.Points);
                Assert.Equal((comp.Rules.Size - 1) * 2, row.Played);
            }
            Assert.True(table.Zip(table.Skip(1)).All(p => p.First.Points >= p.Second.Points));
        }
        static int Pts(int gf, int ga) => gf > ga ? 3 : gf == ga ? 1 : 0;
    }

    [Fact(DisplayName = "AC-02 Promotion and relegation move the right clubs and keep division sizes")]
    public void AC02_promotion_and_relegation()
    {
        // Given a finished season
        var (w, sim) = TestWorlds.AtSeasonEnd();
        var finals = w.Competitions.ToDictionary(c => c.Id, c => LeagueTable.Build(c, w.Fixtures.Where(f => f.SeasonYear == 2026), w.Seed, 2026));
        // When rollover runs (1 June)
        sim.AdvanceDay();
        Assert.Equal(new DateOnly(2027, 6, 1), w.Date);
        // Then the top 3 of tiers 2 and 3 move up and the bottom 3 of tiers 1 and 2 move down
        foreach (var rule in w.Movements)
        {
            foreach (var r in finals[rule.Lower].Take(3)) Assert.Equal(rule.Upper, w.Club(r.Club).Competition);
            foreach (var r in finals[rule.Upper].TakeLast(3)) Assert.Equal(rule.Lower, w.Club(r.Club).Competition);
            foreach (var r in finals[rule.Lower].Skip(3)) Assert.NotEqual(rule.Upper, w.Club(r.Club).Competition);
        }
        // and every division keeps its configured size
        Assert.Empty(Plausibility.Structural(w));
        // and honours record champions, promoted and relegated clubs
        var honours = w.Honours.Where(h => h.SeasonYear == 2026).ToList();
        Assert.Equal(3, honours.Count(h => h.Kind == HonourKind.Champion));
        Assert.Equal(6, honours.Count(h => h.Kind == HonourKind.Promoted));
        Assert.Equal(6, honours.Count(h => h.Kind == HonourKind.Relegated));
        Assert.All(w.Competitions, c => Assert.Contains(honours, h => h.Kind == HonourKind.Champion && h.Club == finals[c.Id][0].Club));
    }

    [Fact(DisplayName = "AC-03 Rollover is idempotent: no duplicate payments, fixtures or movements")]
    public void AC03_rollover_idempotent()
    {
        // Given a finished season that has rolled over once
        var (w, sim) = TestWorlds.AtSeasonEnd();
        sim.AdvanceDay();
        ulong once = w.ComputeHash();
        int txns = w.Finance.Count, fixtures = w.Fixtures.Count, honours = w.Honours.Count;
        var divisions = w.Clubs.Select(c => c.Competition).ToList();

        // When rollover runs again (retry / resume)
        var summary = SeasonRollover.Run(w);
        SeasonRollover.Run(w);

        // Then the world is identical
        Assert.Equal(once, w.ComputeHash());
        Assert.Equal(txns, w.Finance.Count);
        Assert.Equal(fixtures, w.Fixtures.Count);
        Assert.Equal(honours, w.Honours.Count);
        Assert.Equal(divisions, w.Clubs.Select(c => c.Competition).ToList());
        Assert.Equal(6, summary.Honours.Count(h => h.Kind == HonourKind.Promoted));
        // and there is exactly one fixture set per competition and season
        foreach (var comp in w.Competitions)
            Assert.Equal(comp.Rules.Size * (comp.Rules.Size - 1), w.Fixtures.Count(f => f.SeasonYear == 2027 && f.Competition == comp.Id));
        // and exactly one merit payment per club
        Assert.All(w.Clubs, c => Assert.Single(w.Finance, t => t.Club == c.Id && t.Category == FinanceCategory.MeritPayment));
    }

    [Fact(DisplayName = "AC-03b Exactly one wage payment per club per month over a season")]
    public void AC03b_one_wage_run_per_month()
    {
        var (w, sim) = TestWorlds.New();
        sim.AdvanceSeason();
        foreach (var club in w.Clubs)
        {
            var wageMonths = w.Finance.Where(t => t.Club == club.Id && t.Category == FinanceCategory.PlayerWages).Select(t => (t.Date.Year, t.Date.Month)).ToList();
            Assert.Equal(wageMonths.Count, wageMonths.Distinct().Count());
            Assert.Equal(12, wageMonths.Count);
        }
    }

    [Fact(DisplayName = "AC-04 The next season is playable in the same world")]
    public void AC04_next_season_playable()
    {
        // Given a rolled-over world
        var (w, sim) = TestWorlds.New();
        sim.AdvanceSeason();
        Assert.Equal(2027, w.SeasonYear);
        var promoted = w.Honours.First(h => h.Kind == HonourKind.Promoted && h.SeasonYear == 2026).Club;
        // When the game continues
        sim.AdvanceTo(new DateOnly(2027, 10, 1));
        // Then new-season fixtures are being played and the promoted club plays in its new division
        var played = w.Fixtures.Where(f => f.SeasonYear == 2027 && f.Played).ToList();
        Assert.NotEmpty(played);
        Assert.Contains(played, f => (f.Home == promoted || f.Away == promoted) && f.Competition == w.Club(promoted).Competition);
        Assert.DoesNotContain(w.Fixtures, f => f.SeasonYear == 2026); // last season archived
        Assert.Empty(Plausibility.Structural(w));
    }

    [Fact(DisplayName = "AC-05 Promotion raises income and the wage budget")]
    public void AC05_promotion_changes_economics()
    {
        var (w, sim) = TestWorlds.AtSeasonEnd();
        var tier3 = w.Competitions.Single(c => c.Tier == 3);
        var champion = LeagueTable.Build(tier3, w.Fixtures.Where(f => f.SeasonYear == 2026), w.Seed, 2026)[0].Club;
        var club = w.Club(champion);
        long budgetBefore = club.WageBudget;
        long centralBefore = w.Competition(club.Competition).Economics.CentralIncomePerSeason;
        sim.AdvanceDay(); // rollover
        Assert.Equal(2, w.Competition(club.Competition).Tier);
        Assert.True(w.Competition(club.Competition).Economics.CentralIncomePerSeason > centralBefore);
        Assert.True(club.WageBudget > budgetBefore, $"wage budget {club.WageBudget:N0} should exceed {budgetBefore:N0}");
        // and players re-signing at the club now ask for second-tier wages
        Assert.True(Economics.MarketWage(10, 2) > Economics.MarketWage(10, 3));
    }

    [Fact(DisplayName = "AC-06 Relegation keeps contracts and debts but cuts income and budget")]
    public void AC06_relegation_keeps_commitments()
    {
        var (w, sim) = TestWorlds.AtSeasonEnd();
        var tier1 = w.Competitions.Single(c => c.Tier == 1);
        var relegatedId = LeagueTable.Build(tier1, w.Fixtures.Where(f => f.SeasonYear == 2026), w.Seed, 2026)[^1].Club;
        var club = w.Club(relegatedId);
        var contracts = w.Squad(club.Id).Select(p => w.ActiveContract(p.Id)!).Select(c => (c.Id, c.WeeklyWage, c.End)).ToList();
        long balanceBefore = club.Balance, budgetBefore = club.WageBudget;

        sim.AdvanceDay(); // rollover

        Assert.Equal(2, w.Competition(club.Competition).Tier);
        // existing contracts and wages unchanged
        Assert.Equal(contracts, w.Squad(club.Id).Select(p => w.ActiveContract(p.Id)!).Select(c => (c.Id, c.WeeklyWage, c.End)).ToList());
        // balance carries over: nothing is reset, only that day's postings (merit payment + monthly jobs) change it
        var today = w.Finance.Where(t => t.Club == club.Id && t.Date == w.Date).ToList();
        Assert.Contains(today, t => t.Category == FinanceCategory.MeritPayment);
        Assert.Equal(balanceBefore + today.Sum(t => t.Amount), club.Balance);
        // central income drops and the wage budget is reduced
        Assert.True(w.Competition(club.Competition).Economics.CentralIncomePerSeason < tier1.Economics.CentralIncomePerSeason);
        Assert.True(club.WageBudget < budgetBefore);
    }

    [Fact(DisplayName = "AC-26 Determinism: same seed gives the same world, serial or parallel")]
    public void AC26_determinism()
    {
        var (a, simA) = TestWorlds.New(seed: 77, parallel: true);
        var (b, simB) = TestWorlds.New(seed: 77, parallel: false);
        for (int day = 0; day < 400; day++)
        {
            simA.AdvanceDay(); simB.AdvanceDay();
            if (day % 50 == 0) Assert.Equal(a.ComputeHash(), b.ComputeHash());
        }
        Assert.Equal(a.ComputeHash(), b.ComputeHash());
        var (c, simC) = TestWorlds.New(seed: 78);
        simC.AdvanceDays(400);
        Assert.NotEqual(a.ComputeHash(), c.ComputeHash());
    }

    [Fact(DisplayName = "AC-28 Twenty-season headless run stays plausible")]
    public void AC28_twenty_seasons_plausible()
    {
        var (w, sim) = TestWorlds.New(seed: 2026);
        int initial = w.ActivePlayers.Count();
        var scores = new List<(int, int)>();
        sim.MatchPlayed += f => scores.Add((f.HomeGoals, f.AwayGoals));
        var problems = new List<string>();
        for (int s = 0; s < 20; s++)
        {
            sim.AdvanceTo(new DateOnly(w.SeasonYear, 9, 1));
            var snap = Plausibility.Take(w, initial, scores.Count > 200 ? scores : null);
            problems.AddRange(snap.Problems.Select(p => $"{snap.SeasonYear}: {p}"));
            scores.Clear();
            sim.AdvanceSeason();
        }
        Assert.Equal(2046, w.SeasonYear);
        Assert.Empty(problems);
        Assert.Equal(20 * 3, w.Honours.Count(h => h.Kind == HonourKind.Champion));
        Assert.Equal(20 * 3, w.SeasonRecords.Count);
    }
}
