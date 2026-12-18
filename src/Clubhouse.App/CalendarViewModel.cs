using System.Collections.ObjectModel;
using Clubhouse.Core.Domain;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Clubhouse.App;

/// <summary>A week of the calendar on the Calendar page.</summary>
public sealed record CalendarWeek(string Title, IReadOnlyList<CalendarEvent> Events);

/// <summary>The calendar: what is coming, week by week, and the fixed points of the season.</summary>
public sealed partial class CalendarViewModel : PageViewModel
{
    public override string Title => "Calendar";
    public override IReadOnlyList<string> SubTabs { get; } = ["Next 8 weeks", "Rest of the season"];
    public ObservableCollection<CalendarWeek> Weeks { get; } = [];
    [ObservableProperty] public partial CalendarEvent? SelectedEvent { get; set; }
    World? _world;

    public override void Refresh(World world)
    {
        _world = world;
        Build();
    }

    protected override void SubTabChanged(int value) => Build();

    void Build()
    {
        Weeks.Clear();
        if (_world is not { } w) return;
        // Weeks run Monday to Sunday, from the Monday of this week.
        var monday = w.Date.AddDays(-(((int)w.Date.DayOfWeek + 6) % 7));
        var end = SelectedSubTab == 0 ? monday.AddDays(8 * 7 - 1) : new DateOnly(w.SeasonYear + 1, 6, 30);
        var events = CalendarEvents.Between(w, w.Date, end);
        for (var start = monday; start <= end; start = start.AddDays(7))
        {
            var weekEnd = start.AddDays(6);
            var inWeek = events.Where(e => e.Date >= start && e.Date <= weekEnd).ToList();
            if (inWeek.Count == 0) continue;
            string title = start <= w.Date ? "This week" : $"Week of {Format.ShortDate(start)}";
            Weeks.Add(new CalendarWeek(title, inWeek));
        }
    }
}
