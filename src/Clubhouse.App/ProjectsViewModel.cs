using System.Collections.ObjectModel;
using System.Globalization;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Sessions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StadiumRules = Clubhouse.Core.Clubs.Stadium;

namespace Clubhouse.App;

/// <summary>
/// When new building work starts and how it is paid for: chosen once, on whichever page orders the work, and used by
/// every page that orders work (the Stadium, the facility pages, the training ground and the estate).
/// </summary>
public sealed partial class ProjectTermsChoice : ObservableObject
{
    public const int Now = 0, NextMonth = 1, CloseSeason = 2;
    DateOnly _today;

    public ObservableCollection<Choice> Starts { get; } = [];
    public IReadOnlyList<Choice> Payments { get; } = [new(0, "Pay in full", "All of it when work starts"), new(1, "Pay in stages", "A 20% deposit, then monthly")];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Summary))] public partial Choice? Start { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Summary))] public partial Choice? Payment { get; set; }
    /// <summary>Only propose the work (G9): it goes into the masterplan and costs nothing until it is submitted.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Summary))] public partial bool Propose { get; set; }

    public ProjectTermsChoice() => Payment = Payments[0];

    /// <summary>Bring the start dates up to today's date, keeping the choice made.</summary>
    public void Refresh(DateOnly today)
    {
        if (today == _today && Starts.Count > 0) return;
        _today = today;
        int keep = Start?.Value ?? Now;
        Starts.Clear();
        Starts.Add(new Choice(Now, "Start now"));
        Starts.Add(new Choice(NextMonth, $"Start on {Format.ShortDate(StartOf(NextMonth, today)!.Value)}"));
        Starts.Add(new Choice(CloseSeason, $"Close season, {Format.ShortDate(StartOf(CloseSeason, today)!.Value)}"));
        Start = Starts[keep];
        OnPropertyChanged(nameof(Summary));
    }

    /// <summary>The day a start choice means: null for now; the 1st of next month; the next 1 June.</summary>
    public static DateOnly? StartOf(int choice, DateOnly today) => choice switch
    {
        NextMonth => new DateOnly(today.Year, today.Month, 1).AddMonths(1),
        CloseSeason => new DateOnly(today.Month >= 6 ? today.Year + 1 : today.Year, 6, 1),
        _ => null,
    };

    public DateOnly? StartOn => StartOf(Start?.Value ?? Now, _today);
    public bool Staged => Payment?.Value == 1;

    /// <summary>The choice in words, under the order button.</summary>
    public string Summary => Propose
        ? "A proposal only: it goes into the masterplan on the Projects page, "
          + (StartOn is { } p ? $"planned for {Format.ShortDate(p)}. " : "to start once approved. ")
          + "Nothing is paid and the board isn't asked until you submit it."
        : (StartOn is { } d ? $"Planned to start on {Format.ShortDate(d)}: nothing is paid and nothing closes until then." : "Work starts today.")
        + (Staged ? $" Paid in stages: a {Projects.DepositShare:0%} deposit when work starts, a stage every {Projects.StageDays} days, the rest on completion."
                  : " Paid in full when work starts.");
}

/// <summary>A project on the Projects page: what, where, its stage, its payments, and cancelling it.</summary>
public sealed partial class ProjectItem(int id, string where, string what, string page, string status, string kind, string dates, string stage,
                                        double progress, string cost, string paid, string next, bool canCancel, Func<int, Task> cancel, Action<string> open)
    : ObservableObject
{
    public int Id => id;
    public string Where => where;
    public string What => what;
    public string Page => page;
    public string Status => status;
    public string StatusKind => kind;
    public string Dates => dates;
    /// <summary>The construction stage, from how far through the work is: "Foundations", "Fitting out".</summary>
    public string Stage => stage;
    public double Progress => progress;
    public bool HasProgress => progress > 0 && progress < 1;
    public string Cost => cost;
    public string Paid => paid;
    public string Next => next;
    public bool HasNext => next.Length > 0;
    public bool CanCancel => canCancel && !Confirming;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCancel))] public partial bool Confirming { get; set; }

    [RelayCommand] void AskCancel() => Confirming = true;
    [RelayCommand] void KeepIt() => Confirming = false;
    [RelayCommand] Task ConfirmCancel() => cancel(id);
    [RelayCommand] void Open() => open(page);
}

/// <summary>
/// A proposal in the masterplan (G9): what, where, its quote and planned dates, what it closes, what the board would
/// say, and putting it to the board, moving it or withdrawing it.
/// </summary>
public sealed partial class ProposalItem(int id, string what, string where, string cost, string when, string closes, string board, string boardKind,
                                         DateOnly? earlier, DateOnly? later, Func<GameCommand, Task> act) : ObservableObject
{
    public int Id => id;
    public string What => what;
    public string Where => where;
    public string Cost => cost;
    public string When => when;
    public string Closes => closes;
    public bool HasCloses => closes.Length > 0;
    public string Board => board;
    public string BoardKind => boardKind;
    public bool CanEarlier => earlier is not null;
    public bool CanLater => later is not null;

    [RelayCommand] Task Submit() => act(new SubmitProposal(id));
    [RelayCommand] Task Withdraw() => act(new WithdrawProposal(id));
    [RelayCommand] Task Earlier() => earlier is { } d ? act(new ReplanProposal(id, d)) : Task.CompletedTask;
    [RelayCommand] Task Later() => later is { } d ? act(new ReplanProposal(id, d)) : Task.CompletedTask;
}

/// <summary>Two pieces of ground work that would run at once, in words.</summary>
public sealed record OverlapRow(string Title, string Text, string Kind);

/// <summary>The places closed in one month of the masterplan, in all and by stand.</summary>
public sealed record MonthLossRow(string Month, string Places, string Stands);

/// <summary>
/// Projects: every piece of building work at the club (the stands, the facilities, the training ground and the estate)
/// with its construction stage, what it has cost so far and what is still to pay, and a way to call it off.
/// </summary>
public sealed partial class ProjectsViewModel(ShellViewModel shell) : ActionPage(shell)
{
    public const int Current = 0, All = 1, Plan = 2, Timeline = 3;

    public override string Title => "Projects";
    public override IReadOnlyList<string> SubTabs => ["Current", "All", "Masterplan", "Timeline"];

    public ObservableCollection<StatTile> Tiles { get; } = [];
    public ObservableCollection<ProjectItem> Items { get; } = [];
    [ObservableProperty] public partial string? Empty { get; set; }
    World? _world;

    // ---- the masterplan and the timeline (G9)
    public bool ShowList => SelectedSubTab is Current or All;
    public bool ShowPlan => SelectedSubTab == Plan;
    public bool ShowTimeline => SelectedSubTab == Timeline;
    /// <summary>The club's proposals, in the order they would start.</summary>
    public ObservableCollection<ProposalItem> Proposals { get; } = [];
    /// <summary>Ground work that would run at the same time.</summary>
    public ObservableCollection<OverlapRow> Overlaps { get; } = [];
    /// <summary>Places closed month by month while the work runs.</summary>
    public ObservableCollection<MonthLossRow> Losses { get; } = [];
    /// <summary>The places closed each month, for the chart.</summary>
    [ObservableProperty] public partial IReadOnlyList<double> LossValues { get; set; } = [];
    [ObservableProperty] public partial string PlanSummary { get; set; } = "";
    /// <summary>The bars: the masterplan's proposals with the work planned or under way.</summary>
    [ObservableProperty] public partial ProjectTimeline Gantt { get; set; } = ProjectTimeline.None;
    [ObservableProperty] public partial bool GanttProposals { get; set; } = true;

    partial void OnGanttProposalsChanged(bool value)
    {
        if (_world is { } w && w.Career?.Club is { } id) Gantt = ProjectTimeline.Build(w, id, value);
    }

    protected override void SubTabChanged(int value)
    {
        base.SubTabChanged(value);
        OnPropertyChanged(nameof(ShowList));
        OnPropertyChanged(nameof(ShowPlan));
        OnPropertyChanged(nameof(ShowTimeline));
        if (_world is { } w) Refresh(w);
    }

    /// <summary>The construction stage a share of the work has reached.</summary>
    public static string StageOf(double progress) => progress switch
    {
        < 0.15 => "Clearing the site",
        < 0.35 => "Foundations",
        < 0.65 => "Building the frame",
        < 0.9 => "Fitting out",
        _ => "Finishing touches",
    };

    /// <summary>How far through its building time a project is, from 0 to 1.</summary>
    public static double ProgressOf(FacilityProject p, DateOnly today) => p.Status switch
    {
        ProjectStatus.Complete => 1,
        ProjectStatus.InProgress => Math.Clamp((today.DayNumber - p.Start.DayNumber) / (double)Math.Max(1, p.End.DayNumber - p.Start.DayNumber), 0, 1),
        _ => 0,
    };

    public override void Refresh(World world)
    {
        _world = world;
        Tiles.Clear();
        Items.Clear();
        Proposals.Clear();
        Overlaps.Clear();
        Losses.Clear();
        LossValues = [];
        Gantt = ProjectTimeline.None;
        if (world.Career?.Club is not { } id)
        {
            Empty = "You are not managing a club.";
            return;
        }
        if (SelectedSubTab is Plan or Timeline)
        {
            Masterplan(world, id);
            return;
        }
        var mine = world.Projects.Where(p => p.Club == id).ToList();
        var booked = mine.Where(p => p.Booked).ToList();
        int season = world.Date.Month >= 7 ? world.Date.Year : world.Date.Year - 1;
        long spent = world.Finance.Where(t => t.Club == id && t.Category == FinanceCategory.Construction
                                              && (t.Date.Month >= 7 ? t.Date.Year : t.Date.Year - 1) == season).Sum(t => -t.Amount);
        Tiles.Add(new StatTile("Under way", booked.Count(p => p.Status == ProjectStatus.InProgress).ToString(CultureInfo.InvariantCulture), "Being built now"));
        Tiles.Add(new StatTile("Planned", booked.Count(p => p.Status == ProjectStatus.Scheduled).ToString(CultureInfo.InvariantCulture), "Approved, waiting to start"));
        Tiles.Add(new StatTile("Still to pay", Format.Money(booked.Sum(p => p.Owed)), "On work planned or under way"));
        Tiles.Add(new StatTile("Spent this season", Format.Money(spent), "On building work"));

        var shown = SelectedSubTab == Current
            ? booked.OrderBy(p => p.Status == ProjectStatus.Scheduled).ThenBy(p => p.Status == ProjectStatus.Scheduled ? p.Start : p.End)
            : mine.OrderByDescending(p => p.Start).ThenByDescending(p => p.Id);
        foreach (var p in shown) Items.Add(Item(world, p));
        Empty = Items.Count > 0 ? null
            : SelectedSubTab == Current ? "No building work is planned or under way. Order it on the Stadium, the facility pages or the Estate."
            : "The club hasn't ordered any building work yet.";
    }

    ProjectItem Item(World world, FacilityProject p)
    {
        double progress = ProgressOf(p, world.Date);
        string where = p.Work switch
        {
            StadiumWork.Facility => "Facilities",
            StadiumWork.Building => "Estate",
            StadiumWork.TrainingGround => "Training ground",
            _ when StadiumRules.IsGroundWide(p.Work) => "The ground",
            _ => Names.Stand(p.Stand),
        };
        string page = CalendarEvents.PageFor(CalendarEvents.ProjectEnds(p).Link) ?? "Stadium";
        string dates = p.Status switch
        {
            ProjectStatus.Proposed => p.Start > world.Date ? $"Proposed to start {Format.ShortDate(p.Start)}" : "Proposed, to start once approved",
            ProjectStatus.Scheduled => $"Starts {Format.ShortDate(p.Start)}, ready {Format.ShortDate(p.End)}",
            ProjectStatus.InProgress => $"Started {Format.ShortDate(p.Start)}, ready {Format.ShortDate(p.End)}",
            ProjectStatus.Complete => $"{Format.ShortDate(p.Start)} to {Format.ShortDate(p.End)}",
            ProjectStatus.Cancelled => $"Called off {Format.ShortDate(p.End)}",
            _ => $"Turned down {Format.ShortDate(p.Start)}",
        };
        string stage = p.Status switch
        {
            ProjectStatus.InProgress => StageOf(progress),
            ProjectStatus.Scheduled => "Waiting to start",
            ProjectStatus.Proposed => "In the masterplan",
            ProjectStatus.Complete => "Open",
            _ => "",
        };
        string next = Projects.NextPayment(world, p) is { } s
            ? $"Next payment {Format.Money(Math.Min(s.Amount, p.Cost - p.Paid))} on {Format.ShortDate(s.Due)} ({s.Label.ToLowerInvariant()})" : "";
        string paid = p.Status is ProjectStatus.Rejected or ProjectStatus.Proposed ? "Nothing"
            : p.Staged ? $"{Format.Money(p.Paid)} paid in stages" : p.Paid > 0 ? $"{Format.Money(p.Paid)} paid" : "Nothing yet";
        return new ProjectItem(p.Id, where, ProjectRow.Capital(Projects.Describe(p)), page, ProjectRow.TextOf(p.Status), ProjectRow.KindOf(p.Status),
            dates, stage, progress, Format.Money(p.Cost), paid, next, p.Booked, Cancel, Shell.NavigateTo);
    }

    async Task Cancel(int id) => await Act(new CancelProject(id));

    /// <summary>
    /// The masterplan: the proposals with their combined cost, the places the work would close month by month (with
    /// the work already planned or under way), and where pieces of ground work would overlap; and the timeline.
    /// </summary>
    void Masterplan(World world, ClubId id)
    {
        var club = world.Club(id);
        var inv = CultureInfo.InvariantCulture;
        var spans = Clubhouse.Core.Clubs.Masterplan.Spans(world, id);
        var proposed = spans.Where(s => s.Proposed).ToList();
        var overlaps = Clubhouse.Core.Clubs.Masterplan.Overlaps(spans);
        var losses = Clubhouse.Core.Clubs.Masterplan.CapacityLost(club, spans);
        long cost = proposed.Sum(s => s.Project.Cost);
        int worst = losses.Select(l => l.Places).DefaultIfEmpty(0).Max();
        Tiles.Add(new StatTile("Proposals", proposed.Count.ToString(inv), "In the masterplan, costing nothing yet"));
        Tiles.Add(new StatTile("Combined cost", Format.Money(cost), "At today's prices"));
        Tiles.Add(new StatTile("Most places closed", worst.ToString("N0", inv),
            worst == 0 ? "No stand closes" : $"Of {club.Stands.Sum(s => s.Capacity).ToString("N0", inv)}, in the worst month"));
        Tiles.Add(new StatTile("Overlaps", overlaps.Count.ToString(inv), overlaps.Count == 0 ? "Nothing clashes" : "Ground work that would run at once",
            overlaps.Count > 0 ? "Clash" : null, "warn"));

        long authority = StadiumRules.Authority(world.Tier(id));
        foreach (var s in proposed)
        {
            var p = s.Project;
            int days = p.End.DayNumber - p.Start.DayNumber;
            string when = p.Start > world.Date
                ? $"Planned to start {Format.ShortDate(s.Start)}, ready {Format.ShortDate(s.End)} ({days} days)"
                : $"To start once approved: {days} days' work, ready about {Format.ShortDate(s.End)}";
            string closes = s.Closes ? $"Closes {p.ClosedSeats.ToString("N0", inv)} places in the {Names.Stand(p.Stand)} while it is built" : "";
            string board, kind;
            if (p.Cost > club.Balance) (board, kind) = ($"The club can't afford it today: it has {Format.Money(club.Balance)}.", "bad");
            else if (p.Cost <= authority) (board, kind) = ($"Within your {Format.Money(authority)} authority: no need to ask the board.", "good");
            else
            {
                var (ok, reason) = StadiumRules.BoardDecision(world, id, p.Cost);
                (board, kind) = ($"Above your {Format.Money(authority)} authority, so the board decides. {reason}", ok ? "warn" : "bad");
            }
            var earlier = p.Start.AddMonths(-1);
            var later = (p.Start > world.Date ? p.Start : world.Date).AddMonths(1);
            Proposals.Add(new ProposalItem(p.Id, ProjectRow.Capital(Projects.Describe(p)), ProjectTimeline.Where(p), Format.Money(p.Cost), when, closes,
                board, kind, earlier >= world.Date ? earlier : null, later <= world.Date.AddYears(2) ? later : null, c => Act(c)));
        }

        foreach (var o in overlaps)
        {
            string a = Projects.Describe(o.A.Project), b = Projects.Describe(o.B.Project);
            string span = $"{Format.ShortDate(o.From)} to {Format.ShortDate(o.To)} ({o.Days} days)";
            string text = o.SameStand
                ? $"Both close the {Names.Stand(o.A.Project.Stand)}: together they shut up to {Math.Min(o.A.Project.ClosedSeats + o.B.Project.ClosedSeats, club.Stands.First(x => x.Side == o.A.Project.Stand).Capacity).ToString("N0", inv)} places. "
                : "";
            text += "Only one piece of work on the ground can go ahead at a time, so the second can't be approved until the first is finished.";
            Overlaps.Add(new OverlapRow($"{ProjectRow.Capital(a)} and {b} overlap from {span}", text, o.SameStand ? "bad" : "warn"));
        }

        foreach (var m in losses)
            Losses.Add(new MonthLossRow(m.Month.ToString("MMMM yyyy", inv), m.Places.ToString("N0", inv),
                string.Join(", ", m.ByStand.Where(x => x.Value > 0).OrderByDescending(x => x.Value)
                    .Select(x => $"{Names.Stand(x.Key)} {x.Value.ToString("N0", inv)}"))));
        LossValues = [.. losses.Select(l => (double)l.Places)];
        PlanSummary = proposed.Count == 0
            ? "No proposals yet. Tick \"Propose only\" when ordering work on the Stadium, facility, training ground or estate pages, and it comes here to be weighed up with everything else before you put it to the board."
            : $"{proposed.Count} proposal{(proposed.Count == 1 ? "" : "s")} costing {Format.Money(cost)} together, shown with the work already planned or under way. "
              + "Submitting one puts it to the board at today's prices.";
        Gantt = ProjectTimeline.Build(world, id, GanttProposals);
        Empty = SelectedSubTab == Timeline && !Gantt.HasRows ? "No building work is planned, under way or proposed." : null;
    }
}
