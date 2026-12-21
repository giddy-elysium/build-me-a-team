using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;
using Microsoft.Data.Sqlite;

namespace Clubhouse.Tests;

/// <summary>Grounds 2.0 slice G2a: scheduled work, staged payments and cancelling.</summary>
public sealed class ProjectLifecycleTests
{
    static readonly double[] StageProgress = [0.0, 0.2, 0.5, 0.8, 0.95];

    /// <summary>A career club with money and a happy board, so the board approves what it is asked.</summary>
    static (World World, Club Club) Rich()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        club.TrainingGround = null;
        return (w, club);
    }

    /// <summary>Move the date on a day and run only the project lifecycle and completions, so nothing else moves money.</summary>
    static void Day(World w)
    {
        w.Date = w.Date.AddDays(1);
        Stadium.Daily(w);
    }

    static Stand OpenStand(Club club) => club.Stands.First(s => !s.IsCorner && s.IsBuilt && s.Status == StandStatus.Open);

    [Fact(DisplayName = "G2a Work paid in full starts today and is paid at once, as before")]
    public void Paid_in_full()
    {
        var (w, club) = Rich();
        long cost = TrainingGround.Cost(w.Tier(club.Id)), balance = club.Balance;
        Assert.True(TrainingGround.Build(w, club.Id).Ok);
        var p = Assert.Single(w.Projects);
        Assert.Equal((ProjectStatus.InProgress, false, cost, balance - cost), (p.Status, p.Staged, p.Paid, club.Balance));
        Assert.Equal(0, p.Owed);
    }

    [Fact(DisplayName = "G2a AC-122 Staged work pays a deposit, then stage by stage, never more than its cost, and no stage twice")]
    public void Staged_payments()
    {
        var (w, club) = Rich();
        long balance = club.Balance;
        var r = TrainingGround.Build(w, club.Id, terms: new ProjectTerms(Staged: true));
        Assert.True(r.Ok, r.Message);
        Assert.Contains("Paid in stages", r.Message);
        var p = Assert.Single(w.Projects);
        var stages = Projects.Stages(p);
        Assert.True(stages.Count >= 3);
        Assert.Equal(p.Cost, stages.Sum(s => s.Amount));
        Assert.Equal((long)Math.Round(p.Cost * Projects.DepositShare), stages[0].Amount);
        Assert.Equal(balance - stages[0].Amount, club.Balance);
        Assert.Equal(stages[0].Amount, p.Paid);

        var amounts = stages.Select(s => s.Amount).ToHashSet();
        while (p.Status == ProjectStatus.InProgress)
        {
            long before = club.Balance;
            Day(w);
            long fell = before - club.Balance;
            Assert.True(fell == 0 || amounts.Contains(fell), $"The balance fell by £{fell:N0} on {w.Date}, which is no stage.");
            Assert.True(balance - club.Balance <= p.Cost);
            // the same day again pays nothing more
            before = club.Balance;
            Projects.Daily(w);
            Assert.Equal(before, club.Balance);
        }
        Assert.Equal(ProjectStatus.Complete, p.Status);
        Assert.Equal((p.Cost, balance - p.Cost), (p.Paid, club.Balance));
        Assert.Equal(stages.Count, w.Finance.Count(t => t.OpKey?.StartsWith($"project:{p.Id}:stage:", StringComparison.Ordinal) == true));
        Assert.False(w.Ledger.Run(Projects.Key(p, 1), () => w.Post(club.Id, FinanceCategory.Construction, -1, Projects.Key(p, 1))));
        Assert.NotNull(club.TrainingGround);
    }

    [Fact(DisplayName = "G2a AC-123 Work scheduled for 1 June pays nothing and closes no seats before 1 June")]
    public void Scheduled_work()
    {
        var (w, club) = Rich();
        var june = new DateOnly(w.Date.Month >= 6 ? w.Date.Year + 1 : w.Date.Year, 6, 1);
        if (june <= w.Date) june = june.AddYears(1);
        var stand = OpenStand(club);
        int open = club.TotalOpenCapacity;
        long balance = club.Balance;
        var (min, _) = Stadium.ExpansionLimits("seated");

        var r = Stadium.Expand(w, club.Id, stand.Side, min, terms: new ProjectTerms(StartOn: june, Staged: true));
        Assert.True(r.Ok, r.Message);
        Assert.Contains("planned to start on", r.Message);
        var p = Assert.Single(w.Projects);
        Assert.Equal((ProjectStatus.Scheduled, june), (p.Status, p.Start));
        // one ground project at a time: the planned one counts
        Assert.False(Stadium.Build(w, club.Id, stand.Side, StadiumWork.Roof).Ok);

        while (w.Date < june.AddDays(-1))
        {
            Day(w);
            Assert.Equal((balance, open, StandStatus.Open), (club.Balance, club.TotalOpenCapacity, stand.Status));
        }
        Day(w);
        Assert.Equal(june, w.Date);
        Assert.Equal(ProjectStatus.InProgress, p.Status);
        Assert.Equal(StandStatus.UnderConstruction, stand.Status);
        Assert.Equal(balance - Projects.Stages(p)[0].Amount, club.Balance);
        Assert.True(club.TotalOpenCapacity < open || p.ClosedSeats == 0);
    }

    [Fact(DisplayName = "G2a Cancelling stops the stages still to come, reopens the stand and keeps what was paid spent")]
    public void Cancelling()
    {
        var (w, club) = Rich();
        var stand = OpenStand(club);
        var (min, _) = Stadium.ExpansionLimits("seated");
        Assert.True(Stadium.Expand(w, club.Id, stand.Side, min, terms: new ProjectTerms(Staged: true)).Ok);
        var p = Assert.Single(w.Projects);
        for (int i = 0; i < Projects.StageDays + 1 && p.Status == ProjectStatus.InProgress; i++) Day(w);
        Assert.Equal(ProjectStatus.InProgress, p.Status);
        long paid = p.Paid, balance = club.Balance;

        var r = Projects.Cancel(w, club.Id, p.Id);
        Assert.True(r.Ok, r.Message);
        Assert.Equal((ProjectStatus.Cancelled, StandStatus.Open, 0), (p.Status, stand.Status, stand.ClosedSeats));
        Assert.Equal(0, p.Owed);
        for (int i = 0; i < 400; i++) Day(w);
        Assert.Equal((paid, balance), (p.Paid, club.Balance));
        Assert.False(Projects.Cancel(w, club.Id, p.Id).Ok);
        Assert.False(Projects.Cancel(w, club.Id, 999).Ok);

        // a planned project cancelled before it starts costs nothing
        long before = club.Balance;
        Assert.True(TrainingGround.Build(w, club.Id, terms: new ProjectTerms(StartOn: w.Date.AddDays(10))).Ok);
        var planned = w.Projects[^1];
        Assert.Contains("nothing was paid", Projects.Cancel(w, club.Id, planned.Id).Message);
        for (int i = 0; i < 20; i++) Day(w);
        Assert.Equal((before, ProjectStatus.Cancelled, 0L), (club.Balance, planned.Status, planned.Paid));
    }

    [Fact(DisplayName = "G2a Scheduling is refused more than two years ahead, and a planned facility level can't be ordered twice")]
    public void Scheduling_limits()
    {
        var (w, club) = Rich();
        Assert.False(TrainingGround.Build(w, club.Id, terms: new ProjectTerms(StartOn: w.Date.AddYears(3))).Ok);
        var key = club.Facilities.Select(f => f.Key).First(k => StadiumFacilities.Next(w, club.Id, k).Next is not null);
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, key, terms: new ProjectTerms(StartOn: w.Date.AddDays(30))).Ok);
        var (next, why) = StadiumFacilities.Next(w, club.Id, key);
        Assert.Null(next);
        Assert.Contains("is planned, to start on", why);
    }

    [Fact(DisplayName = "G2a The commands carry their terms through the journal, and old journals read as paid in full today")]
    public void Commands()
    {
        var (w, club) = Rich();
        var session = new GameSession(w);
        var cmd = new BuildTrainingGround(StartOn: w.Date.AddDays(5), Staged: true);
        string json = System.Text.Json.JsonSerializer.Serialize<GameCommand>(cmd);
        Assert.Equal(cmd, System.Text.Json.JsonSerializer.Deserialize<GameCommand>(json));
        Assert.DoesNotContain("staged", System.Text.Json.JsonSerializer.Serialize<GameCommand>(new BuildTrainingGround()), StringComparison.OrdinalIgnoreCase);
        Assert.True(session.Execute(cmd).Ok);
        var p = w.Projects[^1];
        Assert.Equal((ProjectStatus.Scheduled, true), (p.Status, p.Staged));
        Assert.True(session.Execute(new CancelProject(p.Id)).Ok);
        Assert.Equal(ProjectStatus.Cancelled, p.Status);
    }

    [Fact(DisplayName = "G2a Projects keep their terms through a save, and a v14 save marks its work as paid in full")]
    public void Saves()
    {
        using var dir = new TempDir();
        var (w, club) = Rich();
        var stand = OpenStand(club);
        var (min, _) = Stadium.ExpansionLimits("seated");
        Assert.True(Stadium.Expand(w, club.Id, stand.Side, min).Ok);
        Assert.True(TrainingGround.Build(w, club.Id, terms: new ProjectTerms(StartOn: w.Date.AddDays(40), Staged: true)).Ok);
        string path = dir.File("g2a.db");
        SaveFile.Write(w, path, "test", new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc));
        var (back, _) = SaveFile.Read(path);
        Assert.Equal(WorldHash.Compute(w), WorldHash.Compute(back));
        Assert.Equal((ProjectStatus.Scheduled, true, 0L), (back.Projects[1].Status, back.Projects[1].Staged, back.Projects[1].Paid));

        // a v14 save: no staged or paid columns; everything under way was paid when it started
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM facility_project WHERE id = 1; ALTER TABLE facility_project DROP COLUMN staged; ALTER TABLE facility_project DROP COLUMN paid; "
                              + "UPDATE save_meta SET value = '14' WHERE key = 'schema_version'; PRAGMA user_version=14;";
            cmd.ExecuteNonQuery();
        }
        var (old, _) = SaveFile.Read(path);
        var p = Assert.Single(old.Projects);
        Assert.Equal((ProjectStatus.InProgress, false, p.Cost), (p.Status, p.Staged, p.Paid));
    }

    [Fact(DisplayName = "G2b The start choices are today, the 1st of next month and the next 1 June; stages follow progress")]
    public void Terms_and_stages()
    {
        var today = new DateOnly(2026, 12, 19);
        Assert.Null(ProjectTermsChoice.StartOf(ProjectTermsChoice.Now, today));
        Assert.Equal(new DateOnly(2027, 1, 1), ProjectTermsChoice.StartOf(ProjectTermsChoice.NextMonth, today));
        Assert.Equal(new DateOnly(2027, 6, 1), ProjectTermsChoice.StartOf(ProjectTermsChoice.CloseSeason, today));
        Assert.Equal(new DateOnly(2027, 6, 1), ProjectTermsChoice.StartOf(ProjectTermsChoice.CloseSeason, new DateOnly(2027, 5, 31)));
        Assert.Equal(new DateOnly(2028, 6, 1), ProjectTermsChoice.StartOf(ProjectTermsChoice.CloseSeason, new DateOnly(2027, 6, 1)));

        var terms = new ProjectTermsChoice();
        terms.Refresh(today);
        Assert.Equal((null, false), (terms.StartOn, terms.Staged));
        terms.Start = terms.Starts[ProjectTermsChoice.CloseSeason];
        terms.Payment = terms.Payments[1];
        Assert.Equal((new DateOnly(2027, 6, 1), true), (terms.StartOn, terms.Staged));
        Assert.Contains("Planned to start on 1 Jun 2027", terms.Summary);
        terms.Refresh(today.AddDays(1));
        Assert.Equal(ProjectTermsChoice.CloseSeason, terms.Start!.Value);

        Assert.Equal(["Clearing the site", "Foundations", "Building the frame", "Fitting out", "Finishing touches"],
            StageProgress.Select(ProjectsViewModel.StageOf));
    }

    [Fact(DisplayName = "G2b The Projects page lists planned and running work with its stage and payments, and cancels after asking")]
    public async Task Projects_page()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using (shell)
        {
            var w = shell.World;
            var club = w.Club(w.Career!.Club!.Value);
            club.Balance = 500_000_000;
            club.Board.Confidence = 80;
            club.TrainingGround = null;
            int before = w.Projects.Count;
            var stand = OpenStand(club);
            var (min, _) = Stadium.ExpansionLimits("seated");
            Assert.True((await shell.Act(new ExpandStand(stand.Side, min, Staged: true))).Ok);
            Assert.True((await shell.Act(new BuildTrainingGround(StartOn: w.Date.AddDays(20)))).Ok);

            shell.Navigate(shell.Projects);
            var page = shell.Projects;
            Assert.Equal(2, page.Items.Count);
            var running = page.Items.First(i => i.Id == before);
            var planned = page.Items.First(i => i.Id == before + 1);
            Assert.Equal(("Under way", "Clearing the site", "Stadium"), (running.Status, running.Stage, running.Page));
            Assert.StartsWith("Next payment", running.Next);
            Assert.Equal(("Planned", "Waiting to start", "Training centre"), (planned.Status, planned.Stage, planned.Page));
            Assert.Equal("1", page.Tiles.Single(t => t.Caption == "Planned").Value);

            Assert.True(planned.CanCancel);
            planned.AskCancelCommand.Execute(null);
            Assert.True(planned.Confirming);
            Assert.False(planned.CanCancel);
            planned.KeepItCommand.Execute(null);
            Assert.False(planned.Confirming);
            planned.AskCancelCommand.Execute(null);
            await planned.ConfirmCancelCommand.ExecuteAsync(null);
            Assert.Equal(ProjectStatus.Cancelled, w.Projects[before + 1].Status);
            Assert.Contains("nothing was paid", page.Feedback);

            shell.Navigate(shell.Projects);
            Assert.Single(page.Items);
            page.SelectedSubTab = ProjectsViewModel.All;
            Assert.Equal(2, page.Items.Count(i => i.Id >= before));
            Assert.Contains(page.Items, i => i.Status == "Cancelled" && !i.CanCancel);

            running = page.Items.First(i => i.Id == before);
            running.OpenCommand.Execute(null);
            Assert.Same(shell.Stadium, shell.SelectedPage);
        }
    }
}
