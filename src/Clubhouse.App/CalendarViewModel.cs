using System.Collections.ObjectModel;
using System.Globalization;
using Clubhouse.Core.Careers;
using Clubhouse.Core.Domain;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Clubhouse.App;

/// <summary>A week of the calendar in the agenda view.</summary>
public sealed record CalendarWeek(string Title, IReadOnlyList<CalendarItem> Events);

/// <summary>An event on the page, with what clicking it does: show it in the detail panel.</summary>
public sealed record CalendarItem(CalendarEvent Event, IRelayCommand Select)
{
    public string Title => Event.Title;
    public string? Detail => Event.Detail;
    public string Colour => Event.Colour;
    public string DayText => Event.DayText;
    public string DateText => Event.DateText;
    public string CategoryText => Event.CategoryText;
    public bool Urgent => Event.Urgency == CalendarUrgency.Urgent;
}

/// <summary>One day in the month, week or day view.</summary>
public sealed record CalendarDay(DateOnly Date, bool InPeriod, bool IsToday, IReadOnlyList<CalendarItem> Events, int More, IRelayCommand ShowDay)
{
    public string Number => Date.Day.ToString(CultureInfo.InvariantCulture);
    public string Heading => Date.ToString("ddd d MMM", CultureInfo.InvariantCulture);
    public bool HasMore => More > 0;
    public string MoreText => $"+{More} more";
    public bool IsEmpty => Events.Count == 0;
}

/// <summary>One month of the season view: how many matches, and the other dates that matter.</summary>
public sealed record CalendarMonth(string Title, string Summary, IReadOnlyList<CalendarItem> Events);

/// <summary>A category the calendar can show or hide.</summary>
public sealed partial class CalendarFilter(CalendarCategory category, Action changed) : ObservableObject
{
    public CalendarCategory Category => category;
    public string Name => CalendarEvents.CategoryName(category);
    public string Colour => CalendarEvents.ColourFor(category);
    [ObservableProperty] public partial bool On { get; set; } = true;
    partial void OnOnChanged(bool value) => changed();
}

/// <summary>
/// The calendar: a month (the default), a week, a day, the whole season or an agenda of what is coming. Filters pick
/// which kinds of event show; clicking one shows it in the panel, which opens the screen that deals with it.
/// </summary>
public sealed partial class CalendarViewModel : PageViewModel
{
    public const int Month = 0, Week = 1, Day = 2, Season = 3, Agenda = 4, Timeline = 5;
    /// <summary>A month cell shows this many events, then "+N more".</summary>
    public const int PerCell = 3;

    readonly ShellViewModel? _shell;
    World? _world;
    bool _quiet;

    public CalendarViewModel(ShellViewModel? shell = null)
    {
        _shell = shell;
        Filters = [.. Enum.GetValues<CalendarCategory>().Select(c => new CalendarFilter(c, FiltersChanged))];
    }

    public override string Title => "Calendar";
    public override IReadOnlyList<string> SubTabs { get; } = ["Month", "Week", "Day", "Season", "Agenda", "Timeline"];

    /// <summary>The project timeline (G9): the club's building work, approved and proposed, as bars against the months.</summary>
    [ObservableProperty] public partial ProjectTimeline Gantt { get; set; } = ProjectTimeline.None;

    /// <summary>The day the view is on: its month, its week or itself.</summary>
    [ObservableProperty] public partial DateOnly Anchor { get; set; }
    [ObservableProperty] public partial string PeriodTitle { get; set; } = "";
    public ObservableCollection<CalendarDay> Days { get; } = [];
    public ObservableCollection<CalendarMonth> Months { get; } = [];
    public ObservableCollection<CalendarWeek> Weeks { get; } = [];
    public IReadOnlyList<CalendarFilter> Filters { get; }
    public IReadOnlyList<string> WeekDays { get; } = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

    public static readonly IReadOnlyList<string> PresetNames = ["Everything", "Matches only", "Club business", "Grounds", "Squad"];
    public IReadOnlyList<string> Presets { get; } = PresetNames;
    [ObservableProperty] public partial string Preset { get; set; } = "Everything";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection), nameof(OpenText), nameof(CanOpen), nameof(SelectedWhen),
        nameof(CanContinueTo), nameof(ContinueToText), nameof(Lapsing), nameof(HasLapsing), nameof(LapsingText),
        nameof(SelectedTitle), nameof(SelectedDetail), nameof(SelectedColour))]
    public partial CalendarEvent? SelectedEvent { get; set; }
    public bool HasSelection => SelectedEvent is not null;
    // The panel binds to these rather than through SelectedEvent, which is null until an event is picked.
    public string SelectedTitle => SelectedEvent?.Title ?? "";
    public string SelectedDetail => SelectedEvent?.Detail ?? "";
    public string SelectedColour => SelectedEvent?.Colour ?? "#00000000";
    public bool CanOpen => SelectedEvent?.LinkPage is not null && _shell is not null;
    public string OpenText => SelectedEvent?.Link == CalendarLink.Inbox ? "Open the decision" : $"Open {SelectedEvent?.LinkPage}";
    public string SelectedWhen => SelectedEvent is { } e ? $"{e.CategoryText} · {e.Date.ToString("ddd d MMMM yyyy", CultureInfo.InvariantCulture)}" : "";

    /// <summary>Continue to the selected event's day: only for days still to come.</summary>
    public bool CanContinueTo => SelectedEvent is { } e && _world is { } w && e.Date > w.Date && _shell is not null;
    public string ContinueToText => SelectedEvent is { } e ? $"Continue to {e.Date.ToString("ddd d MMMM", CultureInfo.InvariantCulture)}" : "";

    /// <summary>Decisions that would lapse before the selected day: Continue stops on each one's last day.</summary>
    public IReadOnlyList<string> Lapsing => CanContinueTo && _world is { } w
        ? [.. CareerCommands.LapsingBefore(w, SelectedEvent!.Date).Select(i => $"{i.Title} (last day {i.Expires!.Value.AddDays(-1).ToString("d MMM", CultureInfo.InvariantCulture)})")]
        : [];
    public bool HasLapsing => Lapsing.Count > 0;
    public string LapsingText => Lapsing.Count switch
    {
        0 => "",
        1 => "1 decision needs an answer first. Continue will stop on its last day:",
        int n => $"{n} decisions need answers first. Continue will stop on the last day of each:",
    };

    public bool IsMonth => SelectedSubTab == Month;
    public bool IsWeek => SelectedSubTab == Week;
    public bool IsDay => SelectedSubTab == Day;
    public bool IsSeason => SelectedSubTab == Season;
    public bool IsAgenda => SelectedSubTab == Agenda;
    public bool IsTimeline => SelectedSubTab == Timeline;
    public bool CanMove => SelectedSubTab is not (Agenda or Timeline);

    public override void Refresh(World world)
    {
        bool first = _world is null;
        _world = world;
        if (first || Anchor == default) Anchor = world.Date;
        Build();
    }

    protected override void SubTabChanged(int value)
    {
        OnPropertyChanged(nameof(IsMonth));
        OnPropertyChanged(nameof(IsWeek));
        OnPropertyChanged(nameof(IsDay));
        OnPropertyChanged(nameof(IsSeason));
        OnPropertyChanged(nameof(IsAgenda));
        OnPropertyChanged(nameof(IsTimeline));
        OnPropertyChanged(nameof(CanMove));
        Build();
    }

    partial void OnPresetChanged(string value)
    {
        HashSet<CalendarCategory>? only = value switch
        {
            "Matches only" => [CalendarCategory.Match],
            "Club business" => [CalendarCategory.Club, CalendarCategory.Finance, CalendarCategory.Transfers],
            "Grounds" => [CalendarCategory.Infrastructure],
            "Squad" => [CalendarCategory.Match, CalendarCategory.Medical, CalendarCategory.Transfers, CalendarCategory.Youth],
            _ => null,
        };
        _quiet = true;
        foreach (var f in Filters) f.On = only is null || only.Contains(f.Category);
        _quiet = false;
        Build();
    }

    void FiltersChanged()
    {
        if (!_quiet) Build();
    }

    [RelayCommand]
    void Previous() => Move(-1);

    [RelayCommand]
    void Next() => Move(1);

    [RelayCommand]
    void Today()
    {
        if (_world is null) return;
        Anchor = _world.Date;
        Build();
    }

    /// <summary>Show a day in the day view (a month or week cell's "+N more" uses this).</summary>
    public void ShowDay(DateOnly date)
    {
        Anchor = date;
        if (SelectedSubTab == Day) Build();
        else SelectedSubTab = Day;
    }

    [RelayCommand]
    void OpenSelected()
    {
        if (SelectedEvent is { } e) _shell?.OpenEvent(e);
    }

    [RelayCommand]
    Task ContinueToSelected() => SelectedEvent is { } e && _shell is not null ? _shell.ContinueTo(e.Date) : Task.CompletedTask;

    void Move(int step)
    {
        Anchor = SelectedSubTab switch
        {
            Month => Anchor.AddMonths(step),
            Week => Anchor.AddDays(7 * step),
            Day => Anchor.AddDays(step),
            Season => Anchor.AddYears(step),
            _ => Anchor,
        };
        Build();
    }

    /// <summary>The first day of a season (1 July) that a date falls in.</summary>
    public static DateOnly SeasonStart(DateOnly d) => new(d.Month >= 7 ? d.Year : d.Year - 1, 7, 1);

    static DateOnly MondayOf(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    List<CalendarEvent> Shown(World w, DateOnly from, DateOnly to)
    {
        var on = Filters.Where(f => f.On).Select(f => f.Category).ToHashSet();
        return [.. CalendarEvents.Between(w, from, to).Where(e => on.Contains(e.Category))];
    }

    CalendarItem Item(CalendarEvent e) => new(e, new RelayCommand(() => SelectedEvent = e));

    void Build()
    {
        Days.Clear();
        Months.Clear();
        Weeks.Clear();
        if (_world is not { } w) return;
        var a = Anchor == default ? w.Date : Anchor;
        switch (SelectedSubTab)
        {
            case Month:
                {
                    var first = new DateOnly(a.Year, a.Month, 1);
                    var start = MondayOf(first);
                    var last = first.AddMonths(1).AddDays(-1);
                    int cells = (last.DayNumber - start.DayNumber + 1 + 6) / 7 * 7;
                    FillDays(w, start, cells, d => d.Month == a.Month, PerCell);
                    PeriodTitle = first.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
                    break;
                }
            case Week:
                {
                    var start = MondayOf(a);
                    FillDays(w, start, 7, _ => true, int.MaxValue);
                    PeriodTitle = $"Week of {start.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}";
                    break;
                }
            case Day:
                FillDays(w, a, 1, _ => true, int.MaxValue);
                PeriodTitle = a.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture);
                break;
            case Season:
                {
                    var start = SeasonStart(a);
                    var events = Shown(w, start, start.AddYears(1).AddDays(-1));
                    for (var m = start; m < start.AddYears(1); m = m.AddMonths(1))
                    {
                        var inMonth = events.Where(e => e.Date.Year == m.Year && e.Date.Month == m.Month).ToList();
                        int matches = inMonth.Count(e => e.Category == CalendarCategory.Match);
                        var others = inMonth.Where(e => e.Category != CalendarCategory.Match && e.Title is not ("Monthly accounts" or "Board's monthly update")).ToList();
                        string summary = matches switch { 0 => "No matches", 1 => "1 match", _ => $"{matches} matches" };
                        Months.Add(new CalendarMonth(m.ToString("MMMM yyyy", CultureInfo.InvariantCulture), summary, [.. others.Select(Item)]));
                    }
                    PeriodTitle = $"Season {start.Year}/{(start.Year + 1) % 100:00}";
                    break;
                }
            case Timeline:
                Gantt = w.Career?.Club is { } club ? ProjectTimeline.Build(w, club, proposals: true) : ProjectTimeline.None;
                PeriodTitle = "Building work, approved and proposed";
                break;
            default:
                {
                    var monday = MondayOf(w.Date);
                    var end = new DateOnly(w.SeasonYear + 1, 6, 30);
                    var events = Shown(w, w.Date, end);
                    for (var start = monday; start <= end; start = start.AddDays(7))
                    {
                        var weekEnd = start.AddDays(6);
                        var inWeek = events.Where(e => e.Date >= start && e.Date <= weekEnd).ToList();
                        if (inWeek.Count == 0) continue;
                        string title = start <= w.Date ? "This week" : $"Week of {Format.ShortDate(start)}";
                        Weeks.Add(new CalendarWeek(title, [.. inWeek.Select(Item)]));
                    }
                    PeriodTitle = "From today to the end of the season";
                    break;
                }
        }
        if (SelectedEvent is { } sel && !Shown(w, sel.Date, sel.Date).Contains(sel)) SelectedEvent = null;
    }

    void FillDays(World w, DateOnly start, int count, Func<DateOnly, bool> inPeriod, int cap)
    {
        var events = Shown(w, start, start.AddDays(count - 1));
        for (int i = 0; i < count; i++)
        {
            var d = start.AddDays(i);
            var on = events.Where(e => e.Date == d).OrderBy(e => e.Kind).ToList();
            var shown = on.Take(cap).Select(Item).ToList();
            Days.Add(new CalendarDay(d, inPeriod(d), d == w.Date, shown, on.Count - shown.Count, new RelayCommand(() => ShowDay(d))));
        }
    }
}
