using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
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
}
