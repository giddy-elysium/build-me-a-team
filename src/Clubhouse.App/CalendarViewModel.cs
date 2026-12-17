using System.Collections.ObjectModel;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Simulation;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Clubhouse.App;

public enum CalendarKind { Match, Deadline, NeedsYou, Club, Season }

/// <summary>Something on a date: a match, a deadline, a decision to make, or a fixed point in the season.</summary>
public sealed record CalendarEvent(DateOnly Date, CalendarKind Kind, string Title, string? Detail = null)
{
    public string DateText => Format.ShortDate(Date);
    public string DayText => Date.ToString("ddd", System.Globalization.CultureInfo.InvariantCulture);
    public string Chip => Kind switch { CalendarKind.Match => "good", CalendarKind.NeedsYou => "warn", CalendarKind.Deadline => "info", _ => "neutral" };

    public string KindText => Kind switch
    {
        CalendarKind.Match => "Match",
        CalendarKind.Deadline => "Deadline",
        CalendarKind.NeedsYou => "Needs you",
        CalendarKind.Club => "Club",
        _ => "Season",
    };
}

/// <summary>The dates that matter to the player, worked out from the world (nothing here is stored).</summary>
public static class CalendarEvents
{
    /// <summary>A project's last day, titled by what the work is: "Roof on the West Stand finishes".</summary>
    public static CalendarEvent ProjectEnds(FacilityProject p)
    {
        string where = Names.Stand(p.Stand);
        string Seats() => $"{p.AddedSeats:N0} new seats.";
        string Cap(string s) => s.Length == 0 ? s : $"{char.ToUpperInvariant(s[0])}{s[1..]}";
        var (title, detail) = p.Work switch
        {
            StadiumWork.Facility => ("Facility work finishes", Cap(Clubhouse.Core.Clubs.StadiumFacilities.Describe(p) ?? "a facility") + "."),
            StadiumWork.Building => ("Building on the estate finishes", Cap(Clubhouse.Core.Clubs.StadiumFacilities.Describe(p) ?? "a building") + "."),
            StadiumWork.TrainingGround => ("Training ground finishes", "The club's own training ground opens."),
            StadiumWork.Roof => ($"Roof on the {where} finishes", "Shelter for the crowd, and a louder stand."),
            StadiumWork.Tier => ($"Second tier of the {where} finishes", Seats()),
            StadiumWork.Corner => ($"{where} finishes", Seats()),
            StadiumWork.Floodlights => ("New floodlights finish", "Brighter lights for evening and televised matches."),
            StadiumWork.Screen => ($"Video screen at the {where} finishes", "Replays and scores for the crowd."),
            StadiumWork.Exterior => ("New exterior finishes", "A smarter face for the ground."),
            _ => ($"{where} expansion finishes", Seats()),
        };
        return new CalendarEvent(p.End, CalendarKind.Club, title, detail);
    }

    /// <summary>Events from <paramref name="from"/> to <paramref name="to"/> inclusive, in date order.</summary>
    public static List<CalendarEvent> Between(World w, DateOnly from, DateOnly to)
    {
        var list = new List<CalendarEvent>();
        var career = w.Career;
        var club = career?.Club;

        if (club is { } id)
            foreach (var f in w.Fixtures)
            {
                if (f.Date < from || f.Date > to || (f.Home != id && f.Away != id)) continue;
                bool home = f.Home == id;
                string opponent = w.Club(home ? f.Away : f.Home).Name;
                string detail = f.Played ? $"{(home ? f.HomeGoals : f.AwayGoals)}-{(home ? f.AwayGoals : f.HomeGoals)}" : w.Competition(f.Competition).Name;
                list.Add(new CalendarEvent(f.Date, CalendarKind.Match, $"{opponent} ({(home ? "H" : "A")})", detail));
            }

        if (career is not null)
            foreach (var i in career.PendingDecisions)
                if (i.Expires is { } e && e >= from && e <= to)
                    list.Add(new CalendarEvent(e, CalendarKind.NeedsYou, $"Decide: {i.Title}", "The decision lapses after this day."));

        if (club is { } mine)
            foreach (var p in w.Projects)
                if (p.Club == mine && p.Status == ProjectStatus.InProgress && p.End >= from && p.End <= to)
                    list.Add(ProjectEnds(p));

        for (var d = from; d <= to; d = d.AddDays(1))
        {
            if (d is { Month: 7, Day: 1 })
            {
                list.Add(new CalendarEvent(d, CalendarKind.Season, "New season", "The board sets this season's objectives."));
                list.Add(new CalendarEvent(d, CalendarKind.Deadline, "Transfer window opens", "Open until 31 August."));
            }
            if (d is { Month: 1, Day: 1 }) list.Add(new CalendarEvent(d, CalendarKind.Deadline, "Transfer window opens", "Open until 31 January."));
            if (GameSimulator.InTransferWindow(d) && !GameSimulator.InTransferWindow(d.AddDays(1)))
                list.Add(new CalendarEvent(d, CalendarKind.Deadline, "Transfer deadline day", "The window shuts at the end of the day."));
            if (d.Day == 1 && club is not null) list.Add(new CalendarEvent(d, CalendarKind.Club, "Board's monthly update"));
            if (d is { Month: 3, Day: 15 }) list.Add(new CalendarEvent(d, CalendarKind.Club, "Youth intake", "New youth players join the squad."));
            if (d is { Month: 5, Day: 1 }) list.Add(new CalendarEvent(d, CalendarKind.Deadline, "Contract renewals", "Renew anyone you want to keep before 30 June."));
            if (d is { Month: 6, Day: 1 }) list.Add(new CalendarEvent(d, CalendarKind.Season, "End of season", "Honours, promotion and relegation."));
            if (d is { Month: 6, Day: 30 }) list.Add(new CalendarEvent(d, CalendarKind.Deadline, "Contracts end", "Expiring contracts end and loans return."));
        }
        return [.. list.OrderBy(e => e.Date).ThenBy(e => e.Kind)];
    }

    /// <summary>The top bar's week: today and the next six days, each with its most important event.</summary>
    public static List<WeekDay> Week(World w)
    {
        var events = Between(w, w.Date, w.Date.AddDays(6));
        var days = new List<WeekDay>(7);
        for (int i = 0; i < 7; i++)
        {
            var d = w.Date.AddDays(i);
            var top = events.Where(e => e.Date == d).OrderBy(e => e.Kind).FirstOrDefault();
            days.Add(new WeekDay(d.ToString("ddd", System.Globalization.CultureInfo.InvariantCulture),
                d.Day.ToString(System.Globalization.CultureInfo.InvariantCulture), i == 0,
                top?.Title, top?.Kind ?? CalendarKind.Season));
        }
        return days;
    }
}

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
