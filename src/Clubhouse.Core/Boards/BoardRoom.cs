using Clubhouse.Core.Careers;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Competition;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Random;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Core.Boards;

/// <summary>
/// Board expectations, confidence and dismissal (wiki: League Format and Board Oversight).
/// Applies identically to AI managers and the player; only the inbox messages are player-specific.
/// </summary>
public static class BoardRoom
{
    public const double WarningLevel = 35, UltimatumLevel = 20, SeasonEndLevel = 30, CriticalFailLevel = 50;
    public const int ProtectedMatches = 8, ResultsWindow = 10;
    public const double WageBreachRatio = 1.3;

    public enum Rule { UltimatumFailed = 1, CriticalObjectiveFailed = 2, SeasonEnd = 3, FinancialBreach = 4 }

    public static string RuleText(Rule r) => r switch
    {
        Rule.UltimatumFailed => "Rule 1: the ultimatum ended and confidence was still below 20",
        Rule.CriticalObjectiveFailed => "Rule 2: a critical objective can no longer be met and confidence is below 50",
        Rule.SeasonEnd => "Rule 3: at season end confidence was below 30 or a critical objective was failed",
        _ => "Rule 4: wage spend stayed above 130% of budget for two months after a warning",
    };

    /// <summary>World generation: board personalities and first-season objectives for every club.</summary>
    public static void GenerateInitial(World world)
    {
        var rng = Rng.For(world.Seed, "board-generate");
        foreach (var club in world.Clubs)
        {
            var b = club.Board;
            b.Ambition = (byte)rng.Next(4, 21); b.Patience = (byte)rng.Next(2, 21);
            b.Prudence = (byte)rng.Next(3, 21); b.Wealth = (byte)rng.Next(1, 21);
            b.WageBillAtAppointment = Economics.WeeklyWageBill(world, club.Id);
        }
        SetAllObjectives(world);
    }

    // ---------------------------------------------------------------- expectations

    public static double SquadStrength(World world, ClubId club)
    {
        var best = world.Squad(club).Where(p => !p.Retired).Select(p => p.Ability).OrderByDescending(a => a).ToList();
        double xi = best.Take(11).DefaultIfEmpty(0).Average();
        double depth = best.Skip(11).Take(7).DefaultIfEmpty(0).Average();
        return xi + 0.3 * depth;
    }

    /// <summary>Pre-season meeting (1 July): rank every squad in its division and set objectives.</summary>
    public static void SetAllObjectives(World world)
    {
        foreach (var comp in world.Competitions)
        {
            var ranked = comp.Clubs.OrderByDescending(c => SquadStrength(world, c)).ThenBy(c => c.Value).ToList();
            for (int i = 0; i < ranked.Count; i++) SetObjectives(world, world.Club(ranked[i]), comp, i);
        }
    }

    private static void SetObjectives(World world, Club club, LeagueCompetition comp, int rank)
    {
        var b = club.Board;
        int n = comp.Clubs.Count;
        int relegated = world.Movements.Where(m => m.Upper == comp.Id).Sum(m => m.Relegated);
        int promoted = world.Movements.Where(m => m.Lower == comp.Id).Sum(m => m.Promoted);
        b.SquadRank = rank;
        b.ExpectedPpg = 2.15 - 1.25 * rank / Math.Max(1, n - 1);
        b.Objectives.Clear();

        Objective position;
        if (comp.Tier == 1 && rank == 0) position = new(ObjectiveKind.FinishAtOrAbove, 1, Importance.Important, "Win the league");
        else if (comp.Tier == 1 && rank <= 2) position = new(ObjectiveKind.FinishAtOrAbove, 3, Importance.Important, "Finish in the top 3");
        else if (promoted > 0 && rank < promoted + 1 && b.Ambition >= 8)
            position = new(ObjectiveKind.FinishAtOrAbove, promoted, b.Ambition >= 17 ? Importance.Critical : Importance.Important, "Achieve promotion");
        else if (rank < n / 2) position = new(ObjectiveKind.FinishAtOrAbove, n / 2, Importance.Important, "Finish in the top half");
        else if (relegated > 0) position = new(ObjectiveKind.FinishAtOrAbove, n - relegated, Importance.Critical, "Avoid relegation");
        else
        {
            int target = Math.Min(n - 1, rank + 3);
            position = new(ObjectiveKind.FinishAtOrAbove, target, Importance.Desirable, $"Finish {Ordinal(target)} or higher");
        }
        b.Objectives.Add(position);

        long bill = Economics.WeeklyWageBill(world, club.Id);
        if (club.Balance < 0 || bill > club.WageBudget)
            b.Objectives.Add(new(ObjectiveKind.WagesWithinBudget, 100, Importance.Important, $"Reduce the wage bill to £{club.WageBudget:N0} a week"));
        else
            b.Objectives.Add(new(ObjectiveKind.WagesWithinBudget, 100, Importance.Desirable, "Keep wages within budget"));

        if (world.Career?.Club == club.Id && club.Manager is not null)
            Staffing.Notify(world, club.Id, InboxCategory.Board, $"Board objectives for {world.SeasonYear}/{(world.SeasonYear + 1) % 100:00}",
                $"The board ranks the squad {Ordinal(rank + 1)} of {n} in the {comp.Name} and expects about {b.ExpectedPpg:0.00} points a game.\n" +
                string.Join("\n", b.Objectives.Select(o => $"- {o.Text} ({o.Importance})")), stops: true);
    }

    // ---------------------------------------------------------------- per match

    /// <summary>After each league match: the manager's record, the board's recent-results window and any ultimatum countdown.</summary>
    public static void OnLeagueMatch(World world, Fixture f)
    {
        foreach (var (clubId, gf, ga) in new[] { (f.Home, f.HomeGoals, f.AwayGoals), (f.Away, f.AwayGoals, f.HomeGoals) })
        {
            var club = world.Club(clubId);
            if (club.Manager is null || club.CurrentStint is not { } si) continue;
            var b = club.Board;
            byte pts = (byte)(gf > ga ? 3 : gf == ga ? 1 : 0);
            b.RecentPoints.Add(pts);
            if (b.RecentPoints.Count > ResultsWindow) b.RecentPoints.RemoveAt(0);
            b.MatchesInCharge++;
            if (b.UltimatumMatchesLeft is > 0) b.UltimatumMatchesLeft--;
            var stint = world.Stints[si];
            stint.Played++; stint.ExpectedPoints += b.ExpectedPpg;
            if (pts == 3) stint.Won++; else if (pts == 1) stint.Drawn++; else stint.Lost++;
        }
    }

    // ---------------------------------------------------------------- confidence components

    public sealed record Assessment(double Results, double Finances, double Objectives, double Target,
                                    string ResultsReason, string FinancesReason, string ObjectivesReason);

    /// <summary>The wage ratio the board judges the manager on: overspend inherited at appointment is not held against them.</summary>
    public static double JudgedWageRatio(World world, Club club)
    {
        long bill = Economics.WeeklyWageBill(world, club.Id);
        return bill / (double)Math.Max(1, Math.Max(club.WageBudget, club.Board.WageBillAtAppointment));
    }

    public static Assessment Assess(World world, Club club, IReadOnlyDictionary<CompetitionId, List<TableRow>>? tables = null)
    {
        var b = club.Board;
        var comp = world.Competition(club.Competition);
        double prudence = 0.6 + b.Prudence / 25.0;

        // Results: recency-weighted points per game against the board's expectation (small samples shrink toward it).
        double results; string rReason;
        if (b.RecentPoints.Count == 0)
        {
            results = 60; rReason = "No league matches yet under this manager.";
        }
        else
        {
            double wsum = 0, psum = 0;
            for (int i = 0; i < b.RecentPoints.Count; i++) { double wt = 1 + i * 0.15; wsum += wt; psum += wt * b.RecentPoints[i]; }
            int n = b.RecentPoints.Count;
            double ppg = (psum / wsum * n + b.ExpectedPpg * 2) / (n + 2);
            results = Math.Clamp(55 + (ppg - b.ExpectedPpg) * 80, 0, 100);
            int raw = b.RecentPoints.Sum(x => x);
            double expectedPts = b.ExpectedPpg * n;
            rReason = $"{raw} points from the last {n} games; we expected about {expectedPts:0} from this squad"
                    + (raw >= expectedPts ? "." : $" ({expectedPts - raw:0} short).");
        }

        // Finances: wage spend against budget (inherited overspend excused), debt and the board's prudence.
        double ratio = JudgedWageRatio(world, club);
        long revenue = Math.Max(1, Economics.ProjectedSeasonRevenue(club, comp));
        double finances = 60;
        if (ratio <= 0.9 && club.Balance > 0) finances += 15;
        finances -= Math.Max(0, ratio - 1) * 250 * prudence;
        if (club.Balance < 0) finances -= Math.Min(30, -club.Balance / (double)revenue * 100) * prudence;
        finances = Math.Clamp(finances, 0, 100);
        string fReason = $"Wage spend is {ratio:0%} of budget" +
                         (club.Board.WageBillAtAppointment > club.WageBudget ? " (measured against the inherited wage bill)" : "") +
                         $"; the balance is £{club.Balance:N0}.";

        // Objectives: projected outcome of each objective from the current table.
        double osum = 0, owt = 0;
        var oReasons = new List<string>();
        var table = tables?[comp.Id] ?? CurrentTable(world, comp);
        int played = table.FirstOrDefault(r => r.Club == club.Id)?.Played ?? 0;
        foreach (var o in b.Objectives)
        {
            double s; string why;
            if (o.Kind == ObjectiveKind.FinishAtOrAbove)
            {
                int pos = table.FindIndex(r => r.Club == club.Id) + 1;
                if (MathematicallyFailed(world, comp, table, club.Id, o.Target))
                {
                    s = 0; o.Status = ObjectiveStatus.Failed; why = $"{o.Text}: can no longer be achieved ({Ordinal(pos)}).";
                }
                else if (played < 6)
                {
                    s = 60; o.Status = ObjectiveStatus.OnTrack; why = $"{o.Text}: too early to judge.";
                }
                else
                {
                    s = Math.Clamp(60 + (o.Target - pos) * 6, 0, 100);
                    o.Status = pos <= o.Target ? ObjectiveStatus.OnTrack : ObjectiveStatus.AtRisk;
                    why = $"{o.Text}: currently {Ordinal(pos)}, target {Ordinal(o.Target)} or higher.";
                }
            }
            else
            {
                double real = Economics.WeeklyWageBill(world, club.Id) / (double)Math.Max(1, club.WageBudget);
                s = real <= 1 ? 80 : Math.Max(0, 80 - (real - 1) * 300);
                o.Status = real <= 1 ? ObjectiveStatus.OnTrack : ObjectiveStatus.AtRisk;
                why = $"{o.Text}: wages are {real:0%} of budget.";
            }
            double wt = o.Importance switch { Importance.Critical => 3, Importance.Important => 2, _ => 1 };
            osum += s * wt; owt += wt;
            oReasons.Add(why);
        }
        double objectives = owt == 0 ? 60 : osum / owt;
        double target = 0.6 * results + 0.25 * finances + 0.15 * objectives;
        return new(results, finances, objectives, target, rReason, fReason, string.Join(" ", oReasons));
    }

    public static List<TableRow> CurrentTable(World world, LeagueCompetition comp)
        => LeagueTable.Build(comp, world.Fixtures.Where(f => f.SeasonYear == world.SeasonYear && f.Competition == comp.Id), world.Seed, world.SeasonYear);

    /// <summary>
    /// True when the club cannot finish at or above <paramref name="target"/> even by winning every remaining match:
    /// at least <paramref name="target"/> other clubs already have more points than the club's maximum.
    /// </summary>
    public static bool MathematicallyFailed(World world, LeagueCompetition comp, List<TableRow> table, ClubId club, int target)
    {
        var row = table.FirstOrDefault(r => r.Club == club);
        if (row is null) return false;
        int remaining = comp.Rules.Rounds - row.Played;
        int max = row.Points + remaining * comp.Rules.PointsWin;
        return table.Count(r => r.Club != club && r.Points > max) >= target;
    }

    // ---------------------------------------------------------------- weekly review

    /// <summary>Sunday: update every board's confidence, then warnings, ultimatums and rules 1–2.</summary>
    public static void WeeklyReview(World world)
    {
        var tables = world.Competitions.ToDictionary(c => c.Id, c => CurrentTable(world, c));
        foreach (var club in world.Clubs)
        {
            if (club.Manager is null) continue;
            var b = club.Board;
            var a = Assess(world, club, tables);
            b.Results = a.Results; b.Finances = a.Finances; b.ObjectivesScore = a.Objectives;
            double rate = 0.36 - b.Patience * 0.012;
            b.Confidence = Math.Clamp(b.Confidence + (a.Target - b.Confidence) * rate, 0, 100);

            bool isHuman = world.Career?.Club == club.Id;
            bool protectedSpell = b.MatchesInCharge < ProtectedMatches;

            if (b.UltimatumMatchesLeft == 0)
            {
                if (!protectedSpell && b.Confidence < UltimatumLevel) { Dismiss(world, club, Rule.UltimatumFailed, a); continue; }
                b.UltimatumMatchesLeft = null;
                if (isHuman) Staffing.Notify(world, club.Id, InboxCategory.Board, "The board lifts its ultimatum",
                    $"Results have improved enough. Confidence is {b.Confidence:0}.", stops: true);
            }
            if (!protectedSpell && b.Confidence < CriticalFailLevel
                && b.Objectives.Any(o => o.Importance == Importance.Critical && o.Status == ObjectiveStatus.Failed))
            {
                Dismiss(world, club, Rule.CriticalObjectiveFailed, a); continue;
            }
            if (!protectedSpell && b.Confidence < UltimatumLevel && b.UltimatumMatchesLeft is null)
            {
                b.UltimatumMatchesLeft = 3 + b.Patience * 3 / 20;
                if (isHuman) Staffing.Notify(world, club.Id, InboxCategory.Board, "Ultimatum from the board",
                    $"Improve results in the next {b.UltimatumMatchesLeft} matches. Confidence is {b.Confidence:0}.\n{a.ResultsReason}\n{a.ObjectivesReason}", stops: true);
            }
            if (b.Confidence < WarningLevel && !b.WarningSent)
            {
                b.WarningSent = true;
                var atRisk = b.Objectives.FirstOrDefault(o => o.Status is ObjectiveStatus.AtRisk or ObjectiveStatus.Failed);
                if (isHuman) Staffing.Notify(world, club.Id, InboxCategory.Board, "The board is concerned",
                    $"Confidence has fallen to {b.Confidence:0}. {(atRisk is null ? "" : $"Objective at risk: {atRisk.Text}. ")}{a.ResultsReason}", stops: true);
            }
            else if (b.Confidence > WarningLevel + 10) b.WarningSent = false;
        }
    }

    // ---------------------------------------------------------------- monthly

    /// <summary>First of the month: rule 4 (wage breach after a warning) and the player's monthly board update.</summary>
    public static void MonthEnd(World world)
    {
        foreach (var club in world.Clubs)
        {
            if (club.Manager is null) continue;
            var b = club.Board;
            bool isHuman = world.Career?.Club == club.Id;
            double ratio = JudgedWageRatio(world, club);
            if (ratio > WageBreachRatio)
            {
                if (!b.WageWarningSent)
                {
                    b.WageWarningSent = true;
                    if (isHuman) Staffing.Notify(world, club.Id, InboxCategory.Board, "Warning: wage spend",
                        $"Wage spend is {ratio:0%} of budget. If it stays above 130% for two more months the board will act.", stops: true);
                }
                else if (++b.WageBreachMonths >= 2)
                {
                    Dismiss(world, club, Rule.FinancialBreach, Assess(world, club));
                    continue;
                }
            }
            else
            {
                b.WageBreachMonths = 0;
                if (ratio <= 1) b.WageWarningSent = false;
            }

            if (isHuman)
            {
                var a = Assess(world, club);
                Staffing.Notify(world, club.Id, InboxCategory.Board, $"Board update: {world.Date.AddDays(-1):MMMM yyyy}",
                    $"Confidence: {b.Confidence:0}/100.\n" +
                    $"Results ({a.Results:0}): {a.ResultsReason}\n" +
                    $"Finances ({a.Finances:0}): {a.FinancesReason}\n" +
                    $"Objectives ({a.Objectives:0}): {a.ObjectivesReason}", stops: true);
            }
        }
    }

    // ---------------------------------------------------------------- season end

    /// <summary>
    /// Season end (inside the rollover, before clubs move): rule 3, objective outcomes and manager reputations.
    /// </summary>
    public static void SeasonEnd(World world, IReadOnlyDictionary<CompetitionId, List<TableRow>> finals)
    {
        foreach (var comp in world.Competitions)
        {
            var table = finals[comp.Id];
            int relegated = world.Movements.Where(m => m.Upper == comp.Id).Sum(m => m.Relegated);
            int promoted = world.Movements.Where(m => m.Lower == comp.Id).Sum(m => m.Promoted);
            for (int i = 0; i < table.Count; i++)
            {
                var club = world.Club(table[i].Club);
                var b = club.Board;
                int pos = i + 1;
                bool criticalFailed = false;
                foreach (var o in b.Objectives.Where(o => o.Kind == ObjectiveKind.FinishAtOrAbove))
                {
                    o.Status = pos <= o.Target ? ObjectiveStatus.Achieved : ObjectiveStatus.Failed;
                    criticalFailed |= o.Status == ObjectiveStatus.Failed && o.Importance == Importance.Critical;
                }

                if (club.Manager is not { } mid) continue;
                var m = world.Manager(mid);
                int delta = (b.SquadRank + 1 - pos) * 40;
                if (pos == 1) delta += 500;
                if (pos <= promoted) delta += 300;
                if (pos > table.Count - relegated) delta -= 250;
                m.Reputation = Math.Clamp(m.Reputation + delta, 0, 10_000);

                bool isHuman = world.Career?.Club == club.Id;
                if (b.MatchesInCharge >= ProtectedMatches && (b.Confidence < SeasonEndLevel || criticalFailed))
                    Dismiss(world, club, Rule.SeasonEnd, Assess(world, club));
                else if (isHuman)
                    Staffing.Notify(world, club.Id, InboxCategory.Board, "End-of-season review",
                        $"You finished {Ordinal(pos)}. " + string.Join(" ", b.Objectives.Select(o => $"{o.Text}: {o.Status}.")) +
                        $" Board confidence: {b.Confidence:0}. Your reputation is now {m.Reputation:N0}.", stops: true);
            }
        }
    }

    // ---------------------------------------------------------------- dismissal

    /// <summary>Dismiss a club's manager: letter, compensation, caretaker, vacancy and career history.</summary>
    public static void Dismiss(World world, Club club, Rule rule, Assessment a)
    {
        if (club.Manager is not { } mid || club.CurrentStint is not { } si) return;
        var stint = world.Stints[si];
        var b = club.Board;
        var contract = world.ActiveContract(mid);
        long cap = b.Wealth * (world.Tier(club.Id) switch { 1 => 250_000L, 2 => 40_000L, 3 => 10_000L, _ => 5_000L });
        long compensation = contract is null ? 0 : Math.Min(Staffing.Severance(contract, world.Date), cap);

        string objectives = string.Join("\n", b.Objectives.Select(o => $"- {o.Text} ({o.Importance}): {o.Status}"));
        string letter =
            $"The board has terminated your contract. {RuleText(rule)}.\n" +
            $"Confidence: {b.Confidence:0}/100 (results {a.Results:0}, finances {a.Finances:0}, objectives {a.Objectives:0}).\n" +
            $"Results: {a.ResultsReason}\nFinances: {a.FinancesReason}\nObjectives:\n{objectives}\n" +
            $"Record: P{stint.Played} W{stint.Won} D{stint.Drawn} L{stint.Lost}.\n" +
            $"Compensation paid: £{compensation:N0}.";
        if (world.Career?.Club == club.Id) Inbox.Add(world, InboxCategory.Board, $"Dismissed by {club.Name}", letter, stops: true);

        world.Ledger.Run($"dismiss:{si}", () =>
        {
            if (compensation > 0) world.Post(club.Id, FinanceCategory.Severance, -compensation, $"dismiss:{si}");
            if (contract is not null) contract.Status = ContractStatus.Terminated;
        });
        stint.End = world.Date; stint.EndReason = StintEnd.Dismissed; stint.EndDetail = RuleText(rule);
        var m = world.Manager(mid);
        m.Reputation = Math.Max(0, m.Reputation - 150);
        world.News.Add($"{world.Date:d MMM yyyy}: {club.Name} dismiss {m.Name} ({RuleText(rule)}).");
        ManagerMarket.Vacate(world, club);
    }

    public static string Ordinal(int n) => n + ((n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });
}
