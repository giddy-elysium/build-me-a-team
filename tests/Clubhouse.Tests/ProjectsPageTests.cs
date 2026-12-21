using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>
/// The Projects page in every state: work of every kind and status, what has been paid and is still to pay, the
/// masterplan's proposals and what the board would say of them, overlaps, and the choice of when work starts.
/// </summary>
public sealed class ProjectsPageTests
{
    static (World World, Club Club) Rich()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        club.TrainingGround = null;
        return (w, club);
    }

    static Stand OpenStand(Club club) => club.Stands.Where(s => !s.IsCorner && s.IsBuilt && s.Status == StandStatus.Open && s.Tiers == 1).MaxBy(s => s.Capacity)!;

    static FacilityProject Add(World w, Club club, StadiumWork work, ProjectStatus status, DateOnly start, int days, long cost = 100_000,
                               string? facility = null, int level = 1, bool staged = false, long paid = 0, StandSide stand = StandSide.West, int closed = 0)
    {
        var p = new FacilityProject
        {
            Id = w.Projects.Count, Club = club.Id, Stand = stand, Work = work, Facility = facility, FacilityLevel = level, Cost = cost,
            AddedSeats = work == StadiumWork.Expand ? 500 : 0, ClosedSeats = closed, Start = start, End = start.AddDays(days), Status = status,
            Staged = staged, Paid = paid,
        };
        w.Projects.Add(p);
        return p;
    }

    static readonly int[] Done = [5, 25, 50, 80, 95];

    /// <summary>A career in the app, with money and a willing board: the lists open each project's page through the shell.</summary>
    static async Task<(ShellViewModel Shell, World World, Club Club)> Career(TempDir dir, GameWorker worker)
    {
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        var w = shell.World;
        var club = w.Club(w.Career!.Club!.Value);
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        club.TrainingGround = null;
        return (shell, w, club);
    }

    static ProjectsViewModel Page(World w, int tab = ProjectsViewModel.Current)
    {
        var page = new ProjectsViewModel(null!) { SelectedSubTab = tab };
        page.Refresh(w);
        return page;
    }

    // ---------------------------------------------------------------- no club, no work

    [Fact(DisplayName = "Projects page: without a club, or out of work, every tab says so and shows nothing")]
    public void No_club()
    {
        var (w, _) = TestWorlds.New();
        var (unemployed, _) = TestWorlds.New();
        Clubhouse.Core.Careers.CareerCommands.Start(unemployed, null);
        foreach (var world in new[] { w, unemployed })
            for (int tab = 0; tab < 4; tab++)
            {
                var page = Page(world, tab);
                Assert.Equal("You are not managing a club.", page.Empty);
                Assert.Empty(page.Tiles);
                Assert.Empty(page.Items);
                Assert.Empty(page.Proposals);
                Assert.Same(ProjectTimeline.None, page.Gantt);
                page.GanttProposals = false;   // nothing to draw
                Assert.Same(ProjectTimeline.None, page.Gantt);
            }

        // before the page has a world, choosing a tab or the proposals switch does nothing
        var fresh = new ProjectsViewModel(null!) { SelectedSubTab = ProjectsViewModel.Timeline };
        fresh.GanttProposals = false;
        Assert.Same(ProjectTimeline.None, fresh.Gantt);
        Assert.Equal("Projects", fresh.Title);
        Assert.Equal(["Current", "All", "Masterplan", "Timeline"], fresh.SubTabs);
    }

    [Fact(DisplayName = "Projects page: with no work ordered, each tab says so in its own words")]
    public void No_work()
    {
        var (w, _) = Rich();
        var page = Page(w);
        Assert.True(page.ShowList);
        Assert.False(page.ShowPlan || page.ShowTimeline);
        Assert.Equal("No building work is planned or under way. Order it on the Stadium, the facility pages or the Estate.", page.Empty);
        Assert.Equal(["Under way", "Planned", "Still to pay", "Spent this season"], page.Tiles.Select(t => t.Caption));
        Assert.Equal(["0", "0", Format.Money(0), Format.Money(0)], page.Tiles.Select(t => t.Value));

        page.SelectedSubTab = ProjectsViewModel.All;
        Assert.True(page.ShowList);
        Assert.Equal("The club hasn't ordered any building work yet.", page.Empty);

        page.SelectedSubTab = ProjectsViewModel.Plan;
        Assert.True(page.ShowPlan);
        Assert.False(page.ShowList);
        Assert.Null(page.Empty);
        Assert.StartsWith("No proposals yet.", page.PlanSummary);
        Assert.Equal(["0", Format.Money(0), "0", "0"], page.Tiles.Select(t => t.Value));
        Assert.Equal("No stand closes", page.Tiles.Single(t => t.Caption == "Most places closed").Note);
        Assert.Equal("Nothing clashes", page.Tiles.Single(t => t.Caption == "Overlaps").Note);
        Assert.Null(page.Tiles.Single(t => t.Caption == "Overlaps").Chip);

        page.SelectedSubTab = ProjectsViewModel.Timeline;
        Assert.True(page.ShowTimeline);
        Assert.Equal("No building work is planned, under way or proposed.", page.Empty);
        Assert.False(page.Gantt.HasRows);
    }

    // ---------------------------------------------------------------- the lists

    [Fact(DisplayName = "Projects page: work of every kind and status shows where it is, its dates, its stage and what is paid")]
    public async Task Every_kind_and_status()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, w, club) = await Career(dir, worker);
        using var _shell = shell;
        var today = w.Date;
        var stand = OpenStand(club);
        var facility = Add(w, club, StadiumWork.Facility, ProjectStatus.InProgress, today.AddDays(-50), 100, facility: "gym", level: 1, staged: true, paid: 20_000);
        var estate = Add(w, club, StadiumWork.Building, ProjectStatus.Complete, today.AddDays(-400), 100, paid: 100_000);
        var ground = Add(w, club, StadiumWork.TrainingGround, ProjectStatus.Scheduled, today.AddDays(40), 300);
        var lights = Add(w, club, StadiumWork.Floodlights, ProjectStatus.Cancelled, today.AddDays(-30), 30);
        var seats = Add(w, club, StadiumWork.Expand, ProjectStatus.Rejected, today.AddDays(-20), 0, stand: stand.Side);
        var later = Add(w, club, StadiumWork.Facility, ProjectStatus.Proposed, today.AddDays(60), 90, facility: "turnstiles", level: 2);
        var asap = Add(w, club, StadiumWork.Facility, ProjectStatus.Proposed, today, 90, facility: "cctv", level: 2);
        var other = w.Clubs.First(c => c.Id != club.Id);
        Add(w, other, StadiumWork.Facility, ProjectStatus.InProgress, today, 90, facility: "gym");   // another club's: not shown

        // money spent on building this season counts, last season's doesn't
        int season = today.Month >= 7 ? today.Year : today.Year - 1;
        w.Finance.Add(new FinanceTxn(new DateOnly(season, 8, 1), club.Id, FinanceCategory.Construction, -30_000, null));
        w.Finance.Add(new FinanceTxn(new DateOnly(season + 1, 3, 1), club.Id, FinanceCategory.Construction, -5_000, null));
        w.Finance.Add(new FinanceTxn(new DateOnly(season - 1, 3, 1), club.Id, FinanceCategory.Construction, -7_000, null));
        w.Finance.Add(new FinanceTxn(new DateOnly(season, 8, 1), club.Id, FinanceCategory.FacilityUpkeep, -9_000, null));

        var page = shell.Projects;
        page.Refresh(w);
        Assert.Equal("1", page.Tiles.Single(t => t.Caption == "Under way").Value);
        Assert.Equal("1", page.Tiles.Single(t => t.Caption == "Planned").Value);
        Assert.Equal(Format.Money(80_000 + 100_000), page.Tiles.Single(t => t.Caption == "Still to pay").Value);
        Assert.Equal(Format.Money(35_000), page.Tiles.Single(t => t.Caption == "Spent this season").Value);

        // the current list: what is under way first, then what is planned
        Assert.Equal([facility.Id, ground.Id], page.Items.Select(i => i.Id));
        Assert.Null(page.Empty);
        var building = page.Items[0];
        Assert.Equal(("Facilities", "Building the frame", 0.5), (building.Where, building.Stage, building.Progress));
        Assert.True(building.HasProgress);
        Assert.Equal($"Started {Format.ShortDate(facility.Start)}, ready {Format.ShortDate(facility.End)}", building.Dates);
        Assert.Equal($"{Format.Money(20_000)} paid in stages", building.Paid);
        Assert.Equal(Format.Money(100_000), building.Cost);
        Assert.True(building.CanCancel);
        var planned = page.Items[1];
        Assert.Equal(("Training ground", "Waiting to start", "Nothing yet"), (planned.Where, planned.Stage, planned.Paid));
        Assert.Equal($"Starts {Format.ShortDate(ground.Start)}, ready {Format.ShortDate(ground.End)}", planned.Dates);
        Assert.False(planned.HasProgress);
        Assert.True(planned.HasNext);
        Assert.StartsWith("Next payment", planned.Next);

        // everything, newest first
        page.SelectedSubTab = ProjectsViewModel.All;
        Assert.Equal(7, page.Items.Count);
        Assert.Equal(page.Items.Select(i => i.Id), w.Projects.Where(p => p.Club == club.Id).OrderByDescending(p => p.Start).ThenByDescending(p => p.Id).Select(p => p.Id));
        ProjectItem Of(FacilityProject p) => page.Items.Single(i => i.Id == p.Id);
        Assert.Equal(("Estate", "Open", 1.0), (Of(estate).Where, Of(estate).Stage, Of(estate).Progress));
        Assert.False(Of(estate).HasProgress);
        Assert.Equal($"{Format.ShortDate(estate.Start)} to {Format.ShortDate(estate.End)}", Of(estate).Dates);
        Assert.Equal($"{Format.Money(100_000)} paid", Of(estate).Paid);
        Assert.False(Of(estate).HasNext);
        Assert.False(Of(estate).CanCancel);
        Assert.Equal(("The ground", ""), (Of(lights).Where, Of(lights).Stage));
        Assert.Equal($"Called off {Format.ShortDate(lights.End)}", Of(lights).Dates);
        Assert.Equal((stand.Name, "Nothing"), (Of(seats).Where, Of(seats).Paid));
        Assert.Equal($"Turned down {Format.ShortDate(seats.Start)}", Of(seats).Dates);
        Assert.Equal(("In the masterplan", "Nothing"), (Of(later).Stage, Of(later).Paid));
        Assert.Equal($"Proposed to start {Format.ShortDate(later.Start)}", Of(later).Dates);
        Assert.Equal("Proposed, to start once approved", Of(asap).Dates);
        Assert.Equal(0.0, Of(asap).Progress);
    }

    [Fact(DisplayName = "Projects page: the stage of work follows how far through it is")]
    public async Task Stages()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, w, club) = await Career(dir, worker);
        using var _shell = shell;
        var today = w.Date;
        foreach (int done in Done)
            Add(w, club, StadiumWork.Facility, ProjectStatus.InProgress, today.AddDays(-done), 100, facility: "gym");
        var late = Add(w, club, StadiumWork.Facility, ProjectStatus.InProgress, today.AddDays(-200), 100, facility: "cctv");
        var page = shell.Projects;
        page.Refresh(w);
        Assert.Equal(["Clearing the site", "Foundations", "Building the frame", "Fitting out", "Finishing touches"],
            page.Items.Where(i => i.Id != late.Id).OrderBy(i => i.Progress).Select(i => i.Stage));
        Assert.Equal(1.0, ProjectsViewModel.ProgressOf(late, today));
        Assert.False(page.Items.Single(i => i.Id == late.Id).HasProgress);
        // a day's work: never divided by nothing
        var instant = Add(w, club, StadiumWork.Facility, ProjectStatus.InProgress, today, 0, facility: "wifi");
        Assert.Equal(0.0, ProjectsViewModel.ProgressOf(instant, today));
    }

    // ---------------------------------------------------------------- the masterplan

    [Fact(DisplayName = "Projects page: each proposal says what the board would say, and can be moved earlier or later within two years")]
    public void Proposals()
    {
        var (w, club) = Rich();
        var today = w.Date;
        long authority = Stadium.Authority(w.Tier(club.Id));
        var within = Add(w, club, StadiumWork.Facility, ProjectStatus.Proposed, today.AddMonths(3), 60, cost: authority, facility: "gym");
        var board = Add(w, club, StadiumWork.Facility, ProjectStatus.Proposed, today, 60, cost: authority + 1, facility: "cctv");
        var dear = Add(w, club, StadiumWork.Facility, ProjectStatus.Proposed, today.AddDays(720), 60, cost: club.Balance + 1, facility: "wifi");
        var page = Page(w, ProjectsViewModel.Plan);
        Assert.Equal(3, page.Proposals.Count);
        Assert.Equal("3", page.Tiles.Single(t => t.Caption == "Proposals").Value);
        Assert.StartsWith("3 proposals costing", page.PlanSummary);
        ProposalItem Of(FacilityProject p) => page.Proposals.Single(i => i.Id == p.Id);

        Assert.Equal("good", Of(within).BoardKind);
        Assert.StartsWith("Within your", Of(within).Board);
        Assert.StartsWith($"Planned to start {Format.ShortDate(within.Start)}", Of(within).When);
        Assert.True(Of(within).CanEarlier && Of(within).CanLater);
        Assert.False(Of(within).HasCloses);

        Assert.Equal("warn", Of(board).BoardKind);
        Assert.Contains("The board approves", Of(board).Board);
        Assert.StartsWith("To start once approved: 60 days' work", Of(board).When);
        Assert.False(Of(board).CanEarlier);
        Assert.True(Of(board).CanLater);

        Assert.Equal("bad", Of(dear).BoardKind);
        Assert.StartsWith("The club can't afford it today", Of(dear).Board);
        Assert.False(Of(dear).CanLater);
        Assert.True(Of(dear).CanEarlier);

        club.Board.Confidence = 10;
        page.Refresh(w);
        Assert.Equal("bad", page.Proposals.Single(i => i.Id == board.Id).BoardKind);
        Assert.Contains("The board rejects it", page.Proposals.Single(i => i.Id == board.Id).Board);

        // one proposal: said in the singular
        dear.Status = ProjectStatus.Cancelled;
        board.Status = ProjectStatus.Cancelled;
        page.Refresh(w);
        Assert.StartsWith("1 proposal costing", page.PlanSummary);
    }

    [Fact(DisplayName = "Projects page: proposals on different stands overlap as a warning; the timeline shows them, with or without proposals")]
    public void Overlaps_and_timeline()
    {
        var (w, club) = Rich();
        var stands = club.Stands.Where(s => !s.IsCorner && s.IsBuilt && s.Status == StandStatus.Open).OrderByDescending(s => s.Capacity).Take(2).ToList();
        var start = new DateOnly(w.Date.Year + 1, 1, 1);
        Assert.True(Stadium.Expand(w, club.Id, stands[0].Side, 2_000, terms: new ProjectTerms(StartOn: start, Propose: true)).Ok);
        Assert.True(Stadium.Expand(w, club.Id, stands[1].Side, 2_000, terms: new ProjectTerms(StartOn: start.AddMonths(1), Propose: true)).Ok);
        var page = Page(w, ProjectsViewModel.Plan);
        var overlap = Assert.Single(page.Overlaps);
        Assert.Equal("warn", overlap.Kind);
        Assert.StartsWith("Only one piece of work on the ground", overlap.Text);
        Assert.All(page.Proposals, p => Assert.True(p.HasCloses));
        Assert.Contains(page.Losses, l => l.Stands.Contains(',', StringComparison.Ordinal));
        Assert.Equal("Clash", page.Tiles.Single(t => t.Caption == "Overlaps").Chip);
        Assert.StartsWith("Of ", page.Tiles.Single(t => t.Caption == "Most places closed").Note);

        page.SelectedSubTab = ProjectsViewModel.Timeline;
        Assert.Null(page.Empty);
        Assert.Equal(2, page.Gantt.Rows.Count);
        page.GanttProposals = false;
        Assert.False(page.Gantt.HasRows);
        page.GanttProposals = true;
        Assert.Equal(2, page.Gantt.Rows.Count);
    }

    // ---------------------------------------------------------------- the buttons

    [Fact(DisplayName = "Projects page: a proposal's buttons send the command for it, and do nothing where it can't move")]
    public async Task Proposal_buttons()
    {
        var sent = new List<GameCommand>();
        Task Act(GameCommand c)
        {
            sent.Add(c);
            return Task.CompletedTask;
        }
        var day = new DateOnly(2027, 3, 1);
        var free = new ProposalItem(7, "a gym", "Facilities", "£1", "soon", "", "ok", "good", day, day.AddMonths(2), Act);
        await free.SubmitCommand.ExecuteAsync(null);
        await free.WithdrawCommand.ExecuteAsync(null);
        await free.EarlierCommand.ExecuteAsync(null);
        await free.LaterCommand.ExecuteAsync(null);
        Assert.Equal<GameCommand>([new SubmitProposal(7), new WithdrawProposal(7), new ReplanProposal(7, day), new ReplanProposal(7, day.AddMonths(2))], sent);

        var stuck = new ProposalItem(8, "a gym", "Facilities", "£1", "soon", "", "ok", "good", null, null, Act);
        Assert.False(stuck.CanEarlier || stuck.CanLater);
        await stuck.EarlierCommand.ExecuteAsync(null);
        await stuck.LaterCommand.ExecuteAsync(null);
        Assert.Equal(4, sent.Count);
    }

    [Fact(DisplayName = "Projects page: submitting, moving and withdrawing proposals from the masterplan")]
    public async Task Masterplan_buttons()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var w = shell.World;
        var club = w.Club(w.Career!.Club!.Value);
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        club.TrainingGround = null;
        Assert.True(TrainingGround.Build(w, club.Id, terms: new ProjectTerms(StartOn: w.Date.AddMonths(2), Propose: true)).Ok);
        var key = club.Facilities.First(f => StadiumFacilities.Next(w, club.Id, f.Key).Next is not null).Key;
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, key, terms: new ProjectTerms(Propose: true)).Ok);
        var page = shell.Projects;
        shell.Navigate(page);
        page.SelectedSubTab = ProjectsViewModel.Plan;
        Assert.Equal(2, page.Proposals.Count);

        var ground = page.Proposals.Single(p => p.Id == w.Projects.First(x => x.Work == StadiumWork.TrainingGround).Id);
        var start = w.Projects.First(x => x.Work == StadiumWork.TrainingGround).Start;
        await ground.LaterCommand.ExecuteAsync(null);
        Assert.Equal(start.AddMonths(1), w.Projects.First(x => x.Work == StadiumWork.TrainingGround).Start);
        page.Refresh(w);
        ground = page.Proposals.Single(p => p.Id == ground.Id);
        await ground.EarlierCommand.ExecuteAsync(null);
        Assert.Equal(start, w.Projects.First(x => x.Work == StadiumWork.TrainingGround).Start);
        page.Refresh(w);
        await page.Proposals.Single(p => p.Id == ground.Id).WithdrawCommand.ExecuteAsync(null);
        Assert.Equal(ProjectStatus.Cancelled, w.Projects.First(x => x.Work == StadiumWork.TrainingGround).Status);

        page.Refresh(w);
        var upgrade = Assert.Single(page.Proposals);
        await upgrade.SubmitCommand.ExecuteAsync(null);
        Assert.True(w.Projects.Single(x => x.Id == upgrade.Id).Booked);
        page.SelectedSubTab = ProjectsViewModel.Current;
        var item = page.Items.Single(i => i.Id == upgrade.Id);
        Assert.Equal("Facilities", item.Where);
        item.AskCancelCommand.Execute(null);
        await item.ConfirmCancelCommand.ExecuteAsync(null);
        Assert.Equal(ProjectStatus.Cancelled, w.Projects.Single(x => x.Id == upgrade.Id).Status);
    }

    // ---------------------------------------------------------------- when work starts and how it is paid for

    [Fact(DisplayName = "Projects page: the terms say when work starts and how it is paid, for an order or a proposal")]
    public void Terms()
    {
        var terms = new ProjectTermsChoice();
        terms.Payment = null;
        Assert.False(terms.Staged);
        terms.Payment = terms.Payments[0];
        Assert.Equal(terms.Payments[0], terms.Payment);
        Assert.Null(terms.StartOn);
        Assert.False(terms.Staged);
        Assert.Equal("Work starts today. Paid in full when work starts.", terms.Summary);

        var winter = new DateOnly(2027, 1, 15);
        terms.Refresh(winter);
        Assert.Equal(3, terms.Starts.Count);
        Assert.Equal(terms.Starts[ProjectTermsChoice.Now], terms.Start);
        Assert.Equal(new DateOnly(2027, 2, 1), ProjectTermsChoice.StartOf(ProjectTermsChoice.NextMonth, winter));
        Assert.Equal(new DateOnly(2027, 6, 1), ProjectTermsChoice.StartOf(ProjectTermsChoice.CloseSeason, winter));
        Assert.Equal(new DateOnly(2028, 6, 1), ProjectTermsChoice.StartOf(ProjectTermsChoice.CloseSeason, new DateOnly(2027, 6, 1)));
        Assert.Null(ProjectTermsChoice.StartOf(ProjectTermsChoice.Now, winter));

        terms.Start = terms.Starts[ProjectTermsChoice.CloseSeason];
        terms.Payment = terms.Payments[1];
        Assert.True(terms.Staged);
        Assert.StartsWith($"Planned to start on {Format.ShortDate(new DateOnly(2027, 6, 1))}", terms.Summary);
        Assert.Contains("Paid in stages", terms.Summary);

        // the same day again keeps everything; a new day keeps the choice and moves the dates
        var starts = terms.Starts.ToList();
        terms.Refresh(winter);
        Assert.Equal(starts, terms.Starts);
        terms.Refresh(new DateOnly(2027, 7, 2));
        Assert.Equal(terms.Starts[ProjectTermsChoice.CloseSeason], terms.Start);
        Assert.Equal(new DateOnly(2028, 6, 1), terms.StartOn);

        terms.Propose = true;
        Assert.StartsWith("A proposal only", terms.Summary);
        Assert.Contains($"planned for {Format.ShortDate(new DateOnly(2028, 6, 1))}", terms.Summary);
        terms.Start = terms.Starts[ProjectTermsChoice.Now];
        Assert.Contains("to start once approved", terms.Summary);
        // a proposal pays nothing, so how it would be paid isn't said
        terms.Payment = terms.Payments[0];
        Assert.EndsWith("the board isn't asked until you submit it.", terms.Summary);
        Assert.DoesNotContain("Paid", terms.Summary, StringComparison.Ordinal);
    }
}
