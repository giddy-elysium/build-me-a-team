using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Tests;

/// <summary>The project lifecycle's edges: transitions that aren't allowed, odd proposals, and the money said on cancelling.</summary>
public sealed class ProjectEdgeTests
{
    static (World World, Club Club) Rich()
    {
        var (w, _, club) = TestWorlds.WithCareer(4321);
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        club.TrainingGround = null;
        return (w, club);
    }

    static readonly ProjectTerms Proposal = new(Propose: true);

    /// <summary>A project put straight into the world's list, for states the commands don't make on their own.</summary>
    static FacilityProject Add(World w, ClubId club, StadiumWork work, ProjectStatus status, string? facility = null, int level = 0, long cost = 100_000, long paid = 0)
    {
        var p = new FacilityProject
        {
            Id = w.Projects.Count, Club = club, Stand = StandSide.West, Work = work, Facility = facility, FacilityLevel = level,
            Cost = cost, AddedSeats = 0, ClosedSeats = 0, Start = w.Date, End = w.Date.AddDays(60), Status = status, Paid = paid,
        };
        w.Projects.Add(p);
        return p;
    }

    static ClubId Other(World w, Club club) => w.Clubs.First(c => c.Id != club.Id).Id;

    [Fact(DisplayName = "Projects: cancelling is refused for an id out of range, another club's work, finished work and work that isn't going ahead")]
    public void Cancel_refusals()
    {
        var (w, club) = Rich();
        Assert.Equal("The club has no such project.", Projects.Cancel(w, club.Id, -1).Message);
        Assert.Equal("The club has no such project.", Projects.Cancel(w, club.Id, 0).Message);
        var theirs = Add(w, Other(w, club), StadiumWork.TrainingGround, ProjectStatus.InProgress);
        Assert.Equal("The club has no such project.", Projects.Cancel(w, club.Id, theirs.Id).Message);
        var done = Add(w, club.Id, StadiumWork.TrainingGround, ProjectStatus.Complete);
        Assert.Equal("That work is finished.", Projects.Cancel(w, club.Id, done.Id).Message);
        foreach (var status in new[] { ProjectStatus.Proposed, ProjectStatus.Rejected, ProjectStatus.Cancelled })
        {
            var p = Add(w, club.Id, StadiumWork.TrainingGround, status);
            var r = Projects.Cancel(w, club.Id, p.Id);
            Assert.False(r.Ok);
            Assert.Equal("That work isn't going ahead.", r.Message);
            Assert.Equal(status, p.Status);
        }
    }

    [Fact(DisplayName = "Projects: cancelling work paid in full says the money is spent; work under way with nothing paid says only that it is cancelled")]
    public void Cancel_messages()
    {
        var (w, club) = Rich();
        Assert.True(TrainingGround.Build(w, club.Id).Ok);
        var ground = w.Projects[^1];
        Assert.Equal(ground.Cost, ground.Paid);
        var r = Projects.Cancel(w, club.Id, ground.Id);
        Assert.True(r.Ok);
        Assert.EndsWith("It was paid for in full, and that money is spent.", r.Message, StringComparison.Ordinal);
        Assert.Equal((ProjectStatus.Cancelled, w.Date), (ground.Status, ground.End));

        var unpaid = Add(w, club.Id, StadiumWork.TrainingGround, ProjectStatus.InProgress);
        var free = Projects.Cancel(w, club.Id, unpaid.Id);
        Assert.True(free.Ok);
        Assert.Equal($"Cancelled {Projects.Describe(unpaid)}.", free.Message);
    }

    [Fact(DisplayName = "Projects: cancelling a facility level under way frees its campus plot and keeps the level as it was")]
    public void Cancel_facility()
    {
        var (w, club) = Rich();
        var key = club.Facilities.Select(f => f.Key).First(k => StadiumFacilities.Next(w, club.Id, k).Next is not null);
        int level = StadiumFacilities.LevelOf(club, key);
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, key, terms: new ProjectTerms(Staged: true)).Ok);
        var p = w.Projects[^1];
        Assert.True(p.Paid < p.Cost);
        var r = Projects.Cancel(w, club.Id, p.Id);
        Assert.True(r.Ok);
        Assert.Contains("still to pay won't be", r.Message, StringComparison.Ordinal);
        Assert.Equal(level, StadiumFacilities.LevelOf(club, key));
        Assert.NotNull(StadiumFacilities.Next(w, club.Id, key).Next);
    }

    [Fact(DisplayName = "Projects: only a proposal of the club's own can be submitted, withdrawn or moved")]
    public void Proposal_commands_refused()
    {
        var (w, club) = Rich();
        foreach (var id in new[] { -1, 0, 50 })
        {
            Assert.Equal("The club has no such project.", Projects.Submit(w, club.Id, id).Message);
            Assert.Equal("The club has no such project.", Projects.Withdraw(w, club.Id, id).Message);
            Assert.Equal("The club has no such project.", Projects.Replan(w, club.Id, id, w.Date).Message);
        }
        var theirs = Add(w, Other(w, club), StadiumWork.TrainingGround, ProjectStatus.Proposed);
        Assert.False(Projects.Submit(w, club.Id, theirs.Id).Ok);
        Assert.False(Projects.Withdraw(w, club.Id, theirs.Id).Ok);
        Assert.False(Projects.Replan(w, club.Id, theirs.Id, w.Date).Ok);

        Assert.True(TrainingGround.Build(w, club.Id).Ok);
        var running = w.Projects[^1];
        Assert.Equal("That work isn't a proposal.", Projects.Submit(w, club.Id, running.Id).Message);
        Assert.Equal("That work isn't a proposal.", Projects.Withdraw(w, club.Id, running.Id).Message);
        Assert.StartsWith("Only a proposal can be moved", Projects.Replan(w, club.Id, running.Id, w.Date).Message, StringComparison.Ordinal);
        Assert.Equal(ProjectStatus.InProgress, running.Status);
    }

    [Fact(DisplayName = "Projects: a proposal can't be moved into the past or more than two years ahead, and moving it keeps its length")]
    public void Replan_limits()
    {
        var (w, club) = Rich();
        Assert.True(TrainingGround.Build(w, club.Id, terms: Proposal).Ok);
        var p = w.Projects[^1];
        int days = p.End.DayNumber - p.Start.DayNumber;
        Assert.Equal("Work can't be planned to start in the past.", Projects.Replan(w, club.Id, p.Id, w.Date.AddDays(-1)).Message);
        Assert.Equal("Work can be scheduled up to two years ahead.", Projects.Replan(w, club.Id, p.Id, w.Date.AddYears(2).AddDays(1)).Message);
        var day = w.Date.AddDays(45);
        var r = Projects.Replan(w, club.Id, p.Id, day);
        Assert.True(r.Ok);
        Assert.True(char.IsUpper(r.Message[0]));
        Assert.Equal((day, days), (p.Start, p.End.DayNumber - p.Start.DayNumber));
        Assert.True(Projects.Replan(w, club.Id, p.Id, w.Date).Ok);
        Assert.Equal(w.Date, p.Start);
    }

    [Fact(DisplayName = "Projects: a proposal planned for a day now past would start today, for as long as it takes")]
    public void Planned_after_the_day()
    {
        var (w, club) = Rich();
        Assert.True(TrainingGround.Build(w, club.Id, terms: Proposal with { StartOn = w.Date.AddDays(10) }).Ok);
        var p = w.Projects[^1];
        int days = p.End.DayNumber - p.Start.DayNumber;
        Assert.Equal((p.Start, p.End), Projects.Planned(w, p));
        w.Date = w.Date.AddDays(30);
        Assert.Equal((w.Date, w.Date.AddDays(days)), Projects.Planned(w, p));
        // approved work keeps its own dates
        var running = Add(w, club.Id, StadiumWork.TrainingGround, ProjectStatus.InProgress);
        w.Date = w.Date.AddDays(5);
        Assert.Equal((running.Start, running.End), Projects.Planned(w, running));
    }

    [Fact(DisplayName = "Projects: a facility proposal is refused if it names no facility, the level is built already, or a level below is missing")]
    public void Facility_proposals_out_of_step()
    {
        var (w, club) = Rich();
        var have = club.Facilities.First(f => f.Level >= 1 && f.Level + 2 <= Catalogue.Current.Facility(f.Key).MaxLevel);
        var none = Add(w, club.Id, StadiumWork.Facility, ProjectStatus.Proposed);
        Assert.Equal("That proposal has no facility.", Projects.Submit(w, club.Id, none.Id).Message);
        var built = Add(w, club.Id, StadiumWork.Facility, ProjectStatus.Proposed, have.Key, have.Level);
        Assert.StartsWith("The club already has ", Projects.Submit(w, club.Id, built.Id).Message, StringComparison.Ordinal);
        var gap = Add(w, club.Id, StadiumWork.Facility, ProjectStatus.Proposed, have.Key, have.Level + 2);
        Assert.Equal($"Level {have.Level + 1} must be built before {Projects.Describe(gap)}.", Projects.Submit(w, club.Id, gap.Id).Message);
        var building = Add(w, club.Id, StadiumWork.Building, ProjectStatus.Proposed);
        Assert.Equal("That proposal has no building.", Projects.Submit(w, club.Id, building.Id).Message);
        Assert.All(new[] { none, built, gap, building }, p => Assert.Equal(ProjectStatus.Proposed, p.Status));
    }

    [Fact(DisplayName = "Projects: withdrawing a proposal costs nothing and ends it today; it can't be withdrawn twice")]
    public void Withdraw_once()
    {
        var (w, club) = Rich();
        long balance = club.Balance;
        Assert.True(TrainingGround.Build(w, club.Id, terms: Proposal with { StartOn = w.Date.AddDays(20) }).Ok);
        var p = w.Projects[^1];
        var r = Projects.Withdraw(w, club.Id, p.Id);
        Assert.True(r.Ok);
        Assert.EndsWith("It cost nothing.", r.Message, StringComparison.Ordinal);
        Assert.Equal((ProjectStatus.Cancelled, w.Date, balance), (p.Status, p.End, club.Balance));
        Assert.False(Projects.Withdraw(w, club.Id, p.Id).Ok);
        Assert.False(Projects.Submit(w, club.Id, p.Id).Ok);
    }

    [Fact(DisplayName = "Projects: payments follow the terms, a one-day staged job pays its deposit and the rest, and only booked work has a next payment")]
    public void Stages_and_next_payment()
    {
        var (w, club) = Rich();
        var full = Add(w, club.Id, StadiumWork.TrainingGround, ProjectStatus.InProgress, cost: 90_000);
        var single = Assert.Single(Projects.Stages(full));
        Assert.Equal((0, full.Start, 90_000L, "Paid in full"), (single.Index, single.Due, single.Amount, single.Label));
        Assert.Equal($"project:{full.Id}", Projects.Key(full, 0));
        Assert.Equal(single, Projects.NextPayment(w, full));

        var quick = Add(w, club.Id, StadiumWork.TrainingGround, ProjectStatus.InProgress, cost: 1_001);
        quick.Staged = true;
        quick.End = quick.Start;
        var stages = Projects.Stages(quick);
        Assert.Equal(["Deposit", "On completion"], stages.Select(s => s.Label));
        Assert.Equal(1_001, stages.Sum(s => s.Amount));
        Assert.Equal($"project:{quick.Id}:stage:1", Projects.Key(quick, 1));

        foreach (var status in new[] { ProjectStatus.Proposed, ProjectStatus.Complete, ProjectStatus.Cancelled, ProjectStatus.Rejected })
            Assert.Null(Projects.NextPayment(w, Add(w, club.Id, StadiumWork.TrainingGround, status)));
        Assert.NotNull(Projects.NextPayment(w, Add(w, club.Id, StadiumWork.TrainingGround, ProjectStatus.Scheduled)));
    }

    [Fact(DisplayName = "Projects: work can be scheduled up to exactly two years ahead, and a start today or earlier means today")]
    public void Schedule_bounds()
    {
        var (w, _) = Rich();
        Assert.Null(Projects.CantSchedule(w, default));
        Assert.Null(Projects.CantSchedule(w, new ProjectTerms(StartOn: w.Date.AddYears(2))));
        Assert.NotNull(Projects.CantSchedule(w, new ProjectTerms(StartOn: w.Date.AddYears(2).AddDays(1))));
        Assert.False(Projects.Later(w, default));
        Assert.False(Projects.Later(w, new ProjectTerms(StartOn: w.Date)));
        Assert.False(Projects.Later(w, new ProjectTerms(StartOn: w.Date.AddDays(-5))));
        Assert.True(Projects.Later(w, new ProjectTerms(StartOn: w.Date.AddDays(1))));
    }

    [Fact(DisplayName = "Projects: a scheduled project of a computer-run club starts on its day without a message to the player")]
    public void Scheduled_for_another_club()
    {
        var (w, club) = Rich();
        var other = w.Club(Other(w, club));
        other.Balance = 500_000_000;
        int inbox = w.Career!.Inbox.Count;
        var p = new FacilityProject
        {
            Id = w.Projects.Count, Club = other.Id, Stand = StandSide.West, Work = StadiumWork.TrainingGround,
            Cost = 50_000, AddedSeats = 0, ClosedSeats = 0, Start = w.Date, End = w.Date.AddDays(20),
        };
        Projects.Commit(w, p, new ProjectTerms(StartOn: w.Date.AddDays(2)));
        Assert.Equal(ProjectStatus.Scheduled, p.Status);
        long balance = other.Balance;
        for (int i = 0; i < 2; i++)
        {
            w.Date = w.Date.AddDays(1);
            Projects.Daily(w);
        }
        Assert.Equal(ProjectStatus.InProgress, p.Status);
        Assert.Equal(balance - 50_000, other.Balance);
        Assert.Equal(inbox, w.Career.Inbox.Count);
    }
}
