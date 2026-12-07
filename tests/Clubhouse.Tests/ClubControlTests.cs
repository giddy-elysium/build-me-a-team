using Clubhouse.Core.Boards;
using Clubhouse.Core.Careers;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Competition;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Match;
using Clubhouse.Core.Random;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Tests;

/// <summary>Given/When/Then acceptance criteria covered by slice S1b: staff, delegation, board and career (IDs match the wiki).</summary>
public class ClubControlTests
{
    // ---------------------------------------------------------------- staff

    [Fact(DisplayName = "AC-07 Hire staff into a vacancy: contract, monthly wages and department quality")]
    public void AC07_hire_staff()
    {
        // Given a vacancy for Head Physio and an available candidate
        var (w, sim, club) = TestWorlds.WithCareer();
        Assert.True(Staffing.Dismiss(w, club.Id, club.StaffIn(StaffRole.HeadPhysio)!.Value).Ok);
        Assert.Equal(Staffing.VacancyQuality, Staffing.Quality(w, club.Id, StaffRole.HeadPhysio));
        long headroom = club.WageBudget - Economics.WeeklyWageBill(w, club.Id);
        var candidate = Staffing.Candidates(w, StaffRole.HeadPhysio).First(c => Staffing.AskingWage(w, club.Id, c) <= headroom);
        long wage = Staffing.AskingWage(w, club.Id, candidate);

        // When the player hires the candidate within the wage budget
        var result = Staffing.Hire(w, club.Id, candidate.Id, wage, years: 2);

        // Then a contract exists
        Assert.True(result.Ok, result.Message);
        var contract = w.ActiveContract(candidate.Id);
        Assert.NotNull(contract);
        Assert.Equal((ContractKind.Staff, club.Id, wage), (contract!.Kind, contract.Club, contract.WeeklyWage));
        Assert.Equal(candidate.Id, club.StaffIn(StaffRole.HeadPhysio));
        // and the medical department's quality rises from its vacancy level
        Assert.True(Staffing.Quality(w, club.Id, StaffRole.HeadPhysio) > Staffing.VacancyQuality);
        Assert.True(Staffing.RecoveryMultiplier(w, club.Id) < 1.5);
        // and the next monthly wage run includes the new salary
        long staffBill = Economics.StaffWageBill(w, club.Id);
        sim.AdvanceTo(new DateOnly(2026, 8, 1));
        var run = Assert.Single(w.Finance, t => t.Club == club.Id && t.Category == FinanceCategory.StaffWages);
        Assert.Equal(-staffBill * 52 / 12, run.Amount);
        Assert.Contains(w.Contracts, c => c.Person == candidate.Id && c.Status == ContractStatus.Active && staffBill >= c.WeeklyWage);
    }

    [Fact(DisplayName = "AC-07b Hiring is refused into a filled role, below the asking wage or over the wage budget")]
    public void AC07b_hire_validation()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        var candidate = Staffing.Candidates(w, StaffRole.FirstTeamCoach).First();
        Assert.False(Staffing.Hire(w, club.Id, candidate.Id, 1_000_000, 2).Ok); // role filled
        Staffing.Dismiss(w, club.Id, club.StaffIn(StaffRole.FirstTeamCoach)!.Value);
        Assert.False(Staffing.Hire(w, club.Id, candidate.Id, 1, 2).Ok); // below asking
        Assert.False(Staffing.Hire(w, club.Id, candidate.Id, club.WageBudget, 2).Ok); // over budget
        Assert.Null(club.StaffIn(StaffRole.FirstTeamCoach));
    }

    [Fact(DisplayName = "AC-08 Dismissing staff pays severance once, capped at 12 months, and leaves the role vacant")]
    public void AC08_dismiss_with_severance()
    {
        // Given a coach with 18 months left on £2,000 a week
        var (w, _, club) = TestWorlds.WithCareer();
        var coach = club.StaffIn(StaffRole.FirstTeamCoach)!.Value;
        var contract = w.ActiveContract(coach)!;
        contract.End = w.Date.AddMonths(18);
        contract.WeeklyWage = 2_000;
        long before = club.Balance;

        // When the player dismisses them
        var result = Staffing.Dismiss(w, club.Id, coach);

        // Then the contract is terminated and severance of min(remaining, 12 months) at 100% is paid once
        Assert.True(result.Ok);
        Assert.Equal(ContractStatus.Terminated, contract.Status);
        var severance = Assert.Single(w.Finance, t => t.Club == club.Id && t.Category == FinanceCategory.Severance);
        Assert.Equal(-52 * 2_000, severance.Amount);
        Assert.Equal(before - 104_000, club.Balance);
        // and the role becomes vacant
        Assert.Null(club.StaffIn(StaffRole.FirstTeamCoach));
        Assert.Null(w.StaffMember(coach).Club);
        // and dismissing again changes nothing
        Assert.False(Staffing.Dismiss(w, club.Id, coach).Ok);
        Assert.Single(w.Finance, t => t.Club == club.Id && t.Category == FinanceCategory.Severance);
    }

    [Fact(DisplayName = "AC-09 A physio vacancy makes injuries last longer and the inbox warns about it")]
    public void AC09_vacancy_degrades_department()
    {
        // Given no head physio at the player's club, and a competent physio at another club
        var (w, sim, club) = TestWorlds.WithCareer();
        Staffing.Dismiss(w, club.Id, club.StaffIn(StaffRole.HeadPhysio)!.Value);
        var other = w.Clubs.First(c => c.Id != club.Id);
        w.StaffMember(other.StaffIn(StaffRole.HeadPhysio)!.Value).Medical = 14;

        // When a player at each club suffers the same 20-day injury
        var home = Selection.Pick(w, club, w.Date);
        var away = Selection.Pick(w, other, w.Date);
        var mine = home.Starters[5]; var theirs = away.Starters[5];
        var result = new MatchResult
        {
            Home = club.Id, Away = other.Id, HomeSheet = home, AwaySheet = away, FinalFitness = new Dictionary<PersonId, double>(),
            Events =
            [
                new MatchEvent(30, 0, MatchEventKind.Injury, 0, mine.Id, null, 0, "20|hamstring strain"),
                new MatchEvent(31, 0, MatchEventKind.Injury, 1, theirs.Id, null, 0, "20|hamstring strain"),
            ],
        };
        MatchApplication.Medical(w, result, c => Staffing.RecoveryMultiplier(w, c));

        // Then recovery takes longer than with a competent physio
        int mineDays = mine.InjuredUntil!.Value.DayNumber - w.Date.DayNumber;
        int theirDays = theirs.InjuredUntil!.Value.DayNumber - w.Date.DayNumber;
        Assert.Equal(30, mineDays);
        Assert.True(mineDays > theirDays, $"{mineDays} vs {theirDays}");
        // and the inbox warns about the vacancy
        sim.AdvanceDays(7);
        Assert.Contains(w.Career!.Inbox, i => i.Category == InboxCategory.Staff && i.Title == "Vacancy: Head Physio");
    }

    // ---------------------------------------------------------------- delegation

    [Fact(DisplayName = "AC-10 Delegated selection: the assistant picks a valid XI and logs it")]
    public void AC10_delegated_selection()
    {
        // Given first-team selection delegated to the assistant (Automatic)
        var (w, sim, club) = TestWorlds.WithCareer();
        Assert.Equal(DelegationMode.Automatic, w.Career![Department.FirstTeam].Mode);
        var fixture = w.Fixtures.Where(f => f.Home == club.Id || f.Away == club.Id).OrderBy(f => f.Date).First();

        // When a match day arrives
        sim.AdvanceTo(fixture.Date);

        // Then the assistant picked a valid XI without player input
        Assert.True(fixture.Played);
        var sheet = fixture.Home == club.Id ? fixture.Result!.HomeSheet : fixture.Result!.AwaySheet;
        Assert.Equal(11, sheet.Starters.Select(p => p.Id).Distinct().Count());
        Assert.All(sheet.Starters, p => Assert.Equal(club.Id, p.Club));
        Assert.Single(sheet.Starters, p => p.Position == Position.GK);
        Assert.DoesNotContain(w.Career.Inbox, i => i.Decision is DecisionKind.PickTeam or DecisionKind.ApproveSelection);
        // and the department log records the decision
        var entry = Assert.Single(w.Career.DepartmentLog, e => e.Department == Department.FirstTeam && e.Date == fixture.Date);
        Assert.Equal(w.PersonName(club.StaffIn(StaffRole.AssistantManager)!.Value), entry.Delegate);
    }

    [Fact(DisplayName = "AC-10b Manual selection uses the player's line-up, and asks for one when none is set")]
    public void AC10b_manual_selection()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        Delegates.SetDelegation(w, Department.FirstTeam, DelegationMode.Manual);
        var fixture = w.Fixtures.Where(f => f.Home == club.Id || f.Away == club.Id).OrderBy(f => f.Date).First();
        sim.AdvanceTo(fixture.Date.AddDays(-1));
        var ask = Assert.Single(w.Career!.Inbox, i => i.Decision == DecisionKind.PickTeam);
        Assert.True(ask.NeedsAction && ask.StopsTime);

        var squad = w.Squad(club.Id).Where(p => p.IsAvailable(fixture.Date)).ToList();
        var xi = squad.Where(p => p.Position == Position.GK).Take(1).Concat(squad.Where(p => p.Position != Position.GK).OrderBy(p => p.Ability).Take(10)).Select(p => p.Id).ToList();
        Assert.False(Delegates.SetSelection(w, xi.Take(10).ToList()).Ok);
        Assert.True(Delegates.SetSelection(w, xi).Ok);
        Assert.Equal(DecisionOutcome.Approved, ask.Outcome);

        sim.AdvanceDay();
        var sheet = fixture.Home == club.Id ? fixture.Result!.HomeSheet : fixture.Result!.AwaySheet;
        Assert.Equal(xi, sheet.Starters.Select(p => p.Id).ToList());
    }

    /// <summary>The player's squad lacks defenders and the only free agent is an expensive defender.</summary>
    private static (World W, GameSimulator Sim, Club Club, Player Target) ShortOfDefenders(long approvalLimit)
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        Delegates.SetDelegation(w, Department.Recruitment, DelegationMode.Automatic, approvalLimit);
        foreach (var p in w.Squad(club.Id).Where(p => p.Position == Position.DF).Skip(5).ToList())
        {
            w.Release(p, ContractStatus.Terminated);
            p.Retired = true;
        }
        var target = WorldGenerator.NewPlayer(w, Rng.For(1, "test-df"), Position.DF, 1998, 14);
        target.Tackling = target.Positioning = target.Pace = target.Passing = target.Stamina = 15;
        target.FreeAgentSince = w.Date;
        w.InvalidateRosters();
        return (w, sim, club, target);
    }

    [Fact(DisplayName = "AC-11 Above the approval limit the delegate asks instead of signing, and Continue stops on it")]
    public void AC11_approval_limit()
    {
        // Given recruitment delegated (Automatic) with a £500k approval limit
        var (w, sim, club, target) = ShortOfDefenders(500_000);
        long cost = Economics.MarketWage(w, target.Ability, club.Id) * 52;
        Assert.True(cost > 500_000, $"first-year cost {cost:N0}");

        // When the delegate wants to sign a player costing more than the limit
        var stop = CareerCommands.Continue(sim, maxDays: 10);

        // Then an inbox decision is created instead of a signing, and Continue stops on it
        var decision = Assert.Single(stop.StoppedOn, i => i.Decision == DecisionKind.SignPlayer);
        Assert.Equal(1, stop.DaysAdvanced);
        Assert.Equal(target.Id.Value, decision.Subject);
        Assert.Equal(cost, decision.Amount);
        Assert.Null(target.Club);
        // and approving it signs the player
        Assert.True(Delegates.Resolve(w, decision.Id, approve: true).Ok);
        Assert.Equal(club.Id, target.Club);
        Assert.False(decision.NeedsAction);
    }

    [Fact(DisplayName = "AC-11b Within the approval limit the delegate signs and reports it")]
    public void AC11b_within_limit()
    {
        var (w, sim, club, target) = ShortOfDefenders(50_000_000);
        sim.AdvanceDay();
        Assert.Equal(club.Id, target.Club);
        Assert.Contains(w.Career!.DepartmentLog, e => e.Department == Department.Recruitment && e.Action == $"Signed {target.Name}");
        Assert.Contains(w.Career.Inbox, i => i.Category == InboxCategory.Recruitment && !i.StopsTime);
    }

    [Fact(DisplayName = "AC-12 Taking control (Manual) stops the delegate at once")]
    public void AC12_take_control()
    {
        // Given recruitment in Automatic mode with a pending proposal
        var (w, sim, club, target) = ShortOfDefenders(500_000);
        sim.AdvanceDay();
        var pending = Assert.Single(w.Career!.PendingDecisions);
        int logBefore = w.Career.DepartmentLog.Count(e => e.Department == Department.Recruitment);

        // When the player switches the department to Manual
        Delegates.SetDelegation(w, Department.Recruitment, DelegationMode.Manual);

        // Then no further delegate actions occur in that department
        Assert.Equal(DecisionOutcome.Superseded, pending.Outcome);
        sim.AdvanceDays(20);
        Assert.NotEqual(club.Id, target.Club); // an AI club may sign him; the player's delegate must not
        if (target.Club is not null) w.Release(target, ContractStatus.Terminated);
        Assert.DoesNotContain(w.Career.PendingDecisions, i => i.Decision == DecisionKind.SignPlayer);
        Assert.Equal(logBefore, w.Career.DepartmentLog.Count(e => e.Department == Department.Recruitment));
        // and the player can still sign the player personally (with room in the wage budget)
        long wage = Economics.MarketWage(w, target.Ability, club.Id);
        club.WageBudget = Economics.WeeklyWageBill(w, club.Id) + wage;
        Assert.False(Delegates.SignFreeAgent(w, target.Id, wage - 1, 2).Ok);
        Assert.True(Delegates.SignFreeAgent(w, target.Id, wage, 2).Ok);
        Assert.Equal(club.Id, target.Club);
    }

    [Fact(DisplayName = "Ask me: recruitment proposals wait for the player, and a rejected player is not proposed again")]
    public void AskMe_recruitment()
    {
        var (w, sim, club, target) = ShortOfDefenders(50_000_000);
        Delegates.SetDelegation(w, Department.Recruitment, DelegationMode.AskMe);
        var stop = CareerCommands.Continue(sim, 5);
        var ask = Assert.Single(stop.StoppedOn, i => i.Decision == DecisionKind.SignPlayer);
        Assert.Contains("asks for your approval", ask.Body);
        Assert.True(Delegates.Resolve(w, ask.Id, approve: false).Ok);
        Assert.False(Delegates.Resolve(w, ask.Id, approve: true).Ok); // already answered
        Assert.False(Delegates.Resolve(w, 9_999, approve: true).Ok);
        sim.AdvanceDays(20);
        Assert.NotEqual(club.Id, target.Club);
        Assert.DoesNotContain(w.Career!.Inbox, i => i.Decision == DecisionKind.SignPlayer && i.Id != ask.Id);
    }

    [Fact(DisplayName = "A proposal lapses when the player signs elsewhere or the decision expires")]
    public void Proposal_lapses()
    {
        var (w, sim, _, target) = ShortOfDefenders(1);
        sim.AdvanceDay();
        var ask = Assert.Single(w.Career!.PendingDecisions);
        w.Sign(target, w.Clubs.First(c => c.Id != w.Career.Club).Id, new DateOnly(2028, 6, 30), 1_000);
        Assert.False(Delegates.Resolve(w, ask.Id, approve: true).Ok);
        Assert.Equal(DecisionOutcome.Expired, ask.Outcome);
    }

    [Fact(DisplayName = "Contracts run manually: the player is told which contracts expire, and renews them personally")]
    public void Manual_contracts()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        Delegates.SetDelegation(w, Department.Contracts, DelegationMode.Manual);
        sim.AdvanceTo(new DateOnly(2027, 5, 1));
        var notice = Assert.Single(w.Career!.Inbox, i => i.Category == InboxCategory.Contracts && i.Title.EndsWith("expire on 30 June", StringComparison.Ordinal));
        Assert.True(notice.StopsTime);
        var expiry = new DateOnly(2027, 6, 30);
        var expiring = w.Squad(club.Id).Where(p => w.ActiveContract(p.Id)!.End <= expiry).ToList();
        Assert.NotEmpty(expiring);
        var keep = expiring[0];
        long wage = Economics.MarketWage(w, keep.Ability, club.Id);
        Assert.False(Delegates.RenewContract(w, keep.Id, wage - 1, 2).Ok);
        Assert.False(Delegates.RenewContract(w, keep.Id, wage, 9).Ok);
        Assert.False(Delegates.RenewContract(w, w.Squad(w.Clubs[0].Id)[0].Id, wage, 2).Ok);
        Assert.True(Delegates.RenewContract(w, keep.Id, wage, 2).Ok);
        sim.AdvanceTo(new DateOnly(2027, 7, 1));
        Assert.Equal(club.Id, keep.Club);
        Assert.All(expiring.Skip(1), p => Assert.NotEqual(club.Id, p.Club));
    }

    [Fact(DisplayName = "Contracts on Ask me: each renewal is a decision, and approving it extends the contract")]
    public void AskMe_contracts()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        Delegates.SetDelegation(w, Department.Contracts, DelegationMode.AskMe);
        sim.AdvanceTo(new DateOnly(2027, 5, 1));
        var asks = w.Career!.PendingDecisions.Where(i => i.Decision == DecisionKind.RenewContract).ToList();
        Assert.NotEmpty(asks);
        var p = w.Player(new PersonId(asks[0].Subject));
        Assert.True(Delegates.Resolve(w, asks[0].Id, approve: true).Ok);
        Assert.Equal(new DateOnly(2027 + asks[0].Years, 6, 30), w.ActiveContract(p.Id)!.End);
        Assert.Equal(asks[0].Wage, w.ActiveContract(p.Id)!.WeeklyWage);
    }

    [Fact(DisplayName = "Selection on Ask me: the assistant proposes a team; rejecting it uses the player's own line-up")]
    public void AskMe_selection()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        Delegates.SetDelegation(w, Department.FirstTeam, DelegationMode.AskMe);
        var fixture = w.Fixtures.Where(f => f.Home == club.Id || f.Away == club.Id).OrderBy(f => f.Date).First();
        sim.AdvanceTo(fixture.Date.AddDays(-1));
        var ask = Assert.Single(w.Career!.Inbox, i => i.Decision == DecisionKind.ApproveSelection);
        Assert.StartsWith("Proposed XI:", ask.Body);
        var squad = w.Squad(club.Id).Where(p => p.IsAvailable(fixture.Date)).ToList();
        var xi = squad.Where(p => p.Position == Position.GK).Skip(1).Take(1).Concat(squad.Where(p => p.Position != Position.GK).Take(10)).Select(p => p.Id).ToList();
        Assert.True(Delegates.SetSelection(w, xi, [xi[0]]).Ok);
        Delegates.Resolve(w, ask.Id, approve: false);
        sim.AdvanceDay();
        var sheet = fixture.Home == club.Id ? fixture.Result!.HomeSheet : fixture.Result!.AwaySheet;
        Assert.Equal(xi, sheet.Starters.Select(p => p.Id).ToList());
    }

    [Fact(DisplayName = "Manual selection without a line-up: the assistant steps in and says so")]
    public void Manual_selection_fallback()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        Delegates.SetDelegation(w, Department.FirstTeam, DelegationMode.Manual);
        var fixture = w.Fixtures.Where(f => f.Home == club.Id || f.Away == club.Id).OrderBy(f => f.Date).First();
        sim.AdvanceTo(fixture.Date);
        Assert.True(fixture.Played);
        Assert.Contains(w.Career!.Inbox, i => i.Title == "The assistant picked the team");
        Assert.Equal(DecisionOutcome.Expired, w.Career.Inbox.Single(i => i.Decision == DecisionKind.PickTeam).Outcome);
    }

    [Fact(DisplayName = "Starting unemployed: apply rules, and declining an offer lets the club appoint someone else")]
    public void Unemployed_start_and_decline()
    {
        var (w, sim) = TestWorlds.New();
        var target = w.Clubs.First(c => w.Tier(c.Id) == 3);
        Assert.False(CareerCommands.Apply(w, target.Id).Ok); // no career yet
        var career = CareerCommands.Start(w, null, reputation: target.Reputation);
        Assert.Throws<InvalidOperationException>(() => CareerCommands.Start(w, null));
        Assert.Contains(career.Inbox, i => i.Title == "Looking for a club");
        Assert.False(CareerCommands.Apply(w, target.Id).Ok); // not vacant
        Assert.False(Delegates.SetSelection(w, []).Ok);
        Assert.False(Delegates.SignFreeAgent(w, new PersonId(0), 1, 1).Ok);

        BoardRoom.Dismiss(w, target, BoardRoom.Rule.SeasonEnd, BoardRoom.Assess(w, target));
        var record = new ManagerStint { Manager = career.Manager, Club = w.Clubs[0].Id, Start = w.Date.AddYears(-3), Tier = 1, End = w.Date.AddDays(-1), EndReason = StintEnd.Resigned, Played = 100, Won = 70, Lost = 30, ExpectedPoints = 140 };
        w.Stints.Add(record);
        if (!career.Applications.Contains(target.Id.Value)) Assert.True(CareerCommands.Apply(w, target.Id).Ok);
        InboxItem? offer = null;
        for (int i = 0; i < 30 && offer is null; i++)
        {
            sim.AdvanceDay();
            offer = career.PendingDecisions.FirstOrDefault(d => d.Decision == DecisionKind.JobOffer);
        }
        Assert.NotNull(offer);
        Assert.False(CareerCommands.Apply(w, target.Id).Ok); // already offered
        Assert.True(Delegates.Resolve(w, offer!.Id, approve: false).Ok);
        Assert.NotNull(target.Manager);
        Assert.NotEqual(career.Manager, target.Manager);
        Assert.Null(career.Club);
        var quiet = new ContinueResult(3, []);
        Assert.Equal("Reached the day limit.", quiet.Reason);
        Assert.True(CareerCommands.Continue(sim, 3).DaysAdvanced is >= 1 and <= 3);
    }

    [Fact(DisplayName = "An unanswered job offer expires and the club appoints someone else")]
    public void Offer_expires()
    {
        var (w, sim) = TestWorlds.New();
        var target = w.Clubs.First(c => w.Tier(c.Id) == 3);
        var career = CareerCommands.Start(w, null, reputation: target.Reputation);
        w.Stints.Add(new ManagerStint { Manager = career.Manager, Club = w.Clubs[0].Id, Start = w.Date.AddYears(-3), Tier = 1, End = w.Date.AddDays(-1), EndReason = StintEnd.Resigned, Played = 100, Won = 70, Lost = 30, ExpectedPoints = 140 });
        BoardRoom.Dismiss(w, target, BoardRoom.Rule.SeasonEnd, BoardRoom.Assess(w, target));
        if (!career.Applications.Contains(target.Id.Value)) CareerCommands.Apply(w, target.Id);
        sim.AdvanceDays(21 + ManagerMarket.OfferDays + 1);
        var offer = Assert.Single(career.Inbox, i => i.Decision == DecisionKind.JobOffer);
        Assert.Equal(DecisionOutcome.Expired, offer.Outcome);
        Assert.NotNull(target.Manager);
        Assert.NotEqual(career.Manager, target.Manager);
    }

    [Fact(DisplayName = "A board does not re-hire a manager it dismissed recently")]
    public void No_rehire_after_recent_dismissal()
    {
        var w = WorldGenerator.Generate(1234);
        var club = w.Clubs[30];
        var sacked = club.Manager!.Value;
        BoardRoom.Dismiss(w, club, BoardRoom.Rule.UltimatumFailed, BoardRoom.Assess(w, club));
        Assert.DoesNotContain(ManagerMarket.RankCandidates(w, club), c => c.Manager.Id == sacked);
        // Another club of similar standing still considers them.
        var similar = w.Clubs.First(c => c.Id != club.Id && c.Manager is not null && Math.Abs(c.Reputation - club.Reputation) < 500);
        BoardRoom.Dismiss(w, similar, BoardRoom.Rule.UltimatumFailed, BoardRoom.Assess(w, similar));
        Assert.Contains(ManagerMarket.RankCandidates(w, similar), c => c.Manager.Id == sacked);
    }

    // ---------------------------------------------------------------- board

    [Fact(DisplayName = "AC-19 The monthly board update gives each confidence component with a specific reason")]
    public void AC19_board_feedback()
    {
        // Given the player's club
        var (w, sim, _) = TestWorlds.WithCareer();
        // When a month end passes
        sim.AdvanceTo(new DateOnly(2026, 10, 1));
        // Then the inbox contains an update with the results, finances and objectives components and a reason for each
        var update = w.Career!.Inbox.Last(i => i.Category == InboxCategory.Board && i.Title.StartsWith("Board update", StringComparison.Ordinal));
        Assert.Equal(new DateOnly(2026, 10, 1), update.Date);
        Assert.Contains("Confidence:", update.Body);
        Assert.Matches(@"Results \(\d+\): \d+ points from the last \d+ games", update.Body);
        Assert.Matches(@"Finances \(\d+\): Wage spend is \d+% of budget", update.Body);
        Assert.Matches(@"Objectives \(\d+\): .+: currently \d+(st|nd|rd|th)", update.Body);
        Assert.True(update.StopsTime);
    }

    /// <summary>Makes the board's position hopeless: ultimatum expired, ten straight defeats, high expectations.</summary>
    private static void Collapse(Club club)
    {
        var b = club.Board;
        b.MatchesInCharge = 10; b.Confidence = 10; b.UltimatumMatchesLeft = 0; b.ExpectedPpg = 2.0;
        b.RecentPoints.Clear(); b.RecentPoints.AddRange(Enumerable.Repeat((byte)0, 10));
    }

    [Fact(DisplayName = "AC-20 Dismissal after a failed ultimatum, with an explanatory letter and career history")]
    public void AC20_dismissal()
    {
        // Given confidence below 20 and an expired ultimatum
        var (w, sim, club) = TestWorlds.WithCareer();
        var human = w.Career!.Manager;
        Collapse(club);

        // When the next weekly review runs
        sim.AdvanceTo(new DateOnly(2026, 7, 5)); // Sunday

        // Then the player is dismissed
        Assert.Null(w.Career.Club);
        Assert.Null(club.Manager);
        Assert.NotNull(club.Caretaker);
        // and the letter states the triggering rule and the component scores
        var letter = Assert.Single(w.Career.Inbox, i => i.Title == $"Dismissed by {club.Name}");
        Assert.Contains("Rule 1", letter.Body);
        Assert.Matches(@"Confidence: \d+/100 \(results \d+, finances \d+, objectives \d+\)", letter.Body);
        Assert.Contains("Compensation paid", letter.Body);
        // and the career history records the stint
        var stint = Assert.Single(w.Stints, s => s.Manager == human);
        Assert.Equal((StintEnd.Dismissed, (DateOnly?)new DateOnly(2026, 7, 5)), (stint.EndReason, stint.End));
        Assert.StartsWith("Rule 1", stint.EndDetail);
        Assert.Equal(ContractStatus.Terminated, w.Contracts.Single(c => c.Person == human).Status);
    }

    [Fact(DisplayName = "AC-20b No dismissal in the first 8 matches of an appointment (except for finances)")]
    public void AC20b_protected_start()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        Collapse(club);
        club.Board.MatchesInCharge = 3;
        sim.AdvanceTo(new DateOnly(2026, 7, 5));
        Assert.Equal(club.Id, w.Career!.Club);
    }

    [Fact(DisplayName = "AC-21 After a dismissal the club carries on: new manager, same squad, staff and stadium")]
    public void AC21_club_continues()
    {
        // Given the player was dismissed
        var (w, sim, club) = TestWorlds.WithCareer();
        Collapse(club);
        sim.AdvanceTo(new DateOnly(2026, 7, 5));
        Assert.Null(club.Manager);
        var staff = club.StaffByRole.ToArray();
        var staffContracts = staff.Select(s => w.ActiveContract(s!.Value)!.Id).ToList();
        var squad = w.Squad(club.Id).Select(p => p.Id).ToHashSet();
        var stands = club.Stands.Select(s => (s.Side, s.Capacity, s.Status)).ToList();
        var division = club.Competition;

        // When 30 days pass
        sim.AdvanceDays(30);

        // Then the club has a new manager
        Assert.NotNull(club.Manager);
        Assert.NotEqual(w.Career!.Manager, club.Manager);
        Assert.Equal(club.Id, w.Stints[club.CurrentStint!.Value].Club);
        // and its staff, contracts, squad and stadium are unchanged except for normal simulation
        Assert.Equal(staff, club.StaffByRole);
        Assert.Equal(staffContracts, staff.Select(s => w.ActiveContract(s!.Value)!.Id).ToList());
        Assert.True(w.Squad(club.Id).Count(p => squad.Contains(p.Id)) >= squad.Count - 2);
        Assert.Equal(stands, club.Stands.Select(s => (s.Side, s.Capacity, s.Status)).ToList());
        Assert.Equal(division, club.Competition);
    }

    [Fact(DisplayName = "AC-22 Time advances normally while the player is unemployed, and vacancies are listed")]
    public void AC22_unemployed_time_advances()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        Collapse(club);
        sim.AdvanceTo(new DateOnly(2026, 7, 5));
        Assert.Contains(ManagerMarket.Vacancies(w), v => v.Club == club.Id);

        // When the unemployed player presses Continue until the season is under way
        while (w.Date < new DateOnly(2026, 9, 1))
        {
            var r = CareerCommands.Continue(sim, 30);
            Assert.True(r.DaysAdvanced >= 1);
            foreach (var offer in w.Career!.PendingDecisions.Where(i => i.Decision == DecisionKind.JobOffer).ToList())
                Delegates.Resolve(w, offer.Id, approve: false);
        }

        // Then the world simulates normally
        Assert.Null(w.Career!.Club);
        Assert.True(w.Fixtures.Count(f => f.Played) > 100);
        Assert.All(w.Clubs, c => Assert.True(c.Manager is not null || c.VacantSince >= new DateOnly(2026, 8, 1)));
    }

    [Fact(DisplayName = "AC-23 Re-employment: apply, receive an offer, accept, and manage in the same world")]
    public void AC23_reemployment()
    {
        // Given an unemployed player (sacked by their first club) with a good record over 100 matches
        var (w, sim, first) = TestWorlds.WithCareer();
        var career = w.Career!;
        Collapse(first);
        sim.AdvanceTo(new DateOnly(2026, 7, 5));
        Assert.Null(career.Club);
        Assert.DoesNotContain(first.Id.Value, career.Applications);
        var record = w.Stints.Single(s => s.Manager == career.Manager);
        record.Played = 100; record.Won = 70; record.Drawn = 0; record.Lost = 30; record.ExpectedPoints = 140;
        var honours = w.Honours.Count;

        // and an open vacancy at a third-tier club whose reputation the player matches
        var target = w.Clubs.First(c => w.Tier(c.Id) == 3 && c.Manager is not null);
        w.Manager(career.Manager).Reputation = target.Reputation;
        BoardRoom.Dismiss(w, target, BoardRoom.Rule.SeasonEnd, BoardRoom.Assess(w, target));
        if (!career.Applications.Contains(target.Id.Value)) Assert.True(CareerCommands.Apply(w, target.Id).Ok);
        Assert.False(CareerCommands.Apply(w, target.Id).Ok); // only once

        // When the club's board decides and ranks the player first
        InboxItem? offer = null;
        for (int i = 0; i < 6 && offer is null; i++)
        {
            CareerCommands.Continue(sim, 10);
            offer = career.PendingDecisions.FirstOrDefault(d => d.Decision == DecisionKind.JobOffer && d.Subject == target.Id.Value);
        }

        // Then an offer arrives, and accepting it moves the career to the new club
        Assert.NotNull(offer);
        Assert.True(Delegates.Resolve(w, offer!.Id, approve: true).Ok);
        Assert.Equal(target.Id, career.Club);
        Assert.Equal(career.Manager, target.Manager);
        Assert.Contains(career.Inbox, i => i.Title == $"Welcome to {target.Name}");
        // and the old club's history is intact
        var stints = w.Stints.Where(s => s.Manager == career.Manager).ToList();
        Assert.Equal([first.Id, target.Id], stints.Select(s => s.Club).ToList());
        Assert.Equal(StintEnd.Dismissed, stints[0].EndReason);
        Assert.Equal(honours, w.Honours.Count);
        Assert.NotEqual(career.Manager, first.Manager);
    }

    // ---------------------------------------------------------------- board rules and expectations

    [Fact(DisplayName = "Objectives fit each club: avoid relegation only where relegation exists")]
    public void Objectives_fit_the_division()
    {
        var w = WorldGenerator.Generate(1234);
        foreach (var club in w.Clubs)
        {
            var o = club.Board.Objectives;
            Assert.Equal(2, o.Count);
            Assert.Equal(ObjectiveKind.FinishAtOrAbove, o[0].Kind);
            int tier = w.Tier(club.Id);
            if (tier == 3) Assert.NotEqual("Avoid relegation", o[0].Text);
            if (o[0].Text == "Avoid relegation") Assert.Equal(Importance.Critical, o[0].Importance);
        }
        Assert.Contains(w.Clubs, c => c.Board.Objectives[0].Text == "Avoid relegation");
        Assert.Contains(w.Clubs, c => c.Board.Objectives[0].Text == "Achieve promotion");
        var tier1 = w.Competitions[0];
        Assert.Single(tier1.Clubs, c => w.Club(c).Board.Objectives[0].Text == "Win the league");
    }

    [Fact(DisplayName = "An objective is mathematically failed only when enough clubs are out of reach")]
    public void Mathematical_failure()
    {
        var comp = new LeagueCompetition
        {
            Id = new CompetitionId(0), Name = "Test", Tier = 1, Rules = new CompetitionRules { Size = 4 }, Economics = Economics.ForTier(1),
        };
        // 6 rounds; after 5 each club has one match left (max +3 points).
        TableRow Row(int id, int pts) => new() { Club = new ClubId(id), Played = 5, Points = pts };
        var table = new List<TableRow> { Row(0, 15), Row(1, 14), Row(2, 3), Row(3, 2) };
        var w = WorldGenerator.Generate(1);
        Assert.True(BoardRoom.MathematicallyFailed(w, comp, table, new ClubId(3), target: 2));
        Assert.True(BoardRoom.MathematicallyFailed(w, comp, table, new ClubId(2), target: 2));
        Assert.False(BoardRoom.MathematicallyFailed(w, comp, table, new ClubId(2), target: 3));
        Assert.False(BoardRoom.MathematicallyFailed(w, comp, table, new ClubId(1), target: 1)); // 14 + 3 > 15
    }

    [Fact(DisplayName = "Rule 4: wage spend above 130% for two months after a warning ends in dismissal")]
    public void Rule4_financial_breach()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        club.Board.WageBillAtAppointment = 0;
        club.WageBudget = Economics.WeeklyWageBill(w, club.Id) / 2;
        sim.AdvanceTo(new DateOnly(2026, 8, 1));
        Assert.Contains(w.Career!.Inbox, i => i.Title == "Warning: wage spend");
        Assert.Equal(club.Id, w.Career.Club);
        club.WageBudget = Economics.WeeklyWageBill(w, club.Id) / 2;
        sim.AdvanceTo(new DateOnly(2026, 10, 1));
        Assert.Null(w.Career.Club);
        Assert.StartsWith("Rule 4", w.Stints.Single(s => s.Manager == w.Career.Manager).EndDetail);
    }

    [Fact(DisplayName = "Inherited overspend is not held against a new manager")]
    public void Inherited_overspend_is_excused()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.Board.WageBillAtAppointment = Economics.WeeklyWageBill(w, club.Id);
        club.WageBudget = club.Board.WageBillAtAppointment / 2;
        Assert.Equal(1.0, BoardRoom.JudgedWageRatio(w, club), 3);
    }

    [Fact(DisplayName = "AC-26b Determinism with a player career: same seed and same choices give the same world")]
    public void AC26b_determinism_with_career()
    {
        ulong Run()
        {
            var (w, sim, _) = TestWorlds.WithCareer(seed: 99);
            while (w.Date < new DateOnly(2027, 8, 1))
            {
                CareerCommands.Continue(sim, 60);
                foreach (var d in w.Career!.PendingDecisions.ToList()) Delegates.Resolve(w, d.Id, approve: true);
                if (w.Career.Club is null)
                    foreach (var v in ManagerMarket.Vacancies(w)) CareerCommands.Apply(w, v.Club);
            }
            return w.ComputeHash();
        }
        Assert.Equal(Run(), Run());
    }
}
