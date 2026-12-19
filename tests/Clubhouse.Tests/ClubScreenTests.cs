using Clubhouse.App;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;
using static Clubhouse.Tests.AppTests;

namespace Clubhouse.Tests;

/// <summary>Slice S3b: the club screens, driven the way the window drives them. Every change is a journalled command.</summary>
public sealed class ClubScreenTests : IDisposable
{
    readonly TempDir _dir = new();
    readonly GameWorker _worker = new();
    /// <summary>Every command the screens sent, as the journal records them.</summary>
    readonly List<GameCommand> _journal = [];
    static readonly string[] ShortStatuses = ["Free agent", "Under contract", "Transfer-listed", "On loan", "Injured until 1 Aug"];
    static readonly string[] KindStatuses = ["Free agent", "Transfer-listed", "Injured until 1 Aug", "On loan", "Under contract"];

    public void Dispose()
    {
        _worker.Dispose();
        _dir.Dispose();
    }

    async Task<(ShellViewModel Shell, SavedGame Game, Club Club)> Career()
    {
        var (shell, game) = await NewCareer(new CareerStore(_dir.Path), _worker);
        game.Session.CommandRecorded += e => _journal.Add(e.Command);
        return (shell, game, shell.World.Club(shell.World.Career!.Club!.Value));
    }

    /// <summary>Release a player so there is a free agent to sign (a new world has none until 30 June).</summary>
    static void MakeFreeAgent(World w, Club notHere)
    {
        var p = w.ActivePlayers.First(p => p.Club is { } c && c != notHere.Id && p.LoanId is null && p.Ability > 8);
        w.Release(p, ContractStatus.Terminated);
    }

    [Fact(DisplayName = "S3b Reading the club screens changes nothing in the world")]
    public async Task Screens_are_read_only()
    {
        var (shell, _, _) = await Career();
        using var _ = shell;
        ulong before = shell.World.ComputeHash();
        foreach (var page in shell.Pages)
        {
            for (int tab = 0; tab < Math.Max(1, page.SubTabs.Count); tab++)
            {
                page.SelectedSubTab = tab;
                page.Refresh(shell.World);
            }
            page.SelectedSubTab = 0;
        }
        shell.Scouting.SelectedPlayer = shell.Scouting.Players[0];
        shell.Stadium.Seats = 5_000;
        shell.Tactics.AssistantsPickCommand.Execute(null);
        Assert.Equal(before, shell.World.ComputeHash());
    }

    [Fact(DisplayName = "S3b Tactics: change the tactic, fill the line-up from the assistant's pick, and save it")]
    public async Task Tactics()
    {
        var (shell, _, club) = await Career();
        using var _ = shell;
        var t = shell.Tactics;
        Assert.Equal(["Tactic", "Line-up"], t.SubTabs);
        Assert.StartsWith("In use: ", t.Current, StringComparison.Ordinal);
        Assert.Equal(club.Tactic.Formation, (Formation)t.PickedFormation!.Value);
        Assert.False(t.Changed);

        var before = club.Tactic;
        t.PickedFormation = t.Formations.Single(f => f.Name == "4-3-3");
        t.PickedPressing = t.Pressings.Single(p => p.Name == (before.Pressing == Pressing.High ? "Low" : "High"));
        Assert.True(t.Changed);
        Assert.NotEmpty(t.FormationHint);
        await t.ApplyTacticCommand.ExecuteAsync(null);
        Assert.Equal(before with { Formation = Formation.F433, Pressing = before.Pressing == Pressing.High ? Pressing.Low : Pressing.High }, club.Tactic);
        Assert.Equal("good", t.FeedbackKind);
        Assert.False(t.Changed);

        t.SelectedSubTab = 1;
        Assert.True(t.ShowLineup);
        Assert.Contains("assistant picks", t.SelectionNote, StringComparison.Ordinal);
        Assert.NotNull(t.LineupProblem);
        Assert.False(t.SaveLineupCommand.CanExecute(null));
        t.AssistantsPickCommand.Execute(null);
        Assert.Null(t.LineupProblem);
        Assert.Equal(11, t.Players.Count(p => p.Starts));
        Assert.Equal(3, t.Players.Count(p => p.Starts && p.Position == "FW"));   // the pick follows the new 4-3-3

        // A second keeper in the XI is caught before it reaches the game
        var spareKeeper = t.Players.First(p => p.Position == "GK" && !p.Starts);
        spareKeeper.Starts = true;
        t.Players.First(p => p.Starts && p.Position == "DF").Starts = false;
        Assert.Equal("Pick exactly one goalkeeper to start.", t.LineupProblem);
        spareKeeper.OnBench = true;   // ticking the bench takes him out of the XI
        Assert.False(spareKeeper.Starts);
        t.Players.First(p => !p.Starts && !p.OnBench && p.Position == "DF" && p.Available).Starts = true;
        Assert.Null(t.LineupProblem);

        await t.SaveLineupCommand.ExecuteAsync(null);
        Assert.Equal("good", t.FeedbackKind);
        var career = shell.World.Career!;
        Assert.Equal(t.Players.Where(p => p.Starts).Select(p => p.Id).Order(), career.SelectedStarters!.Select(p => p.Value).Order());
        Assert.Contains(spareKeeper.Id, career.SelectedBench!.Select(p => p.Value));
        Assert.Contains(_journal, c => c is SetSelection);
        Assert.Contains(_journal, c => c is SetTactic { Formation: Formation.F433 });

        // The saved line-up is what the sheet shows next time
        t.ClearLineupCommand.Execute(null);
        shell.Refresh();
        Assert.Equal(11, t.Players.Count(p => p.Starts));
    }

    [Fact(DisplayName = "S3b Staff: dismiss and hire, delegate a department, and read the log")]
    public async Task Staff()
    {
        var (shell, _, club) = await Career();
        using var _ = shell;
        var s = shell.Staff;
        Assert.Equal(5, s.Members.Count);
        Assert.All(s.Members, m => Assert.False(m.Vacant));

        s.SelectedMember = s.Members.Single(m => m.RoleKey == StaffRole.HeadPhysio);
        Assert.True(s.CanDismiss);
        Assert.Contains("severance", s.Severance, StringComparison.Ordinal);
        Assert.Equal(5, s.Card!.Attributes.Count);
        long balance = club.Balance;
        await s.DismissCommand.ExecuteAsync(null);
        Assert.Equal("good", s.FeedbackKind);
        Assert.Null(club.StaffIn(StaffRole.HeadPhysio));
        Assert.True(club.Balance < balance);
        Assert.True(s.Members.Single(m => m.RoleKey == StaffRole.HeadPhysio).Vacant);
        Assert.Equal("Vacant", s.Card!.Name);   // the picked role stays picked, now empty
        Assert.False(s.CanDismiss);

        s.SelectedSubTab = 1;
        s.CandidateRole = s.Roles.Single(r => r.Value == (int)StaffRole.HeadPhysio);
        Assert.NotEmpty(s.Candidates);
        Assert.All(s.Candidates, c => Assert.Equal(StaffRole.HeadPhysio, c.RoleKey));
        s.SelectedCandidate = s.Candidates[^1];   // the cheapest is surely affordable
        Assert.Equal(s.Candidates[^1].WeeklyWage, (long)s.HireWage);
        Assert.Null(s.HireBlocked);
        await s.HireCommand.ExecuteAsync(null);
        Assert.Equal("good", s.FeedbackKind);
        Assert.NotNull(club.StaffIn(StaffRole.HeadPhysio));

        // A filled role can't be hired into
        s.CandidateRole = s.Roles.Single(r => r.Value == (int)StaffRole.ChiefScout);
        s.SelectedCandidate = s.Candidates[0];
        Assert.NotNull(s.HireBlocked);

        s.SelectedSubTab = 2;
        var recruitment = s.Departments.Single(d => d.Department == Department.Recruitment);
        Assert.True(recruitment.HasLimit);
        Assert.False(s.Departments.Single(d => d.Department == Department.FirstTeam).HasLimit);
        recruitment.Mode = recruitment.Modes.Single(m => m.Value == (int)DelegationMode.AskMe);
        recruitment.Limit = 250_000;
        await recruitment.ApplyCommand.ExecuteAsync(null);
        Assert.Equal(DelegationMode.AskMe, shell.World.Career![Department.Recruitment].Mode);
        Assert.Equal(250_000, shell.World.Career[Department.Recruitment].ApprovalLimit);
        Assert.Contains(_journal, c => c is HireStaff);
        Assert.Contains(_journal, c => c is DismissStaff);
    }

    [Fact(DisplayName = "S3b Scouting: search by name and position, judge as the scout does, sign a free agent and ask to borrow")]
    public async Task Scouting()
    {
        var (shell, _, club) = await Career();
        using var _ = shell;
        var s = shell.Scouting;
        var w = shell.World;
        Assert.Equal(ScoutingViewModel.MaxRows, s.Players.Count);
        Assert.DoesNotContain(s.Players, r => w.Player(new PersonId(r.Id)).Club == club.Id);
        Assert.Equal(s.Players.OrderByDescending(r => r.Ability).Select(r => r.Id), s.Players.Select(r => r.Id));

        // Search by name or club, narrow by position and age
        var someone = s.Players[50];
        s.Search = someone.Name.Split(' ')[1];
        Assert.Contains(s.Players, r => r.Id == someone.Id);
        Assert.All(s.Players, r => Assert.True(r.Name.Contains(s.Search, StringComparison.OrdinalIgnoreCase) || r.Club.Contains(s.Search, StringComparison.OrdinalIgnoreCase)));
        s.Search = "";
        s.SelectedSubTab = 1;
        Assert.All(s.Players, r => Assert.Equal("GK", r.Position));
        s.AgeLimit = s.AgeLimits.Single(a => a.Value == 21);
        Assert.All(s.Players, r => Assert.True(r.Age <= 21));
        s.AgeLimit = s.AgeLimits[0];

        // The scout's estimate is his, not the truth (a stable error), and the panel offers what is possible
        s.SelectedSubTab = 0;
        Assert.Contains(s.Players, r => Math.Abs(r.Ability - Math.Round(w.Player(new PersonId(r.Id)).Ability, 1)) > 0.05);
        var contracted = s.Players.First(r => r.Status == "Under contract");
        s.SelectedPlayer = contracted;
        Assert.True(s.CanBid ^ s.IsBlocked);
        Assert.True(s.Fee > 0);
        Assert.Contains("±", s.Card!.Report, StringComparison.Ordinal);

        // Sign a free agent (with room in the wage budget)
        club.WageBudget += 1_000_000;
        MakeFreeAgent(w, club);
        s.SelectedSubTab = 5;
        Assert.All(s.Players, r => Assert.Equal("Free agent", r.Status));
        var free = s.Players[0];
        s.SelectedPlayer = free;
        Assert.True(s.CanSign);
        Assert.False(s.CanBid);
        Assert.True(s.NeedsTerms);
        await s.SignCommand.ExecuteAsync(null);
        Assert.Equal("good", s.FeedbackKind);
        Assert.Equal(club.Id, w.Player(new PersonId(free.Id)).Club);
        Assert.DoesNotContain(s.Players, r => r.Id == free.Id);   // he is yours now
        Assert.Contains(shell.Transfers.History, h => h.In && h.Kind == "Free transfer");

        // Ask to borrow: the answer is shown whatever it is
        s.SelectedSubTab = 0;
        s.SelectedPlayer = s.Players.FirstOrDefault(r => r.Status == "Under contract" && r.Age <= 21);
        if (s.CanLoan)
        {
            await s.BorrowCommand.ExecuteAsync(null);
            Assert.NotNull(s.Feedback);
            Assert.Contains(_journal, c => c is LoanIn);
        }
        Assert.Contains(_journal, c => c is SignFreeAgent);
    }

    [Fact(DisplayName = "S3b Squad panel: list and unlist, renew a contract, and lend a player out")]
    public async Task Squad_actions()
    {
        var (shell, _, club) = await Career();
        using var _ = shell;
        var squad = shell.Squad;
        var w = shell.World;
        squad.SelectedPlayer = squad.Players.OrderBy(p => p.Ability).First(p => p.Position == "MF");
        int id = squad.SelectedPlayer.Id;
        Assert.True(squad.CanManage);
        Assert.Equal("Put on the transfer list", squad.ListText);

        await squad.ToggleListedCommand.ExecuteAsync(null);
        Assert.True(w.Player(new PersonId(id)).Listed);
        Assert.Equal("Take off the transfer list", squad.ListText);
        Assert.Single(shell.Transfers.Listed);
        shell.Transfers.Listed[0].Unlist.Execute(null);
        await Idle(shell);
        Assert.False(w.Player(new PersonId(id)).Listed);
        Assert.Empty(shell.Transfers.Listed);

        // Renew: below his demand fails with a reason; at it, the contract runs on
        squad.RenewYears = 3;
        squad.RenewWage = 1;
        await squad.RenewCommand.ExecuteAsync(null);
        Assert.Equal("bad", squad.FeedbackKind);
        Assert.Contains("wants at least", squad.Feedback, StringComparison.Ordinal);
        squad.SelectedPlayer = null;
        squad.SelectedPlayer = squad.Players.Single(p => p.Id == id);
        await squad.RenewCommand.ExecuteAsync(null);
        Assert.Equal("good", squad.FeedbackKind);
        Assert.Equal(new DateOnly(w.SeasonYear + 4, 6, 30), w.ActiveContract(new PersonId(id))!.End);
        Assert.Contains(_journal, c => c is RenewContract { Years: 3 });

        // Lend him to a club in the division below
        club.WageBudget += 1_000_000;
        Assert.NotNull(squad.LoanClub);
        Assert.Equal(w.Tier(club.Id) + 1, w.Tier(new ClubId(squad.LoanClub.Value)));
        foreach (var to in squad.LoanClubs.Where(c => w.Tier(new ClubId(c.Value)) > w.Tier(club.Id)))
        {
            w.Club(new ClubId(to.Value)).WageBudget += 1_000_000;
        }
        squad.LoanShare = 100;
        await squad.LendOutCommand.ExecuteAsync(null);
        Assert.Equal("good", squad.FeedbackKind);
        shell.Loans.SelectedSubTab = 1;
        Assert.Single(shell.Loans.Loans);
        Assert.Null(shell.Loans.Empty);
        shell.Loans.SelectedSubTab = 0;
        Assert.Empty(shell.Loans.Loans);
        Assert.NotNull(shell.Loans.Empty);
    }

    [Fact(DisplayName = "S3b Finances, stadium and board: the season's money, a stand expansion, and what the board thinks")]
    public async Task Club_pages()
    {
        var (shell, _, club) = await Career();
        using var _ = shell;
        var f = shell.Finances;
        Assert.Equal(4, f.Tiles.Count);
        Assert.Equal(2, f.Wages.Count);
        await shell.Execute(new AdvanceDays(35));   // across a month end, when wages are paid
        Assert.NotEmpty(f.Spending);
        Assert.NotEmpty(f.Transactions);
        Assert.All(f.Spending, r => Assert.False(r.Income));
        Assert.Matches("^(Profit|Loss) so far: ", f.Net);
        f.SelectedSubTab = 1;
        Assert.True(f.ShowTransactions);

        var st = shell.Stadium;
        Assert.Equal(club.Stands.Length, st.Stands.Count);
        Assert.Equal(4, st.Tiles.Count);
        Assert.True(st.CanBuild);
        st.Side = st.Sides[0];
        st.Seats = 500;
        Assert.Contains("500 seats cost", st.Quote, StringComparison.Ordinal);
        Assert.Equal("good", st.ApprovalKind);   // well inside a tier-2 manager's authority
        st.Seats = 20_000;
        Assert.Contains("the board decides", st.Approval, StringComparison.Ordinal);
        st.Seats = 500;
        club.Balance += 10_000_000;
        await st.StartCommand.ExecuteAsync(null);
        Assert.Equal("good", st.FeedbackKind);
        Assert.Single(st.Projects);
        Assert.False(st.CanBuild);
        Assert.Contains("One project at a time", st.Busy, StringComparison.Ordinal);
        Assert.Contains(_journal, c => c is ExpandStand { Seats: 500 });

        var b = shell.Board;
        Assert.Equal(["Results", "Finances", "Objectives"], b.Confidence.Select(m => m.Name));
        Assert.True(b.Objectives.Count >= 2);
        Assert.Equal(4, b.Rules.Count);
        Assert.Equal(4, b.Character.Count);
        Assert.Contains($"{club.Board.Confidence:0}", b.Overall, StringComparison.Ordinal);
        Assert.True(b.HasWarnings);   // the first eight matches are protected, and the page says so
    }

    [Fact(DisplayName = "S3b Transfers and career: the window and budgets, decisions waiting, and your record")]
    public async Task Transfers_and_career()
    {
        var (shell, _, _) = await Career();
        using var _ = shell;
        var t = shell.Transfers;
        Assert.Equal("Open", t.Tiles[0].Value);   // a new career starts on 1 July
        Assert.False(t.HasDecisions);
        await shell.Execute(new SetDelegation(Department.Recruitment, DelegationMode.AskMe, 0));
        for (int i = 0; i < 20 && !t.HasDecisions; i++)
        {
            await shell.ContinueCommand.ExecuteAsync(null);
            await Idle(shell);
        }
        Assert.True(t.HasDecisions);
        t.Decisions[0].Open.Execute(null);
        await Idle(shell);
        Assert.Same(shell.Inbox, shell.SelectedPage);
        Assert.Equal(t.Decisions[0].Entry.Id, shell.Inbox.SelectedItem!.Id);

        var c = shell.Career;
        Assert.Equal(4, c.Tiles.Count);
        var stint = Assert.Single(c.Stints);
        Assert.Equal("Current", stint.Ended);
        Assert.StartsWith("Manager of ", c.Situation, StringComparison.Ordinal);
        Assert.All(c.Vacancies, v => Assert.False(v.CanApply));   // employed managers can't apply
        Assert.Contains("only while you are out of work", c.VacancyNote, StringComparison.Ordinal);
        Assert.NotNull(c.NoOffers);
    }

    [Fact(DisplayName = "S3b Pages show the less common states: debt, over budget, building work, warnings, a past career")]
    public async Task Uncommon_states()
    {
        var (shell, _, club) = await Career();
        using var _ = shell;
        var w = shell.World;
        var id = club.Id;

        // Finances: in debt and over the wage budget
        club.Balance = -1_000_000;
        club.WageBudget = 1;
        shell.Refresh();
        Assert.Equal(("In debt", "bad"), (shell.Finances.Tiles[0].Chip, shell.Finances.Tiles[0].ChipKind));
        Assert.Equal(("Over budget", "bad"), (shell.Finances.Tiles[2].Chip, shell.Finances.Tiles[2].ChipKind));
        Assert.All(Enum.GetValues<FinanceCategory>(), c => Assert.NotEmpty(FinancesViewModel.CategoryName(c)));
        Assert.Equal(Enum.GetValues<FinanceCategory>().Length, Enum.GetValues<FinanceCategory>().Select(FinancesViewModel.CategoryName).Distinct().Count());

        // Stadium: one stand being built, one closed, and a project in every state
        club.Balance = 50_000_000;
        club.Stands[0].Status = StandStatus.UnderConstruction;
        club.Stands[0].ClosedSeats = 1_000;
        club.Stands[1].Status = StandStatus.Closed;
        foreach (var status in Enum.GetValues<ProjectStatus>())
        {
            w.Projects.Add(new FacilityProject
            {
                Id = w.Projects.Count, Club = id, Stand = StandSide.North, Cost = 1_000_000, AddedSeats = 1_000, ClosedSeats = 500,
                Start = w.Date, End = w.Date.AddDays(90), Status = status,
            });
        }
        shell.Refresh();
        var st = shell.Stadium;
        Assert.StartsWith("Building: ", st.Stands[0].Status, StringComparison.Ordinal);
        Assert.Equal(("Closed", "warn"), (st.Stands[1].Status, st.Stands[1].StatusKind));
        Assert.Equal(["Proposed", "Cancelled", "Planned", "Board said no", "Finished", "Under way"], st.Projects.Select(p => p.Status));
        Assert.Equal(["neutral", "neutral", "info", "bad", "good", "info"], st.Projects.Select(p => p.StatusKind));
        Assert.DoesNotContain(" to ", st.Projects[3].Dates, StringComparison.Ordinal);   // a refusal has only a date
        Assert.NotNull(st.Busy);
        Assert.False(st.CanBuild);
        st.Seats = 30_000;
        Assert.True(st.ApprovalKind is "warn" or "bad");

        // Board: low confidence, every objective state, and every warning
        var b = club.Board;
        b.Confidence = 40;
        foreach (var (o, state) in b.Objectives.Zip([ObjectiveStatus.AtRisk, ObjectiveStatus.Failed])) o.Status = state;
        b.Objectives.Add(new Objective(b.Objectives[0].Kind, 1, Importance.Desirable, "Something achieved") { Status = ObjectiveStatus.Achieved });
        b.RecentPoints.AddRange([3, 1, 0]);
        b.MatchesInCharge = 20;
        b.UltimatumMatchesLeft = 1;
        b.WarningSent = true;
        b.WageWarningSent = true;
        shell.Refresh();
        var board = shell.Board;
        Assert.Equal("warn", board.MoodKind);
        Assert.Contains("4 points from your last 3", board.Recent, StringComparison.Ordinal);
        Assert.Equal(["warn", "bad", "good"], board.Objectives.Select(o => o.StatusKind).Take(3));
        Assert.Contains("Achieved", board.Objectives.Select(o => o.Status));
        Assert.Equal(3, board.Warnings.Count);
        Assert.Contains("1 more match,", board.Warnings[0], StringComparison.Ordinal);
        b.UltimatumMatchesLeft = 3;
        b.Confidence = 10;
        shell.Refresh();
        Assert.Equal("bad", board.MoodKind);
        Assert.Contains("3 more matches", board.Warnings[0], StringComparison.Ordinal);

        // Career: earlier jobs that ended every way
        var me = w.Career!.Manager;
        var other = w.Clubs.First(c => c.Id != id).Id;
        foreach (var (end, detail) in new[] { (StintEnd.Dismissed, "Poor results"), (StintEnd.Resigned, (string?)null), (StintEnd.Retired, null) })
        {
            w.Stints.Insert(0, new ManagerStint
            {
                Manager = me, Club = other, Start = w.Date.AddYears(-3), Tier = 3, End = w.Date.AddYears(-2),
                EndReason = end, EndDetail = detail, Played = 10, Won = 4, Drawn = 2, Lost = 4,
            });
        }
        shell.Refresh();
        var c = shell.Career;
        Assert.Equal(4, c.Stints.Count);
        Assert.Equal("1.40", c.Tiles[3].Value);
        Assert.Contains(c.Stints, s => s.Ended == "Dismissed: Poor results" && s.EndedKind == "bad");
        Assert.Contains(c.Stints, s => s.Ended == "Left");
        Assert.Contains(c.Stints, s => s.Ended == "Retired" && s.Dates.Contains(" to ", StringComparison.Ordinal));

        // Transfers: a sale and a loan coming back show in the history
        var sold = w.ActivePlayers.First(p => p.Club == id);
        w.Transfers.Add(new Transfer(w.Transfers.Count, w.Date, w.SeasonYear, sold.Id, id, other, 2_000_000, TransferKind.Permanent));
        w.Transfers.Add(new Transfer(w.Transfers.Count, w.Date, w.SeasonYear, sold.Id, other, id, 0, TransferKind.LoanReturn));
        shell.Refresh();
        Assert.Contains(shell.Transfers.History, h => !h.In && h.Direction == "Out" && h.DirectionKind == "info");
        Assert.Contains(shell.Transfers.History, h => h.In && h.Kind == "Loan ends" && h.Direction == "In");

        // Squad and staff: an injured player, and every role's card
        var hurt = w.ActivePlayers.First(p => p.Club == id);
        hurt.InjuredUntil = w.Date.AddDays(30);
        shell.Refresh();
        Assert.StartsWith("Injured until", shell.Squad.Players.Single(p => p.Id == hurt.Id.Value).Status, StringComparison.Ordinal);
        foreach (var m in shell.Staff.Members)
        {
            shell.Staff.SelectedMember = m;
            Assert.NotEmpty(shell.Staff.Card!.Job);
            Assert.NotEmpty(shell.Staff.Card.Effect);
            Assert.NotEmpty(m.StatusText);
        }

        // Tactics: every hint, and no change while a pick is missing
        var t = shell.Tactics;
        Assert.All(new[] { t.FormationHint, t.PressingHint, t.TempoHint, t.LineHint }, h => Assert.NotEmpty(h));
        t.PickedLine = null;
        Assert.Equal("", t.LineHint);
        Assert.False(t.Changed);

        // Scouting: bid for a contracted player; the answer is shown whatever it is
        var s = shell.Scouting;
        s.SelectedPlayer = s.Players.First(r => r.Status == "Under contract");
        Assert.Equal(s.IsBlocked, s.Blocked.Length > 0);
        if (s.CanBid)
        {
            await s.BidCommand.ExecuteAsync(null);
            Assert.NotNull(s.Feedback);
            Assert.Contains(_journal, j => j is MakeBid);
        }
    }

    [Fact(DisplayName = "S3b Row helpers: staff quality words, scouting status words, and moves in and out")]
    public void Row_helpers()
    {
        StaffRow Staff(int? id, double q) => new(id, StaffRole.FirstTeamCoach, "Coach", "X", q, 0, "-", "-", 40);
        Assert.Equal(("-", "bad", "Vacant"), (Staff(null, 0).QualityText, Staff(null, 0).StatusKind, Staff(null, 0).StatusText));
        Assert.Equal(("14.0", "good", "Excellent"), (Staff(1, 14).QualityText, Staff(1, 14).StatusKind, Staff(1, 14).StatusText));
        Assert.Equal(("info", "Competent"), (Staff(1, 10).StatusKind, Staff(1, 10).StatusText));
        Assert.Equal(("warn", "Weak"), (Staff(1, 5).StatusKind, Staff(1, 5).StatusText));

        ScoutRow Scout(string status) => new(1, "A B", "MF", 2, 20, "C", 10, 12, 0, "-", status);
        Assert.Equal(["Free", "Contract", "Listed", "On loan", "Injured until 1 Aug"],
                     ShortStatuses.Select(x => Scout(x).ShortStatus));
        Assert.Equal(["good", "good", "bad", "neutral", "info"],
                     KindStatuses.Select(ScoutRow.KindOf));
    }

    [Fact(DisplayName = "S3b Out of work: club screens say so, and you can apply for a vacancy from Career and jobs")]
    public async Task Unemployed()
    {
        var store = new CareerStore(_dir.Path);
        SavedGame? opened = null;
        var start = new StartViewModel(store, _worker, g => opened = g) { StartUnemployed = true, Seed = 11 };
        await start.StartCareerCommand.ExecuteAsync(null);
        using var shell = new ShellViewModel(opened!, _worker, new ImmediateDispatcher(), () => { });
        Assert.NotNull(shell.Tactics.Empty);
        Assert.False(shell.Tactics.Employed);
        Assert.NotNull(shell.Staff.Empty);
        Assert.NotNull(shell.Scouting.Empty);
        Assert.NotNull(shell.Transfers.Empty);
        Assert.NotNull(shell.Loans.Empty);
        Assert.NotNull(shell.Finances.Empty);
        Assert.NotNull(shell.Stadium.Empty);
        Assert.False(shell.Stadium.CanBuild);
        Assert.NotNull(shell.Board.Empty);
        Assert.StartsWith("Out of work", shell.Career.Situation, StringComparison.Ordinal);

        // Wait for a vacancy, then apply
        for (int i = 0; i < 80 && !shell.Career.Vacancies.Any(v => v.CanApply); i++) await shell.Execute(new AdvanceDays(7));
        var vacancy = shell.Career.Vacancies.First(v => v.CanApply);
        Assert.Equal("Apply", vacancy.ApplyText);
        vacancy.Apply.Execute(null);
        await Idle(shell);
        Assert.Equal("good", shell.Career.FeedbackKind);
        Assert.Contains(shell.World.Clubs.Single(c => c.Name == vacancy.Club).Id.Value, shell.World.Career!.Applications);
        Assert.Contains(shell.Career.Vacancies, v => v is { ApplyText: "Applied", CanApply: false } && v.Club == vacancy.Club);
    }
}
