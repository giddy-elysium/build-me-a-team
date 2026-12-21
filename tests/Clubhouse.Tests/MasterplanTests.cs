using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Grounds 2.0 slice G9: proposals, the masterplan and the project timeline.</summary>
public sealed class MasterplanTests
{
    /// <summary>A career club with money and a happy board, so the board approves what it is asked.</summary>
    static (World World, Club Club) Rich()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        club.TrainingGround = null;
        return (w, club);
    }

    static Stand OpenStand(Club club) => club.Stands.Where(s => !s.IsCorner && s.IsBuilt && s.Status == StandStatus.Open && s.Tiers == 1).MaxBy(s => s.Capacity)!;
    static readonly ProjectTerms Proposal = new(Propose: true);

    [Fact(DisplayName = "G9 A proposal costs nothing, asks no board, closes nothing, and can be made while other ground work is under way")]
    public void Proposals_cost_nothing()
    {
        var (w, club) = Rich();
        var stand = OpenStand(club);
        var other = club.Stands.First(s => !s.IsCorner && s.IsBuilt && s.Side != stand.Side);
        Assert.True(Stadium.Expand(w, club.Id, other.Side, 1_000).Ok);   // ground work under way
        long balance = club.Balance;
        int finance = w.Finance.Count;
        var r = Stadium.Expand(w, club.Id, stand.Side, 2_000, terms: Proposal);
        Assert.True(r.Ok, r.Message);
        Assert.StartsWith("Proposed:", r.Message, StringComparison.Ordinal);
        var p = w.Projects[^1];
        Assert.Equal((ProjectStatus.Proposed, 0L, 0L, false), (p.Status, p.Paid, p.Owed, p.Booked));
        Assert.Equal((balance, finance), (club.Balance, w.Finance.Count));
        Assert.Equal(StandStatus.Open, stand.Status);
        // ordered rather than proposed, the same work is refused: one piece of ground work at a time
        Assert.False(Stadium.Expand(w, club.Id, stand.Side, 2_000).Ok);
        // a proposal for more than the club has is fine: it is only a plan
        club.Balance = 1;
        Assert.True(Stadium.Build(w, club.Id, stand.Side, StadiumWork.Roof, Proposal).Ok);
        // nothing happens to proposals day by day
        for (int i = 0; i < 40; i++)
        {
            w.Date = w.Date.AddDays(1);
            Stadium.Daily(w);
        }
        Assert.Equal(ProjectStatus.Proposed, p.Status);
        Assert.Equal(1, club.Balance);
    }

    [Fact(DisplayName = "G9 Submitting a proposal runs the usual approval and the work takes the proposal's place")]
    public void Submitting()
    {
        var (w, club) = Rich();
        var stand = OpenStand(club);
        Assert.True(Stadium.Build(w, club.Id, stand.Side, StadiumWork.Roof, new ProjectTerms(StartOn: w.Date.AddDays(60), Staged: true, Propose: true)).Ok);
        var key = club.Facilities.Select(f => f.Key).First(k => StadiumFacilities.Next(w, club.Id, k).Next is not null);
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, key, terms: Proposal).Ok);
        Assert.True(TrainingGround.Build(w, club.Id, terms: Proposal).Ok);
        int count = w.Projects.Count;
        long balance = club.Balance;

        // the roof: planned for a later day, so it is scheduled and pays nothing yet; it keeps its id and its stages
        var r = Projects.Submit(w, club.Id, 0);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(count, w.Projects.Count);
        var roof = w.Projects[0];
        Assert.Equal((0, ProjectStatus.Scheduled, true, StadiumWork.Roof), (roof.Id, roof.Status, roof.Staged, roof.Work));
        Assert.Equal(balance, club.Balance);
        // the facility and the training ground start today, paid in full
        Assert.True(Projects.Submit(w, club.Id, 1).Ok);
        Assert.True(Projects.Submit(w, club.Id, 2).Ok);
        Assert.Equal((ProjectStatus.InProgress, ProjectStatus.InProgress), (w.Projects[1].Status, w.Projects[2].Status));
        Assert.Equal(balance - w.Projects[1].Cost - w.Projects[2].Cost, club.Balance);
        Assert.Equal(count, w.Projects.Count);
        // approved work is no longer a proposal
        Assert.False(Projects.Submit(w, club.Id, 1).Ok);
    }

    [Fact(DisplayName = "G9 A proposal the board turns down is recorded as turned down; one that can't go ahead stays a proposal")]
    public void Turned_down()
    {
        var (w, club) = Rich();
        var stand = OpenStand(club);
        Assert.True(Stadium.Expand(w, club.Id, stand.Side, 20_000, terms: Proposal).Ok);
        Assert.True(Stadium.Build(w, club.Id, stand.Side, StadiumWork.Roof, Proposal).Ok);
        club.Board.Confidence = 10;
        Assert.True(w.Projects[0].Cost > Stadium.Authority(w.Tier(club.Id)));
        Assert.False(Projects.Submit(w, club.Id, 0).Ok);
        Assert.Equal(ProjectStatus.Rejected, w.Projects[0].Status);
        Assert.Equal(2, w.Projects.Count);
        // too dear for the club today: refused, and still in the masterplan
        club.Balance = 1;
        Assert.False(Projects.Submit(w, club.Id, 1).Ok);
        Assert.Equal(ProjectStatus.Proposed, w.Projects[1].Status);
    }

    [Fact(DisplayName = "G9 AC-132 Given two proposals that close the same stand, the masterplan shows the overlap and the combined capacity lost by month")]
    public void Same_stand()
    {
        var (w, club) = Rich();
        var stand = OpenStand(club);
        int capacity = stand.Capacity;
        var start = new DateOnly(w.Date.Year + 1, 1, 1);
        Assert.True(Stadium.Expand(w, club.Id, stand.Side, 2_000, terms: new ProjectTerms(StartOn: start, Propose: true)).Ok);
        Assert.True(Stadium.Build(w, club.Id, stand.Side, StadiumWork.Tier, new ProjectTerms(StartOn: start.AddMonths(1), Propose: true)).Ok);
        var (a, b) = (w.Projects[0], w.Projects[1]);
        Assert.True(a.ClosedSeats > 0 && b.ClosedSeats > 0);
        int both = Math.Min(capacity, a.ClosedSeats + b.ClosedSeats);

        var page = new ProjectsViewModel(null!) { SelectedSubTab = ProjectsViewModel.Plan };
        page.Refresh(w);
        Assert.Equal(2, page.Proposals.Count);
        Assert.Equal(Format.Money(a.Cost + b.Cost), page.Tiles.Single(t => t.Caption == "Combined cost").Value);

        // the overlap: both close the same stand, from the second's start to the first's end
        var overlap = Assert.Single(page.Overlaps);
        Assert.Equal("bad", overlap.Kind);
        Assert.Contains($"overlap from {Format.ShortDate(b.Start)} to {Format.ShortDate(a.End)}", overlap.Title);
        Assert.Contains($"Both close the {stand.Name}", overlap.Text);
        Assert.Contains(both.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), overlap.Text);

        // the places lost month by month: the first alone in its first month, both together while they overlap
        Assert.Equal(start.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture), page.Losses[0].Month);
        Assert.Equal(a.ClosedSeats.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), page.Losses[0].Places);
        Assert.Equal(both.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), page.Losses[1].Places);
        Assert.Contains(stand.Name, page.Losses[1].Stands);
        var last = new DateOnly(b.End.Year, b.End.Month, 1);
        Assert.Equal(last.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture), page.Losses[^1].Month);
        Assert.Equal(page.Losses.Count, page.LossValues.Count);
        Assert.Equal(both, (int)page.LossValues.Max());
        Assert.Equal(both.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), page.Tiles.Single(t => t.Caption == "Most places closed").Value);

        // the timeline: both bars, dashed as proposals, each marked where they overlap
        var gantt = page.Gantt;
        Assert.Equal(2, gantt.Rows.Count);
        Assert.All(gantt.Rows, r => Assert.True(r.Proposed && r.HasOverlap && r.To > r.From));
        Assert.Contains(both.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), gantt.LossLabels);
        Assert.True(gantt.Rows[1].From > gantt.Rows[0].From);
    }

    [Fact(DisplayName = "G9 Proposals can be moved and withdrawn through journalled commands, and are kept in saves")]
    public void Commands_and_saves()
    {
        using var dir = new TempDir();
        var (w, club) = Rich();
        var session = new GameSession(w);
        var stand = OpenStand(club);
        var order = new BuildStand(stand.Side, StadiumWork.Roof, Propose: true);
        string json = System.Text.Json.JsonSerializer.Serialize<GameCommand>(order);
        Assert.Equal(order, System.Text.Json.JsonSerializer.Deserialize<GameCommand>(json));
        Assert.DoesNotContain("propose", System.Text.Json.JsonSerializer.Serialize<GameCommand>(new BuildStand(stand.Side, StadiumWork.Roof)), StringComparison.OrdinalIgnoreCase);
        Assert.True(session.Execute(order).Ok);
        Assert.True(session.Execute(new UpgradeFacility(club.Facilities.Select(f => f.Key).First(k => StadiumFacilities.Next(w, club.Id, k).Next is not null), Propose: true)).Ok);
        var p = w.Projects[0];
        int days = p.End.DayNumber - p.Start.DayNumber;

        var later = w.Date.AddMonths(3);
        Assert.True(session.Execute(new ReplanProposal(p.Id, later)).Ok);
        Assert.Equal((later, later.AddDays(days)), (p.Start, p.End));
        Assert.False(session.Execute(new ReplanProposal(p.Id, w.Date.AddDays(-1))).Ok);
        Assert.False(session.Execute(new ReplanProposal(p.Id, w.Date.AddYears(3))).Ok);
        foreach (GameCommand c in new GameCommand[] { new SubmitProposal(1), new WithdrawProposal(1), new ReplanProposal(1, later) })
            Assert.Equal(c, System.Text.Json.JsonSerializer.Deserialize<GameCommand>(System.Text.Json.JsonSerializer.Serialize(c)));

        string path = dir.File("g9.db");
        SaveFile.Write(w, path, "test", new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc));
        var (back, _) = SaveFile.Read(path);
        Assert.Equal(WorldHash.Compute(w), WorldHash.Compute(back));
        Assert.Equal((ProjectStatus.Proposed, later), (back.Projects[0].Status, back.Projects[0].Start));

        Assert.True(session.Execute(new WithdrawProposal(1)).Ok);
        Assert.Equal((ProjectStatus.Cancelled, 0L), (w.Projects[1].Status, w.Projects[1].Paid));
        Assert.False(session.Execute(new SubmitProposal(1)).Ok);
        // proposals and withdrawn work are not on the calendar
        Assert.Empty(CalendarEvents.Projects(w, club.Id, w.Date, w.Date.AddYears(1)));
    }
}
