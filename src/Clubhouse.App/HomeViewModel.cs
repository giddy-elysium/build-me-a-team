using System.Collections.ObjectModel;
using Clubhouse.Core.Boards;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Simulation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Clubhouse.App;

/// <summary>A big number with a caption, and a chip that says how it is going.</summary>
public sealed record StatTile(string Caption, string Value, string? Note = null, string? Chip = null, string ChipKind = "neutral");

/// <summary>A result in the form guide: W, D or L, with the score and opponent for the tooltip.</summary>
public sealed record FormResult(string Letter, string Detail)
{
    public string Kind => Letter switch { "W" => "good", "L" => "bad", _ => "neutral" };
}

/// <summary>A decision on Home, with the command that opens it in the inbox.</summary>
public sealed record DecisionLink(InboxEntry Entry, System.Windows.Input.ICommand Open);

/// <summary>The next match, for the hero card.</summary>
public sealed record NextMatch(string Opponent, string Venue, string When, string Competition, string Positions);

/// <summary>
/// Home: what needs you before you press Continue, the next match, how the season is going, and the latest news.
/// </summary>
public sealed partial class HomeViewModel(ShellViewModel shell) : PageViewModel
{
    public override string Title => "Home";

    public ObservableCollection<DecisionLink> NeedsYou { get; } = [];
    public ObservableCollection<InboxEntry> Latest { get; } = [];
    public ObservableCollection<FormResult> Form { get; } = [];
    public ObservableCollection<StandingRow> TableSlice { get; } = [];
    public ObservableCollection<StatTile> Tiles { get; } = [];
    public ObservableCollection<CalendarEvent> Coming { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNextMatch))]
    public partial NextMatch? Next { get; set; }
    public bool HasNextMatch => Next is not null;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNeedsYou), nameof(AllClear))]
    public partial int NeedsYouCount { get; set; }
    public bool HasNeedsYou => NeedsYouCount > 0;
    public bool AllClear => NeedsYouCount == 0;

    [ObservableProperty] public partial string Greeting { get; set; } = "";
    [ObservableProperty] public partial bool Employed { get; set; }
    [ObservableProperty] public partial string TableTitle { get; set; } = "";

    public override void Refresh(World world)
    {
        var w = world;
        var career = w.Career;
        var clubId = career?.Club;
        Employed = clubId is not null;
        string manager = career is null ? "" : w.Manager(career.Manager).FirstName;
        Greeting = clubId is { } c ? $"Good morning, {manager}. It's {Format.Date(w.Date)} at {w.Club(c).Name}."
            : $"Good morning, {manager}. It's {Format.Date(w.Date)}, and you are looking for a club.";

        NeedsYou.Clear();
        Latest.Clear();
        if (career is not null)
        {
            foreach (var i in career.PendingDecisions.OrderBy(i => i.Expires ?? DateOnly.MaxValue))
            {
                var entry = InboxEntry.From(i);
                NeedsYou.Add(new DecisionLink(entry, new RelayCommand(() => Open(entry))));
            }
            for (int i = career.Inbox.Count - 1; i >= 0 && Latest.Count < 5; i--)
                if (!career.Inbox[i].NeedsAction) Latest.Add(InboxEntry.From(career.Inbox[i]));
        }
        NeedsYouCount = NeedsYou.Count;

        Coming.Clear();
        foreach (var e in CalendarEvents.Between(w, w.Date, w.Date.AddDays(13)).Where(e => e.Kind != CalendarKind.Match).Take(5)) Coming.Add(e);

        Form.Clear();
        TableSlice.Clear();
        Tiles.Clear();
        Next = null;
        TableTitle = "";
        if (clubId is not { } id)
        {
            int vacancies = ManagerMarketSummary(w);
            Tiles.Add(new StatTile("Vacancies", vacancies.ToString(System.Globalization.CultureInfo.InvariantCulture), "Clubs looking for a manager"));
            Tiles.Add(new StatTile("Applications", (career?.Applications.Count ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture), "Waiting for a board's answer"));
            return;
        }

        var club = w.Club(id);
        var comp = w.Competition(club.Competition);
        var table = BoardRoom.CurrentTable(w, comp);
        int mine = table.FindIndex(r => r.Club == id);
        string Pos(ClubId c) => BoardRoom.Ordinal(table.FindIndex(r => r.Club == c) + 1);

        // Next match
        var next = w.Fixtures.Where(f => !f.Played && (f.Home == id || f.Away == id)).OrderBy(f => f.Date).FirstOrDefault();
        if (next is not null)
        {
            bool home = next.Home == id;
            var opp = home ? next.Away : next.Home;
            int days = next.Date.DayNumber - w.Date.DayNumber;
            string when = days switch { 0 => "Today", 1 => "Tomorrow", _ => $"{Format.Date(next.Date)}, in {days} days" };
            string positions = next.SeasonYear == w.SeasonYear ? $"You are {Pos(id)}, they are {Pos(opp)}" : "First match of the season";
            Next = new NextMatch(w.Club(opp).Name, home ? "Home" : "Away", when, w.Competition(next.Competition).Name, positions);
        }

        // Form: the last five league results
        foreach (var f in w.Fixtures.Where(f => f.Played && (f.Home == id || f.Away == id)).OrderByDescending(f => f.Date).Take(5).Reverse())
        {
            bool home = f.Home == id;
            int us = home ? f.HomeGoals : f.AwayGoals, them = home ? f.AwayGoals : f.HomeGoals;
            Form.Add(new FormResult(us > them ? "W" : us == them ? "D" : "L", $"{us}-{them} v {w.Club(home ? f.Away : f.Home).ShortName} ({(home ? "H" : "A")})"));
        }

        // Table: two places either side of the player's club
        TableTitle = comp.Name;
        int from = Math.Clamp(mine - 2, 0, Math.Max(0, table.Count - 5));
        for (int i = from; i < Math.Min(table.Count, from + 5); i++)
        {
            var r = table[i];
            TableSlice.Add(new StandingRow(i + 1, w.Club(r.Club).Name, r.Played, r.Won, r.Drawn, r.Lost, r.GoalsFor, r.GoalsAgainst,
                                           r.GoalDifference, r.Points, r.Club == id, ""));
        }

        // Tiles: position, money, wages, the board
        Tiles.Add(new StatTile("League position", BoardRoom.Ordinal(mine + 1), $"of {table.Count} in {comp.Name}"));
        Tiles.Add(new StatTile("Balance", Format.Money(club.Balance), $"Transfer budget {Format.Money(club.TransferBudget)}",
                               club.Balance < 0 ? "In debt" : null, club.Balance < 0 ? "bad" : "neutral"));
        long bill = Economics.WeeklyWageBill(w, id);
        bool over = bill > club.WageBudget;
        Tiles.Add(new StatTile("Wages a week", Format.Money(bill), $"Budget {Format.Money(club.WageBudget)}",
                               over ? "Over budget" : "Within budget", over ? "bad" : "good"));
        double conf = club.Board.Confidence;
        Tiles.Add(new StatTile("Board confidence", $"{conf:0}", "out of 100", BoardWord(conf), conf >= 55 ? "good" : conf >= 35 ? "warn" : "bad"));
    }

    /// <summary>How the board feels, in a word (the thresholds match the board's warning and ultimatum).</summary>
    public static string BoardWord(double confidence) => confidence switch
    {
        >= 75 => "Delighted",
        >= 55 => "Pleased",
        >= 35 => "Uneasy",
        >= 20 => "Worried",
        _ => "Losing patience",
    };

    static int ManagerMarketSummary(World w) => Core.Careers.ManagerMarket.Vacancies(w).Count;

    /// <summary>Open a decision in the inbox.</summary>
    void Open(InboxEntry entry)
    {
        shell.Navigate(shell.Inbox);
        shell.Inbox.Select(entry.Id);
    }

    [RelayCommand]
    void GoTo(string page) => shell.NavigateTo(page);
}
