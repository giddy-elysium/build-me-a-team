using Clubhouse.App;
using Clubhouse.Core.Careers;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>The Calendar page in each of its states, and the events each system puts in it.</summary>
public sealed class CalendarPageTests
{
    static readonly CalendarCategory[] Business = [CalendarCategory.Club, CalendarCategory.Finance, CalendarCategory.Transfers];
    static readonly CalendarCategory[] Squad = [CalendarCategory.Match, CalendarCategory.Medical, CalendarCategory.Transfers, CalendarCategory.Youth];

    static InboxItem Decision(World w, int id, string title, DecisionKind kind, DateOnly expires) => new()
    {
        Id = id, Date = w.Date, Category = InboxCategory.Recruitment, Title = title, Body = "", Decision = kind, Expires = expires,
    };

    [Fact(DisplayName = "Calendar page: before the first refresh, and out of work, it shows nothing it can't")]
    public async Task Before_and_unemployed()
    {
        var calendar = new CalendarViewModel();
        calendar.SelectedSubTab = CalendarViewModel.Week;   // no world yet: nothing to build
        calendar.TodayCommand.Execute(null);
        calendar.OpenSelectedCommand.Execute(null);
        await calendar.ContinueToSelectedCommand.ExecuteAsync(null);
        Assert.Empty(calendar.Days);
        Assert.False(calendar.HasSelection || calendar.CanOpen || calendar.CanContinueTo);
        Assert.Equal(("", "", "#00000000", "", ""), (calendar.SelectedTitle, calendar.SelectedDetail, calendar.SelectedColour, calendar.SelectedWhen, calendar.ContinueToText));
        Assert.Empty(calendar.Lapsing);
        Assert.Equal("", calendar.LapsingText);

        var (w, _) = TestWorlds.New();
        calendar.Refresh(w);
        Assert.Equal(7, calendar.Days.Count);
        // no club: only the season's fixed dates
        Assert.All(calendar.Days.SelectMany(d => d.Events), e => Assert.Contains(e.Event.Category, new[] { CalendarCategory.Season, CalendarCategory.Transfers, CalendarCategory.Youth }));
        calendar.SelectedSubTab = CalendarViewModel.Timeline;
        Assert.Same(ProjectTimeline.None, calendar.Gantt);
        Assert.True(calendar.IsTimeline);
        Assert.False(calendar.CanMove);
        Assert.Equal("Building work, approved and proposed", calendar.PeriodTitle);

        // without a shell an event can be picked but not opened or continued to
        calendar.SelectedSubTab = CalendarViewModel.Season;
        var e = calendar.Months.SelectMany(m => m.Events).First(i => i.Event.Date > w.Date);
        e.Select.Execute(null);
        Assert.True(calendar.HasSelection);
        Assert.False(calendar.CanOpen || calendar.CanContinueTo);
        calendar.OpenSelectedCommand.Execute(null);
        await calendar.ContinueToSelectedCommand.ExecuteAsync(null);
        Assert.Equal(new DateOnly(2026, 7, 1), w.Date);
    }

    [Fact(DisplayName = "Calendar page: Previous and Next move a month, a week, a day or a season; the agenda and timeline don't move")]
    public void Moving()
    {
        var (w, _, _) = TestWorlds.WithCareer();
        var calendar = new CalendarViewModel();
        calendar.Refresh(w);
        var start = calendar.Anchor;
        Assert.True(calendar.IsMonth && calendar.CanMove);
        calendar.PreviousCommand.Execute(null);
        Assert.Equal(start.AddMonths(-1), calendar.Anchor);

        calendar.TodayCommand.Execute(null);
        calendar.SelectedSubTab = CalendarViewModel.Week;
        Assert.True(calendar.IsWeek);
        calendar.NextCommand.Execute(null);
        Assert.Equal(start.AddDays(7), calendar.Anchor);
        Assert.StartsWith("Week of ", calendar.PeriodTitle, StringComparison.Ordinal);
        Assert.DoesNotContain(calendar.Days, d => d.IsToday);

        calendar.SelectedSubTab = CalendarViewModel.Day;
        Assert.True(calendar.IsDay);
        calendar.PreviousCommand.Execute(null);
        Assert.Equal(start.AddDays(6), Assert.Single(calendar.Days).Date);
        Assert.Equal(start.AddDays(6).ToString("dddd d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture), calendar.PeriodTitle);

        // the day view shows another day when asked, without leaving it
        calendar.ShowDay(start.AddDays(2));
        Assert.Equal(start.AddDays(2), Assert.Single(calendar.Days).Date);

        calendar.SelectedSubTab = CalendarViewModel.Season;
        Assert.True(calendar.IsSeason);
        Assert.Equal("Season 2026/27", calendar.PeriodTitle);
        calendar.NextCommand.Execute(null);
        Assert.Equal("Season 2027/28", calendar.PeriodTitle);
        Assert.Equal("July 2027", calendar.Months[0].Title);

        calendar.SelectedSubTab = CalendarViewModel.Agenda;
        Assert.True(calendar.IsAgenda);
        Assert.False(calendar.CanMove);
        var anchor = calendar.Anchor;
        calendar.NextCommand.Execute(null);
        Assert.Equal(anchor, calendar.Anchor);
        Assert.Equal("From today to the end of the season", calendar.PeriodTitle);
        Assert.Equal("This week", calendar.Weeks[0].Title);
        Assert.Contains(calendar.Weeks, x => x.Title.StartsWith("Week of ", StringComparison.Ordinal));

        calendar.SelectedSubTab = CalendarViewModel.Timeline;
        calendar.NextCommand.Execute(null);
        Assert.Equal(anchor, calendar.Anchor);

        // a later refresh keeps the day the view is on
        calendar.Refresh(w);
        Assert.Equal(anchor, calendar.Anchor);
    }

    [Theory(DisplayName = "Calendar page: each preset shows its own kinds of event")]
    [InlineData("Matches only")]
    [InlineData("Club business")]
    [InlineData("Grounds")]
    [InlineData("Squad")]
    [InlineData("Everything")]
    public void Presets(string preset)
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.GroundIssues.Add(new GroundIssue { Rule = Clubhouse.Core.Infrastructure.Catalogue.Current.GroundRules[0].Key, Since = w.Date, Deadline = w.Date.AddDays(20) });
        var calendar = new CalendarViewModel();
        Assert.Equal(CalendarViewModel.PresetNames, calendar.Presets);
        calendar.Refresh(w);
        calendar.Preset = "Grounds";
        calendar.Preset = preset;
        calendar.SelectedSubTab = CalendarViewModel.Agenda;
        HashSet<CalendarCategory>? only = preset switch
        {
            "Matches only" => [CalendarCategory.Match],
            "Club business" => [.. Business],
            "Grounds" => [CalendarCategory.Infrastructure],
            "Squad" => [.. Squad],
            _ => null,
        };
        Assert.All(calendar.Filters, f => Assert.Equal(only is null || only.Contains(f.Category), f.On));
        var shown = calendar.Weeks.SelectMany(x => x.Events).Select(e => e.Event.Category).ToHashSet();
        Assert.NotEmpty(shown);
        if (only is not null) Assert.Subset(only, shown);
    }

    [Fact(DisplayName = "Calendar page: a busy day shows three events and \"+N more\", and opening it shows them all")]
    public void Busy_day()
    {
        var (w, _, _) = TestWorlds.WithCareer();
        var day = w.Date.AddDays(10);
        for (int i = 0; i < 5; i++) w.Career!.Inbox.Add(Decision(w, 9100 + i, $"Question {i}", DecisionKind.JobOffer, day));
        var calendar = new CalendarViewModel();
        calendar.Refresh(w);
        var cell = calendar.Days.Single(d => d.Date == day);
        Assert.Equal(CalendarViewModel.PerCell, cell.Events.Count);
        Assert.True(cell.HasMore);
        Assert.Equal($"+{cell.More} more", cell.MoreText);
        Assert.False(cell.IsEmpty);
        Assert.Equal(day.Day.ToString(System.Globalization.CultureInfo.InvariantCulture), cell.Number);
        Assert.Contains(calendar.Days, d => d.IsEmpty && !d.HasMore);
        var item = cell.Events[0];
        Assert.Equal(("Club and board", CalendarEvents.ColourFor(CalendarCategory.Club), true), (item.CategoryText, item.Colour, item.Event.Stops));
        Assert.Equal(Format.ShortDate(day), item.DateText);

        cell.ShowDay.Execute(null);
        Assert.Equal(CalendarViewModel.Day, calendar.SelectedSubTab);
        Assert.Equal(5, Assert.Single(calendar.Days).Events.Count(e => e.Event.Kind == CalendarKind.NeedsYou));
        Assert.Equal(day.ToString("ddd d MMM", System.Globalization.CultureInfo.InvariantCulture), calendar.Days[0].Heading);

        // the day's decisions, picked: the panel names them and says what Continue would do
        var pick = calendar.Days[0].Events.First(e => e.Event.Kind == CalendarKind.NeedsYou);
        pick.Select.Execute(null);
        Assert.Equal("Open the decision", calendar.OpenText);
        Assert.False(calendar.CanOpen);   // no shell
        Assert.Equal(pick.Title, calendar.SelectedTitle);
        Assert.Equal("The decision lapses after this day.", calendar.SelectedDetail);
        Assert.StartsWith("Club and board · ", calendar.SelectedWhen, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Calendar page: Continue to a day warns of one decision or several that lapse first, then goes there")]
    public async Task Continue_to_a_day()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using (shell)
        {
            var w = shell.World;
            var calendar = shell.Calendar;
            shell.Navigate(calendar);
            calendar.SelectedSubTab = CalendarViewModel.Season;
            var later = calendar.Months.SelectMany(m => m.Events).First(e => e.Event.Date > w.Date.AddDays(4));

            w.Career!.Inbox.Add(Decision(w, 9201, "Renew a defender", DecisionKind.RenewContract, w.Date.AddDays(3)));
            later.Select.Execute(null);
            Assert.True(calendar.CanContinueTo);
            Assert.Equal("1 decision needs an answer first. Continue will stop on its last day:", calendar.LapsingText);

            w.Career!.Inbox.Add(Decision(w, 9202, "Pick the team", DecisionKind.PickTeam, w.Date.AddDays(4)));
            calendar.SelectedEvent = null;
            later.Select.Execute(null);
            Assert.Equal(2, calendar.Lapsing.Count);
            Assert.Equal("2 decisions need answers first. Continue will stop on the last day of each:", calendar.LapsingText);

            // with no decisions in the way, Continue goes as far as the day
            w.Career!.Inbox.RemoveAll(i => i.Id is 9201 or 9202);
            var start = w.Date;
            var near = new CalendarEvent(start.AddDays(2), CalendarKind.Club, "Soon") { Category = CalendarCategory.Club, Link = CalendarLink.Board };
            calendar.SelectedEvent = near;
            Assert.Equal("Open Board", calendar.OpenText);
            Assert.False(calendar.HasLapsing);
            await calendar.ContinueToSelectedCommand.ExecuteAsync(null);
            Assert.InRange(shell.World.Date, start.AddDays(1), start.AddDays(2));

            // a picked decision opens the inbox on it
            var decision = w.Career.PendingDecisions.FirstOrDefault();
            if (decision is not null)
            {
                calendar.SelectedEvent = new CalendarEvent(w.Date, CalendarKind.NeedsYou, "Decide") { Link = CalendarLink.Inbox, LinkId = decision.Id };
                Assert.True(calendar.CanOpen);
                calendar.OpenSelectedCommand.Execute(null);
                Assert.Same(shell.Inbox, shell.SelectedPage);
            }
        }
    }

    [Fact(DisplayName = "Calendar events: each kind and category reads, colours and links its own way")]
    public void Event_words()
    {
        var day = new DateOnly(2026, 8, 3);
        var chips = new Dictionary<CalendarKind, string>
        {
            [CalendarKind.Match] = "good", [CalendarKind.NeedsYou] = "warn", [CalendarKind.Deadline] = "info", [CalendarKind.Club] = "neutral", [CalendarKind.Season] = "neutral",
        };
        var words = new Dictionary<CalendarKind, string>
        {
            [CalendarKind.Match] = "Match", [CalendarKind.NeedsYou] = "Needs you", [CalendarKind.Deadline] = "Deadline", [CalendarKind.Club] = "Club", [CalendarKind.Season] = "Season",
        };
        foreach (var kind in Enum.GetValues<CalendarKind>())
        {
            var e = new CalendarEvent(day, kind, "x");
            Assert.Equal((chips[kind], words[kind], "Mon"), (e.Chip, e.KindText, e.DayText));
        }
        var names = Enum.GetValues<CalendarCategory>().Select(CalendarEvents.CategoryName).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.Equal("Season", CalendarEvents.CategoryName(CalendarCategory.Season));
        Assert.Null(new CalendarEvent(day, CalendarKind.Season, "x").LinkPage);

        Assert.Equal(CalendarLink.Facilities, CalendarEvents.FacilityPage(null));
        Assert.Equal(CalendarLink.Facilities, CalendarEvents.FacilityPage("no-such-facility"));
    }

    [Fact(DisplayName = "Calendar events: each kind of building work is named on the day it finishes")]
    public void Project_titles()
    {
        static FacilityProject Project(StadiumWork work, string? facility = null) => new()
        {
            Id = 3, Club = new ClubId(0), Stand = StandSide.North, Work = work, Facility = facility, FacilityLevel = facility is null ? 0 : 1,
            Cost = 1, AddedSeats = 1500, ClosedSeats = 0, Start = new DateOnly(2026, 7, 1), End = new DateOnly(2026, 9, 1),
            Status = ProjectStatus.InProgress,
        };
        Assert.Equal(("Second tier of the North Stand finishes", "1,500 new seats."), Words(Project(StadiumWork.Tier)));
        Assert.Equal(("North Stand finishes", "1,500 new seats."), Words(Project(StadiumWork.Corner)));
        Assert.Equal("New floodlights finish", Words(Project(StadiumWork.Floodlights)).Title);
        Assert.Equal("Video screen at the North Stand finishes", Words(Project(StadiumWork.Screen)).Title);
        Assert.Equal("New exterior finishes", Words(Project(StadiumWork.Exterior)).Title);
        Assert.Equal(("North Stand expansion finishes", "1,500 new seats."), Words(Project(StadiumWork.Expand)));
        Assert.Equal("Training ground finishes", Words(Project(StadiumWork.TrainingGround)).Title);
        Assert.Equal("Facility work finishes", Words(Project(StadiumWork.Facility, "gym")).Title);
        Assert.Equal("Building on the estate finishes", Words(Project(StadiumWork.Building, "hotel")).Title);

        static (string Title, string? Detail) Words(FacilityProject p) => (CalendarEvents.ProjectEnds(p).Title, CalendarEvents.ProjectEnds(p).Detail);
    }

    [Fact(DisplayName = "Calendar events: planned work starts, stage payments fall due, and contracts and loans end")]
    public void Club_dates()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        club.Stands[(int)StandSide.East].Roof = false;
        var terms = new ProjectTerms(StartOn: new DateOnly(w.Date.Year, w.Date.Month, 1).AddMonths(1), Staged: true);
        var built = Stadium.Build(w, club.Id, StandSide.East, StadiumWork.Roof, terms);
        Assert.True(built.Ok, built.Message);
        var until = w.Date.AddYears(1);
        var events = CalendarEvents.Between(w, w.Date, until);
        var starts = Assert.Single(events, e => e.Title == "Building work starts");
        Assert.Equal(terms.StartOn, starts.Date);
        Assert.Contains(events, e => e.Title.StartsWith("Stage payment: £", StringComparison.Ordinal) && e.Category == CalendarCategory.Finance);

        // several players' contracts on one day, and several staff
        var squad = w.Squad(club.Id).Select(p => w.ActiveContract(p.Id)!).Where(c => c.Club == club.Id).Take(7).ToList();
        var end = w.Date.AddDays(40);
        foreach (var c in squad) c.End = end;
        var staff = w.Contracts.Where(c => c.Club == club.Id && c.Kind == ContractKind.Staff && c.Status == ContractStatus.Active).Take(2).ToList();
        foreach (var c in staff) c.End = end;
        events = CalendarEvents.Between(w, end, end);
        var players = Assert.Single(events, e => e.Title == $"{squad.Count} players' contracts end");
        Assert.EndsWith($" and {squad.Count - 5} more.", players.Detail, StringComparison.Ordinal);
        Assert.Equal((CalendarLink.Squad, CalendarUrgency.Normal), (players.Link, players.Urgency));
        if (staff.Count == 2)
        {
            var two = Assert.Single(events, e => e.Title == "2 staff contracts end");
            Assert.Equal(CalendarLink.Staff, two.Link);
            Assert.EndsWith(".", two.Detail, StringComparison.Ordinal);
        }
        if (staff.Count > 0)
        {
            staff[0].End = end.AddDays(1);
            var one = Assert.Single(CalendarEvents.Between(w, end.AddDays(1), end.AddDays(1)), e => e.Link == CalendarLink.Staff);
            Assert.Equal("Renew it before then, or find a replacement.", one.Detail);
        }

        // loans: one of ours out, one of theirs in
        var other = w.Clubs.First(c => c.Id != club.Id);
        var mine = w.Squad(club.Id)[0];
        var theirs = w.Squad(other.Id)[0];
        w.Loans.Add(new Loan { Id = 900, Player = mine.Id, Parent = club.Id, Borrower = other.Id, Start = w.Date, End = w.Date.AddDays(30), WageShare = 1 });
        w.Loans.Add(new Loan { Id = 901, Player = theirs.Id, Parent = other.Id, Borrower = club.Id, Start = w.Date, End = w.Date.AddDays(30), WageShare = 1 });
        w.Loans.Add(new Loan { Id = 902, Player = theirs.Id, Parent = other.Id, Borrower = club.Id, Start = w.Date, End = w.Date.AddDays(30), WageShare = 1, Active = false });
        var loans = CalendarEvents.Between(w, w.Date.AddDays(30), w.Date.AddDays(30)).Where(e => e.Link == CalendarLink.Loans).ToList();
        Assert.Equal(2, loans.Count);
        Assert.Contains(loans, e => e.Title == $"{mine.Name} returns from loan" && e.Detail == $"Back from {other.Name}.");
        Assert.Contains(loans, e => e.Title == $"{theirs.Name}'s loan ends" && e.Detail == $"Goes back to {other.Name}.");
    }

    [Fact(DisplayName = "Calendar events: decisions take their category, urgency grows as the day nears, and delegated upkeep is said")]
    public void Decisions_and_upkeep()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        w.Career!.Inbox.Add(Decision(w, 9301, "Pick", DecisionKind.PickTeam, w.Date.AddDays(15)));
        w.Career!.Inbox.Add(Decision(w, 9302, "Job", DecisionKind.JobOffer, w.Date.AddDays(40)));
        w.Career!.Inbox.Add(new InboxItem { Id = 9303, Date = w.Date, Category = InboxCategory.Recruitment, Title = "Note", Body = "", Decision = DecisionKind.JobOffer });
        var events = CalendarEvents.Between(w, w.Date, w.Date.AddDays(60)).Where(e => e.Kind == CalendarKind.NeedsYou).ToList();
        var pick = Assert.Single(events, e => e.LinkId == 9301);
        Assert.Equal((CalendarCategory.Match, CalendarUrgency.Soon), (pick.Category, pick.Urgency));
        var job = Assert.Single(events, e => e.LinkId == 9302);
        Assert.Equal((CalendarCategory.Club, CalendarUrgency.Normal), (job.Category, job.Urgency));
        Assert.DoesNotContain(events, e => e.LinkId == 9303);

        w.Projects.RemoveAll(p => p.Club == club.Id);
        var gym = club.Facilities.Single(f => f.Key == "gym");
        var def = Clubhouse.Core.Infrastructure.Catalogue.Current.Facility("gym");
        gym.Condition = FacilityMaintenance.WornOut + FacilityMaintenance.MonthlyWear(def, gym.Level, club.Maintenance) * 1.5;
        club.MaintenanceDelegated = true;
        var wears = Assert.Single(CalendarEvents.Between(w, w.Date, w.Date.AddMonths(6)), e => e.Title == $"{def.Name} wears out");
        Assert.StartsWith("Expected at today's level of care. The operations team", wears.Detail, StringComparison.Ordinal);

        // the top bar's week: today first, each day with its most important event or none
        var week = CalendarEvents.Week(w);
        Assert.Equal(7, week.Count);
    }
}
