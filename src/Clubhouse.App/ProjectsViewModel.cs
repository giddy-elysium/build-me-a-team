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
    public string Summary => (StartOn is { } d ? $"Planned to start on {Format.ShortDate(d)}: nothing is paid and nothing closes until then." : "Work starts today.")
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
/// Projects: every piece of building work at the club (the stands, the facilities, the training ground and the estate)
/// with its construction stage, what it has cost so far and what is still to pay, and a way to call it off.
/// </summary>
public sealed partial class ProjectsViewModel(ShellViewModel shell) : ActionPage(shell)
{
    public const int Current = 0, All = 1;

    public override string Title => "Projects";
    public override IReadOnlyList<string> SubTabs => ["Current", "All"];

    public ObservableCollection<StatTile> Tiles { get; } = [];
    public ObservableCollection<ProjectItem> Items { get; } = [];
    [ObservableProperty] public partial string? Empty { get; set; }
    World? _world;

    protected override void SubTabChanged(int value)
    {
        base.SubTabChanged(value);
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
        if (world.Career?.Club is not { } id)
        {
            Empty = "You are not managing a club.";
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
            ProjectStatus.Complete => "Open",
            _ => "",
        };
        string next = Projects.NextPayment(world, p) is { } s
            ? $"Next payment {Format.Money(Math.Min(s.Amount, p.Cost - p.Paid))} on {Format.ShortDate(s.Due)} ({s.Label.ToLowerInvariant()})" : "";
        string paid = p.Status == ProjectStatus.Rejected ? "Nothing"
            : p.Staged ? $"{Format.Money(p.Paid)} paid in stages" : p.Paid > 0 ? $"{Format.Money(p.Paid)} paid" : "Nothing yet";
        return new ProjectItem(p.Id, where, ProjectRow.Capital(Projects.Describe(p)), page, ProjectRow.TextOf(p.Status), ProjectRow.KindOf(p.Status),
            dates, stage, progress, Format.Money(p.Cost), paid, next, p.Booked, Cancel, Shell.NavigateTo);
    }

    async Task Cancel(int id) => await Act(new CancelProject(id));
}
