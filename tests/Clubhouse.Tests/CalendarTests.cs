using Clubhouse.App;
using Clubhouse.Core.Careers;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Grounds 2.0 slice G11a: Calendar 2.0's event model, its providers and its links.</summary>
public sealed class CalendarTests
{
    [Fact(DisplayName = "G11a Every event has a category and, apart from season dates, a link to the screen that deals with it")]
    public void Categories_and_links()
    {
        var (w, _, _) = TestWorlds.WithCareer();
        var events = CalendarEvents.Between(w, w.Date, new DateOnly(w.SeasonYear + 1, 6, 30));
        Assert.Contains(events, e => e.Category == CalendarCategory.Match && e.Link is CalendarLink.Fixtures or CalendarLink.MatchCentre && e.LinkId is not null);
        Assert.Contains(events, e => e is { Title: "Transfer deadline day", Category: CalendarCategory.Transfers, Link: CalendarLink.Transfers });
        Assert.Contains(events, e => e is { Title: "Youth intake", Category: CalendarCategory.Youth, Link: CalendarLink.Academy });
        Assert.Contains(events, e => e is { Title: "Monthly accounts", Category: CalendarCategory.Finance, Link: CalendarLink.Finances } && e.Date.Day == 1);
        Assert.Contains(events, e => e is { Title: "Board's monthly update", Category: CalendarCategory.Club, Link: CalendarLink.Board } && e.Date.Day == 1);
        Assert.All(events, e => Assert.True(e.Link != CalendarLink.None || e.Category == CalendarCategory.Season, e.Title));
        Assert.All(events.Where(e => e.Category == CalendarCategory.Match), e => Assert.True(e.Stops));
        foreach (var link in Enum.GetValues<CalendarLink>().Where(l => l != CalendarLink.None))
            Assert.NotNull(CalendarEvents.PageFor(link));
    }

    [Fact(DisplayName = "G11a Contracts, injuries and loans at the player's club come from the players' own dates")]
    public void Squad_dates()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        var squad = w.Squad(club.Id);
        var leaving = squad.First(p => w.ActiveContract(p.Id)?.Club == club.Id);
        var contract = w.ActiveContract(leaving.Id)!;
        contract.End = w.Date.AddDays(10);
        var hurt = squad.First(p => p != leaving);
        hurt.InjuredUntil = w.Date.AddDays(4);

        var events = CalendarEvents.Between(w, w.Date, w.Date.AddDays(12));
        var ends = Assert.Single(events, e => e.Title == $"{leaving.Name}'s contract ends");
        Assert.Equal(w.Date.AddDays(10), ends.Date);
        Assert.Equal((CalendarCategory.Transfers, CalendarLink.Squad, CalendarUrgency.Soon), (ends.Category, ends.Link, ends.Urgency));
        var back = Assert.Single(events, e => e.Title == $"{hurt.Name} fit again");
        Assert.Equal((w.Date.AddDays(4), CalendarCategory.Medical, hurt.Id.Value), (back.Date, back.Category, back.LinkId));
    }

    [Fact(DisplayName = "G11a A pending decision lapses on its day: it stops Continue and links to its inbox item")]
    public void Decisions_link_to_the_inbox()
    {
        var (w, _, _) = TestWorlds.WithCareer();
        var item = new InboxItem
        {
            Id = 9001, Date = w.Date, Category = InboxCategory.Recruitment, Title = "Sign a striker", Body = "",
            Decision = DecisionKind.SignPlayer, Expires = w.Date.AddDays(3),
        };
        w.Career!.Inbox.Add(item);
        var e = Assert.Single(CalendarEvents.Between(w, w.Date, w.Date.AddDays(5)), e => e.Kind == CalendarKind.NeedsYou);
        Assert.Equal(("Decide: Sign a striker", CalendarLink.Inbox, 9001), (e.Title, e.Link, e.LinkId));
        Assert.True(e.Stops);
        Assert.Equal(CalendarUrgency.Urgent, e.Urgency);
        Assert.Equal(CalendarCategory.Transfers, e.Category);
    }

    [Fact(DisplayName = "G11a A ground rule the ground fails shows on its deadline, stops Continue and opens Ground rules")]
    public void Ground_rule_deadlines()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        var rule = Catalogue.Current.GroundRules[0];
        club.GroundIssues.Add(new GroundIssue { Rule = rule.Key, Since = w.Date, Deadline = w.Date.AddDays(30) });
        var e = Assert.Single(CalendarEvents.Between(w, w.Date, w.Date.AddDays(40)), e => e.Link == CalendarLink.GroundRules);
        Assert.Equal($"Ground rule deadline: {GroundRules.Title(rule)}", e.Title);
        Assert.Equal((w.Date.AddDays(30), CalendarCategory.Infrastructure, true), (e.Date, e.Category, e.Stops));

        club.GroundIssues[^1].Enforced = true;
        Assert.DoesNotContain(CalendarEvents.Between(w, w.Date, w.Date.AddDays(40)), e => e.Link == CalendarLink.GroundRules);
    }

    [Fact(DisplayName = "G11a A facility about to wear out shows on the first of the month it drops below worn out, on its own page")]
    public void Maintenance_forecast()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        w.Projects.RemoveAll(p => p.Club == club.Id);
        var gym = club.Facilities.Single(f => f.Key == "gym");
        var def = Catalogue.Current.Facility("gym");
        double wear = FacilityMaintenance.MonthlyWear(def, gym.Level, club.Maintenance);
        gym.Condition = FacilityMaintenance.WornOut + wear * 1.5;   // two months' wear

        var first = new DateOnly(w.Date.Year, w.Date.Month, 1).AddMonths(2);
        var e = Assert.Single(CalendarEvents.Between(w, w.Date, w.Date.AddMonths(6)), e => e.Title == $"{def.Name} wears out");
        Assert.Equal(first, e.Date);
        Assert.Equal((CalendarCategory.Infrastructure, CalendarLink.Training), (e.Category, e.Link));

        gym.Condition = FacilityMaintenance.WornOut - 0.01;   // already worn out: a state, not a date
        Assert.DoesNotContain(CalendarEvents.Between(w, w.Date, w.Date.AddMonths(6)), e => e.Title == $"{def.Name} wears out");
    }

    [Fact(DisplayName = "G11a Building work links to its own page: a stand to Stadium, the gym to the training centre, a building to Estate")]
    public void Project_links()
    {
        static FacilityProject Project(StadiumWork work, string? facility = null) => new()
        {
            Id = 7, Club = new ClubId(0), Stand = StandSide.West, Work = work, Facility = facility, FacilityLevel = facility is null ? 0 : 1,
            Cost = 1, AddedSeats = 0, ClosedSeats = 0, Start = new DateOnly(2026, 7, 1), End = new DateOnly(2026, 9, 1),
            Status = ProjectStatus.InProgress,
        };
        Assert.Equal(CalendarLink.Stadium, CalendarEvents.ProjectEnds(Project(StadiumWork.Roof)).Link);
        Assert.Equal(CalendarLink.Training, CalendarEvents.ProjectEnds(Project(StadiumWork.Facility, "gym")).Link);
        Assert.Equal(CalendarLink.Academy, CalendarEvents.ProjectEnds(Project(StadiumWork.Facility, "boarding")).Link);
        Assert.Equal(CalendarLink.Facilities, CalendarEvents.ProjectEnds(Project(StadiumWork.Facility, "catering")).Link);
        Assert.Equal(CalendarLink.Estate, CalendarEvents.ProjectEnds(Project(StadiumWork.Building, "hotel")).Link);
        Assert.Equal(CalendarLink.Training, CalendarEvents.ProjectEnds(Project(StadiumWork.TrainingGround)).Link);
        Assert.Equal(7, CalendarEvents.ProjectEnds(Project(StadiumWork.Roof)).LinkId);
    }

    [Fact(DisplayName = "G11a (AC-135) Opening an event shows the page its link names; a decision opens the inbox on its item")]
    public async Task Opening_an_event()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using (shell)
        {
            foreach (var link in Enum.GetValues<CalendarLink>().Where(l => l is not CalendarLink.None and not CalendarLink.Inbox))
            {
                shell.OpenEvent(new CalendarEvent(shell.World.Date, CalendarKind.Club, "Test") { Link = link });
                Assert.Equal(CalendarEvents.PageFor(link), shell.SelectedNav.Title);
            }
            var decision = shell.World.Career!.PendingDecisions.FirstOrDefault();
            if (decision is not null)
            {
                shell.OpenEvent(new CalendarEvent(shell.World.Date, CalendarKind.NeedsYou, "Decide") { Link = CalendarLink.Inbox, LinkId = decision.Id });
                Assert.Same(shell.Inbox, shell.SelectedPage);
                Assert.Equal(decision.Id, shell.Inbox.SelectedItem!.Id);
            }
        }
    }

    [Fact(DisplayName = "G11b The month view is the default: whole weeks from Monday, today marked, at most three events a day")]
    public void Month_view()
    {
        var (w, _, _) = TestWorlds.WithCareer();
        var calendar = new CalendarViewModel();
        calendar.Refresh(w);
        Assert.Equal(CalendarViewModel.Month, calendar.SelectedSubTab);
        Assert.Equal(0, calendar.Days.Count % 7);
        Assert.Equal(DayOfWeek.Monday, calendar.Days[0].Date.DayOfWeek);
        Assert.Contains(calendar.Days, d => d.Date == new DateOnly(w.Date.Year, w.Date.Month, 1) && d.InPeriod);
        Assert.Single(calendar.Days, d => d.IsToday);
        Assert.All(calendar.Days, d => Assert.InRange(d.Events.Count, 0, CalendarViewModel.PerCell));
        Assert.Equal(w.Date.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture), calendar.PeriodTitle);

        calendar.NextCommand.Execute(null);
        Assert.Equal(w.Date.AddMonths(1).Month, calendar.Anchor.Month);
        calendar.TodayCommand.Execute(null);
        Assert.Equal(w.Date, calendar.Anchor);
    }

    [Fact(DisplayName = "G11b Week, day and season views: seven days, one day, twelve months from July")]
    public void Other_views()
    {
        var (w, _, _) = TestWorlds.WithCareer();
        var calendar = new CalendarViewModel();
        calendar.Refresh(w);
        calendar.SelectedSubTab = CalendarViewModel.Week;
        Assert.Equal(7, calendar.Days.Count);
        calendar.SelectedSubTab = CalendarViewModel.Day;
        Assert.Equal(w.Date, Assert.Single(calendar.Days).Date);
        calendar.SelectedSubTab = CalendarViewModel.Season;
        Assert.Equal(12, calendar.Months.Count);
        Assert.StartsWith("July", calendar.Months[0].Title, StringComparison.Ordinal);
        Assert.Contains(calendar.Months, m => m.Summary.EndsWith("matches", StringComparison.Ordinal));

        // "+N more" opens that day
        calendar.SelectedSubTab = CalendarViewModel.Month;
        var day = calendar.Days[10];
        day.ShowDay.Execute(null);
        Assert.Equal((CalendarViewModel.Day, day.Date), (calendar.SelectedSubTab, calendar.Anchor));
    }

    [Fact(DisplayName = "G11b Filters and presets: Matches only shows matches alone, and a picked event leaves the panel when it is hidden")]
    public void Filters_and_presets()
    {
        var (w, _, _) = TestWorlds.WithCareer();
        var calendar = new CalendarViewModel();
        calendar.Refresh(w);
        calendar.SelectedSubTab = CalendarViewModel.Season;
        var deadline = calendar.Months.SelectMany(m => m.Events).First(e => e.Title == "Transfer deadline day");
        deadline.Select.Execute(null);
        Assert.Equal("Transfer deadline day", calendar.SelectedEvent!.Title);

        calendar.Preset = "Matches only";
        Assert.All(calendar.Filters, f => Assert.Equal(f.Category == CalendarCategory.Match, f.On));
        calendar.SelectedSubTab = CalendarViewModel.Agenda;
        Assert.All(calendar.Weeks.SelectMany(x => x.Events), e => Assert.Equal(CalendarCategory.Match, e.Event.Category));
        Assert.Null(calendar.SelectedEvent);

        calendar.Filters.Single(f => f.Category == CalendarCategory.Transfers).On = true;
        Assert.Contains(calendar.Weeks.SelectMany(x => x.Events), e => e.Event.Category == CalendarCategory.Transfers);
        calendar.Preset = "Everything";
        Assert.All(calendar.Filters, f => Assert.True(f.On));
    }

    [Fact(DisplayName = "G11b Every category has its own colour, and no two are the same")]
    public void Colours()
    {
        var colours = Enum.GetValues<CalendarCategory>().Select(CalendarEvents.ColourFor).ToList();
        Assert.Equal(colours.Count, colours.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact(DisplayName = "G11b (AC-135) Picking an event and opening it from the panel shows its screen")]
    public async Task Open_from_the_panel()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using (shell)
        {
            shell.Navigate(shell.Calendar);
            shell.Calendar.SelectedSubTab = CalendarViewModel.Season;
            var item = shell.Calendar.Months.SelectMany(m => m.Events).First(e => e.Event.Link == CalendarLink.Transfers);
            item.Select.Execute(null);
            Assert.True(shell.Calendar.CanOpen);
            Assert.Equal("Open Transfers", shell.Calendar.OpenText);
            shell.Calendar.OpenSelectedCommand.Execute(null);
            Assert.Same(shell.Transfers, shell.SelectedPage);
        }
    }

    [Fact(DisplayName = "G11c AC-134 Continuing to the 20th with a decision expiring on the 12th stops before it lapses and names it")]
    public void Continue_to_a_date()
    {
        var (w, sim, _) = TestWorlds.WithCareer();
        var start = w.Date;
        var item = new InboxItem
        {
            Id = 9002, Date = w.Date, Category = InboxCategory.Recruitment, Title = "Sign a striker", Body = "",
            Decision = DecisionKind.SignPlayer, Expires = start.AddDays(12),
        };
        w.Career!.Inbox.Add(item);
        var target = start.AddDays(20);
        Assert.Contains(item, CareerCommands.LapsingBefore(w, target));

        ContinueResult? named = null;
        for (int guard = 0; guard < 20 && w.Date < target && named is null; guard++)
        {
            var r = CareerCommands.Continue(sim, until: target);
            Assert.True(w.Date <= target);
            if (r.StoppedOn.Contains(item)) named = r;
            else Assert.True(item.NeedsAction, "The decision lapsed without Continue stopping for it.");
        }
        Assert.NotNull(named);
        Assert.True(named!.LastDay);
        Assert.Contains("Last day to decide: Sign a striker", named.Reason);
        Assert.True(w.Date <= start.AddDays(12));
        Assert.True(item.NeedsAction);
    }

    [Fact(DisplayName = "G11c Continue to a date goes no further than the date, and refuses a date that is not in the future")]
    public void Continue_until()
    {
        var (w, sim, _) = TestWorlds.WithCareer();
        var target = w.Date.AddDays(4);
        var r = CareerCommands.Continue(sim, until: target);
        Assert.True(w.Date <= target);
        Assert.True(r.DaysAdvanced <= 4);
        if (r.StoppedOn.Count == 0) Assert.Equal((target, "Reached " + target.ToString("d MMMM", System.Globalization.CultureInfo.InvariantCulture) + "."), (w.Date, r.Reason));

        var session = new GameSession(w);
        Assert.False(session.Execute(new ContinueCommand(Until: w.Date)).Ok);
    }

    [Fact(DisplayName = "G11c The panel offers Continue to a day still to come, and warns of decisions that would lapse first")]
    public async Task Continue_from_the_panel()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using (shell)
        {
            var w = shell.World;
            w.Career!.Inbox.Add(new InboxItem
            {
                Id = 9003, Date = w.Date, Category = InboxCategory.Recruitment, Title = "Sign a winger", Body = "",
                Decision = DecisionKind.SignPlayer, Expires = w.Date.AddDays(5),
            });
            shell.Navigate(shell.Calendar);
            shell.Calendar.SelectedSubTab = CalendarViewModel.Season;
            var later = shell.Calendar.Months.SelectMany(m => m.Events).First(e => e.Event.Date > w.Date.AddDays(5));
            later.Select.Execute(null);
            Assert.True(shell.Calendar.CanContinueTo);
            Assert.StartsWith("Continue to ", shell.Calendar.ContinueToText);
            Assert.True(shell.Calendar.HasLapsing);
            Assert.Contains(shell.Calendar.Lapsing, s => s.StartsWith("Sign a winger (last day "));

            var start = w.Date;
            await shell.ContinueTo(start.AddDays(3));
            Assert.InRange(shell.World.Date, start.AddDays(1), start.AddDays(3));

            var past = shell.Calendar.Months.SelectMany(m => m.Events).FirstOrDefault(e => e.Event.Date <= shell.World.Date);
            if (past is not null)
            {
                past.Select.Execute(null);
                Assert.False(shell.Calendar.CanContinueTo);
            }
        }
    }
}
