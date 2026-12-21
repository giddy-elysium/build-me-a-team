using System.Globalization;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Simulation;
using ProjectLife = Clubhouse.Core.Clubs.Projects;

namespace Clubhouse.App;

/// <summary>How the top bar and Home rank an event: a match, a deadline, a decision, club news or a fixed date.</summary>
public enum CalendarKind { Match, Deadline, NeedsYou, Club, Season }

/// <summary>What an event is about: the calendar's filters and colours.</summary>
public enum CalendarCategory { Match, Transfers, Infrastructure, Club, Finance, Medical, Youth, Season }

/// <summary>The screen an event opens.</summary>
public enum CalendarLink { None, MatchCentre, Fixtures, Tables, Inbox, Squad, Staff, Transfers, Loans, Finances, Board, Career, Stadium, Facilities, Training, Academy, Estate, GroundRules }

/// <summary>How soon an event needs attention.</summary>
public enum CalendarUrgency { Normal, Soon, Urgent }

/// <summary>
/// Something on a date: a match, a deadline, a decision to make, building work finishing, a player fit again. Worked
/// out from the world each time it is asked for, never stored.
/// </summary>
public sealed record CalendarEvent(DateOnly Date, CalendarKind Kind, string Title, string? Detail = null)
{
    public CalendarCategory Category { get; init; } = CalendarCategory.Season;
    /// <summary>The screen the event opens, and the thing on it (a fixture, an inbox item, a project) where it has one.</summary>
    public CalendarLink Link { get; init; }
    public int? LinkId { get; init; }
    public CalendarUrgency Urgency { get; init; }
    /// <summary>Continue stops on this day for it: a match of yours, a decision, a ground-rule deadline.</summary>
    public bool Stops { get; init; }

    public string DateText => Format.ShortDate(Date);
    public string DayText => Date.ToString("ddd", CultureInfo.InvariantCulture);
    public string Chip => Kind switch { CalendarKind.Match => "good", CalendarKind.NeedsYou => "warn", CalendarKind.Deadline => "info", _ => "neutral" };

    public string KindText => Kind switch
    {
        CalendarKind.Match => "Match",
        CalendarKind.Deadline => "Deadline",
        CalendarKind.NeedsYou => "Needs you",
        CalendarKind.Club => "Club",
        _ => "Season",
    };

    public string CategoryText => CalendarEvents.CategoryName(Category);
    /// <summary>The category's colour, as a hex string.</summary>
    public string Colour => CalendarEvents.ColourFor(Category);

    /// <summary>The sidebar title of the screen the event opens, or null.</summary>
    public string? LinkPage => CalendarEvents.PageFor(Link);
}

/// <summary>The dates that matter to the player, gathered from every system that has one.</summary>
public static class CalendarEvents
{
    /// <summary>One system's events between two dates (inclusive) for the player's club, if they have one.</summary>
    public delegate IEnumerable<CalendarEvent> Provider(World w, ClubId? club, DateOnly from, DateOnly to);

    /// <summary>Every system that puts dates in the calendar.</summary>
    public static readonly IReadOnlyList<(string Name, Provider Get)> Providers =
    [
        ("Fixtures", Fixtures),
        ("Decisions", Decisions),
        ("Building work", Projects),
        ("Contracts", Contracts),
        ("Loans", Loans),
        ("Injuries", Injuries),
        ("Ground rules", GroundRuleDeadlines),
        ("Maintenance", Maintenance),
        ("Finance", Finance),
        ("Board", Board),
        ("Season", Season),
    ];

    public static string CategoryName(CalendarCategory c) => c switch
    {
        CalendarCategory.Match => "Matches",
        CalendarCategory.Transfers => "Transfers and contracts",
        CalendarCategory.Infrastructure => "Grounds",
        CalendarCategory.Club => "Club and board",
        CalendarCategory.Finance => "Finance",
        CalendarCategory.Medical => "Medical",
        CalendarCategory.Youth => "Youth",
        _ => "Season",
    };

    /// <summary>
    /// Each category's colour. They differ in lightness as well as hue, so they can be told apart without colour vision,
    /// and each is dark enough for white text and for a 4.5:1 contrast on the page.
    /// </summary>
    public static string ColourFor(CalendarCategory c) => c switch
    {
        CalendarCategory.Match => "#1F5FBF",
        CalendarCategory.Transfers => "#B0245A",
        CalendarCategory.Infrastructure => "#B44A12",
        CalendarCategory.Club => "#7B3FB5",
        CalendarCategory.Finance => "#806000",
        CalendarCategory.Medical => "#00796B",
        CalendarCategory.Youth => "#2E7D32",
        _ => "#546E7A",
    };

    public static string? PageFor(CalendarLink link) => link switch
    {
        CalendarLink.MatchCentre => "Match centre",
        CalendarLink.Fixtures => "Fixtures",
        CalendarLink.Tables => "Tables",
        CalendarLink.Inbox => "Inbox",
        CalendarLink.Squad => "Squad",
        CalendarLink.Staff => "Staff",
        CalendarLink.Transfers => "Transfers",
        CalendarLink.Loans => "Loans",
        CalendarLink.Finances => "Finances",
        CalendarLink.Board => "Board",
        CalendarLink.Career => "Career and jobs",
        CalendarLink.Stadium => "Stadium",
        CalendarLink.Facilities => "Facilities",
        CalendarLink.Training => "Training centre",
        CalendarLink.Academy => "Youth academy",
        CalendarLink.Estate => "Estate",
        CalendarLink.GroundRules => "Ground rules",
        _ => null,
    };

    /// <summary>Events from <paramref name="from"/> to <paramref name="to"/> inclusive, in date order.</summary>
    public static List<CalendarEvent> Between(World w, DateOnly from, DateOnly to)
    {
        var club = w.Career?.Club;
        var list = new List<CalendarEvent>();
        foreach (var (_, get) in Providers) list.AddRange(get(w, club, from, to));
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
            days.Add(new WeekDay(d.ToString("ddd", CultureInfo.InvariantCulture),
                d.Day.ToString(CultureInfo.InvariantCulture), i == 0,
                top?.Title, top?.Kind ?? CalendarKind.Season));
        }
        return days;
    }

    static CalendarUrgency Due(World w, DateOnly date) => (date.DayNumber - w.Date.DayNumber) switch
    {
        <= 7 => CalendarUrgency.Urgent,
        <= 21 => CalendarUrgency.Soon,
        _ => CalendarUrgency.Normal,
    };

    // ---------------------------------------------------------------- providers

    /// <summary>The player's club's matches: the score once played, the competition before.</summary>
    public static IEnumerable<CalendarEvent> Fixtures(World w, ClubId? club, DateOnly from, DateOnly to)
    {
        if (club is not { } id) yield break;
        foreach (var f in w.Fixtures)
        {
            if (f.Date < from || f.Date > to || (f.Home != id && f.Away != id)) continue;
            bool home = f.Home == id;
            string opponent = w.Club(home ? f.Away : f.Home).Name;
            string detail = f.Played ? $"{(home ? f.HomeGoals : f.AwayGoals)}-{(home ? f.AwayGoals : f.HomeGoals)}" : w.Competition(f.Competition).Name;
            yield return new CalendarEvent(f.Date, CalendarKind.Match, $"{opponent} ({(home ? "H" : "A")})", detail)
            {
                Category = CalendarCategory.Match,
                Link = !f.Played && f.Date == w.Date ? CalendarLink.MatchCentre : CalendarLink.Fixtures,
                LinkId = f.Id.Value,
                Stops = !f.Played,
            };
        }
    }

    /// <summary>Decisions waiting in the inbox, on the day they lapse.</summary>
    public static IEnumerable<CalendarEvent> Decisions(World w, ClubId? club, DateOnly from, DateOnly to)
    {
        if (w.Career is not { } career) yield break;
        foreach (var i in career.PendingDecisions)
        {
            if (i.Expires is not { } e || e < from || e > to) continue;
            var category = i.Decision switch
            {
                DecisionKind.SignPlayer or DecisionKind.RenewContract or DecisionKind.MakeBid or DecisionKind.SellPlayer or DecisionKind.LoanOut => CalendarCategory.Transfers,
                DecisionKind.PickTeam or DecisionKind.ApproveSelection => CalendarCategory.Match,
                _ => CalendarCategory.Club,
            };
            yield return new CalendarEvent(e, CalendarKind.NeedsYou, $"Decide: {i.Title}", "The decision lapses after this day.")
            {
                Category = category, Link = CalendarLink.Inbox, LinkId = i.Id, Urgency = Due(w, e), Stops = true,
            };
        }
    }

    /// <summary>A project's last day, titled by what the work is: "Roof on the West Stand finishes".</summary>
    public static CalendarEvent ProjectEnds(FacilityProject p)
    {
        string where = Names.Stand(p.Stand);
        string Seats() => $"{p.AddedSeats:N0} new seats.";
        string Cap(string s) => s.Length == 0 ? s : $"{char.ToUpperInvariant(s[0])}{s[1..]}";
        var (title, detail) = p.Work switch
        {
            StadiumWork.Facility => ("Facility work finishes", Cap(StadiumFacilities.Describe(p) ?? "a facility") + "."),
            StadiumWork.Building => ("Building on the estate finishes", Cap(StadiumFacilities.Describe(p) ?? "a building") + "."),
            StadiumWork.TrainingGround => ("Training ground finishes", "The club's own training ground opens."),
            StadiumWork.Roof => ($"Roof on the {where} finishes", "Shelter for the crowd, and a louder stand."),
            StadiumWork.Tier => ($"Second tier of the {where} finishes", Seats()),
            StadiumWork.Corner => ($"{where} finishes", Seats()),
            StadiumWork.Floodlights => ("New floodlights finish", "Brighter lights for evening and televised matches."),
            StadiumWork.Screen => ($"Video screen at the {where} finishes", "Replays and scores for the crowd."),
            StadiumWork.Exterior => ("New exterior finishes", "A smarter face for the ground."),
            _ => ($"{where} expansion finishes", Seats()),
        };
        var link = p.Work switch
        {
            StadiumWork.Facility => FacilityPage(p.Facility),
            StadiumWork.Building => CalendarLink.Estate,
            StadiumWork.TrainingGround => CalendarLink.Training,
            _ => CalendarLink.Stadium,
        };
        return new CalendarEvent(p.End, CalendarKind.Club, title, detail) { Category = CalendarCategory.Infrastructure, Link = link, LinkId = p.Id };
    }

    /// <summary>The page a facility is on: the training centre, the academy, or the stadium's facilities.</summary>
    public static CalendarLink FacilityPage(string? key)
    {
        if (key is null || Catalogue.Current.Find(key) is not { } def) return CalendarLink.Facilities;
        if (Catalogue.TrainingCategories.Any(c => c.Key == def.Category)) return CalendarLink.Training;
        if (Catalogue.AcademyCategories.Any(c => c.Key == def.Category)) return CalendarLink.Academy;
        return CalendarLink.Facilities;
    }

    /// <summary>
    /// Building work at the player's club: the day planned work starts, the day work finishes, and each stage payment
    /// still to be made for work paid in stages.
    /// </summary>
    public static IEnumerable<CalendarEvent> Projects(World w, ClubId? club, DateOnly from, DateOnly to)
    {
        if (club is not { } mine) yield break;
        foreach (var p in w.Projects)
        {
            if (p.Club != mine || !p.Booked) continue;
            var ends = ProjectEnds(p);
            if (p.Status == ProjectStatus.Scheduled && p.Start >= from && p.Start <= to)
                yield return ends with
                {
                    Date = p.Start,
                    Title = "Building work starts",
                    Detail = $"{Cap(ProjectLife.Describe(p))}, planned and approved: {Money(p.Cost)}.",
                };
            if (p.End >= from && p.End <= to) yield return ends;
            if (!p.Staged) continue;
            var stages = ProjectLife.Stages(p);
            foreach (var s in stages)
                if (s.Due >= from && s.Due <= to && s.Due >= w.Date && !w.Ledger.Contains(ProjectLife.Key(p, s.Index)))
                    yield return new CalendarEvent(s.Due, CalendarKind.Club, $"Stage payment: {Money(s.Amount)}",
                        $"{s.Label} of {stages.Count} for {ProjectLife.Describe(p)}.")
                    {
                        Category = CalendarCategory.Finance, Link = ends.Link, LinkId = p.Id,
                    };
        }
    }

    static string Cap(string s) => s.Length == 0 ? s : $"{char.ToUpperInvariant(s[0])}{s[1..]}";
    static string Money(long amount) => $"£{amount.ToString("N0", CultureInfo.InvariantCulture)}";

    /// <summary>Players' and staff contracts at the player's club, on the day they end: one event a day for each.</summary>
    public static IEnumerable<CalendarEvent> Contracts(World w, ClubId? club, DateOnly from, DateOnly to)
    {
        if (club is not { } mine) yield break;
        var ending = w.Contracts
            .Where(c => c.Status == ContractStatus.Active && c.Club == mine && c.End >= from && c.End <= to && c.Kind is ContractKind.Player or ContractKind.Staff)
            .GroupBy(c => (c.End, c.Kind))
            .OrderBy(g => g.Key.End);
        foreach (var g in ending)
        {
            var names = g.Select(c => w.PersonName(c.Person)).Order(StringComparer.Ordinal).ToList();
            bool players = g.Key.Kind == ContractKind.Player;
            string title = names.Count == 1 ? $"{names[0]}'s contract ends" : players ? $"{names.Count} players' contracts end" : $"{names.Count} staff contracts end";
            string detail = names.Count == 1 ? (players ? "Renew it before then to keep the player." : "Renew it before then, or find a replacement.")
                : string.Join(", ", names.Take(5)) + (names.Count > 5 ? $" and {names.Count - 5} more." : ".");
            yield return new CalendarEvent(g.Key.End, CalendarKind.Deadline, title, detail)
            {
                Category = CalendarCategory.Transfers, Link = players ? CalendarLink.Squad : CalendarLink.Staff, Urgency = Due(w, g.Key.End),
            };
        }
    }

    /// <summary>Loans in and out of the player's club, on the day they end.</summary>
    public static IEnumerable<CalendarEvent> Loans(World w, ClubId? club, DateOnly from, DateOnly to)
    {
        if (club is not { } mine) yield break;
        foreach (var l in w.Loans)
        {
            if (!l.Active || l.End < from || l.End > to || (l.Parent != mine && l.Borrower != mine)) continue;
            string name = w.PersonName(l.Player);
            bool ours = l.Parent == mine;
            yield return new CalendarEvent(l.End, CalendarKind.Club, ours ? $"{name} returns from loan" : $"{name}'s loan ends",
                ours ? $"Back from {w.Club(l.Borrower).Name}." : $"Goes back to {w.Club(l.Parent).Name}.")
            {
                Category = CalendarCategory.Transfers, Link = CalendarLink.Loans,
            };
        }
    }

    /// <summary>Injured players at the player's club, on the day they are fit again.</summary>
    public static IEnumerable<CalendarEvent> Injuries(World w, ClubId? club, DateOnly from, DateOnly to)
    {
        if (club is not { } mine) yield break;
        foreach (var p in w.Squad(mine))
            if (p.InjuredUntil is { } back && back >= from && back <= to && back > w.Date)
                yield return new CalendarEvent(back, CalendarKind.Club, $"{p.Name} fit again", "Back from injury and available to pick.")
                {
                    Category = CalendarCategory.Medical, Link = CalendarLink.Squad, LinkId = p.Id.Value,
                };
    }

    /// <summary>Ground rules the player's ground fails, on the day the league starts to enforce them.</summary>
    public static IEnumerable<CalendarEvent> GroundRuleDeadlines(World w, ClubId? club, DateOnly from, DateOnly to)
    {
        if (club is not { } mine) yield break;
        foreach (var i in w.Club(mine).GroundIssues)
        {
            if (i.Enforced || i.Deadline < from || i.Deadline > to || GroundRules.Rule(i.Rule) is not { } rule) continue;
            yield return new CalendarEvent(i.Deadline, CalendarKind.Deadline, $"Ground rule deadline: {GroundRules.Title(rule)}",
                "If the ground still fails the rule and no work to fix it is under way, the league enforces it.")
            {
                Category = CalendarCategory.Infrastructure, Link = CalendarLink.GroundRules, Urgency = Due(w, i.Deadline), Stops = true,
            };
        }
    }

    /// <summary>
    /// Facilities at the player's club that will wear out, on the first of the month they drop below
    /// <see cref="FacilityMaintenance.WornOut"/> at the current level of care. A forecast: repairs push it back.
    /// </summary>
    public static IEnumerable<CalendarEvent> Maintenance(World w, ClubId? club, DateOnly from, DateOnly to)
    {
        if (club is not { } mine) yield break;
        var c = w.Club(mine);
        var nextMonth = new DateOnly(w.Date.Year, w.Date.Month, 1).AddMonths(1);
        foreach (var f in c.Facilities)
        {
            if (Catalogue.Current.Find(f.Key) is not { } def || f.Condition < FacilityMaintenance.WornOut) continue;
            if (StadiumFacilities.Building(w, mine, def.Key) is not null) continue;
            double wear = FacilityMaintenance.MonthlyWear(def, f.Level, c.Maintenance);
            if (wear <= 0) continue;
            int months = Math.Max(1, (int)Math.Floor((f.Condition - FacilityMaintenance.WornOut) / wear) + 1);
            var date = nextMonth.AddMonths(months - 1);
            if (date < from || date > to) continue;
            yield return new CalendarEvent(date, CalendarKind.Club, $"{def.Name} wears out",
                c.MaintenanceDelegated ? "Expected at today's level of care. The operations team refurbishes it if the club can afford it."
                                       : "Expected at today's level of care. Worn out, it gives less until it is refurbished.")
            {
                Category = CalendarCategory.Infrastructure, Link = FacilityPage(def.Key),
            };
        }
    }

    /// <summary>The first of each month: wages and running costs go out, central and commercial money comes in.</summary>
    public static IEnumerable<CalendarEvent> Finance(World w, ClubId? club, DateOnly from, DateOnly to)
    {
        if (club is null) yield break;
        for (var d = new DateOnly(from.Year, from.Month, 1); d <= to; d = d.AddMonths(1))
            if (d >= from)
                yield return new CalendarEvent(d, CalendarKind.Club, "Monthly accounts",
                    "Wages, running costs and upkeep are paid; central and commercial money comes in.")
                {
                    Category = CalendarCategory.Finance, Link = CalendarLink.Finances,
                };
    }

    /// <summary>The first of each month: the board's update on how it rates the player, and why.</summary>
    public static IEnumerable<CalendarEvent> Board(World w, ClubId? club, DateOnly from, DateOnly to)
    {
        if (club is null) yield break;
        for (var d = new DateOnly(from.Year, from.Month, 1); d <= to; d = d.AddMonths(1))
            if (d >= from)
                yield return new CalendarEvent(d, CalendarKind.Club, "Board's monthly update", "How the board rates you this month, and why.")
                {
                    Category = CalendarCategory.Club, Link = CalendarLink.Board,
                };
    }

    /// <summary>The fixed points of every season: windows, the youth intake, renewals, the end and start of a season.</summary>
    public static IEnumerable<CalendarEvent> Season(World w, ClubId? club, DateOnly from, DateOnly to)
    {
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            if (d is { Month: 7, Day: 1 })
            {
                yield return new CalendarEvent(d, CalendarKind.Season, "New season", "The board sets this season's objectives.") { Link = CalendarLink.Board };
                yield return new CalendarEvent(d, CalendarKind.Deadline, "Transfer window opens", "Open until 31 August.") { Category = CalendarCategory.Transfers, Link = CalendarLink.Transfers };
            }
            if (d is { Month: 1, Day: 1 })
                yield return new CalendarEvent(d, CalendarKind.Deadline, "Transfer window opens", "Open until 31 January.") { Category = CalendarCategory.Transfers, Link = CalendarLink.Transfers };
            if (GameSimulator.InTransferWindow(d) && !GameSimulator.InTransferWindow(d.AddDays(1)))
                yield return new CalendarEvent(d, CalendarKind.Deadline, "Transfer deadline day", "The window shuts at the end of the day.")
                {
                    Category = CalendarCategory.Transfers, Link = CalendarLink.Transfers, Urgency = Due(w, d),
                };
            if (d is { Month: 3, Day: 15 })
            {
                string detail = club is { } mine && Academy.Grade(w, mine) is { } grade
                    ? $"New youth players join the squad from the {grade.Name} academy."
                    : "New youth players join the squad.";
                yield return new CalendarEvent(d, CalendarKind.Club, "Youth intake", detail) { Category = CalendarCategory.Youth, Link = CalendarLink.Academy };
            }
            if (d is { Month: 5, Day: 1 })
                yield return new CalendarEvent(d, CalendarKind.Deadline, "Contract renewals", "Renew anyone you want to keep before 30 June.")
                {
                    Category = CalendarCategory.Transfers, Link = CalendarLink.Squad,
                };
            if (d is { Month: 6, Day: 1 }) yield return new CalendarEvent(d, CalendarKind.Season, "End of season", "Honours, promotion and relegation.") { Link = CalendarLink.Tables };
        }
    }
}
