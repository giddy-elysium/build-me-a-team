using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Match;
using Clubhouse.Core.Sessions;

namespace Clubhouse.Tests;

/// <summary>The game session: every player command runs through it and survives the journal's JSON format.</summary>
public class SessionTests
{
    public static TheoryData<GameCommand> AllCommands() =>
    [
        new StartCareer(3, "Sam", "Reid", 2500),
        new StartCareer(null),
        new ContinueCommand(30),
        new ContinueCommand(30, StopForMatches: true),
        new AdvanceDays(2),
        new ApplyForJob(7),
        new ResolveDecision(12, true),
        new SetDelegation(Department.Contracts, DelegationMode.AutomaticSilent, 750_000),
        new SetDelegation(Department.FirstTeam, DelegationMode.Manual),
        new SetSelection([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11], [12, 13]),
        new SetSelection([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11]),
        new SetTactic(Formation.F352, Pressing.Low, Tempo.Slow, DefensiveLine.Deep),
        new SignFreeAgent(40, 1_200, 2),
        new MakeBid(41, 1_500_000, 4_000, 3),
        new SetListed(42, true),
        new LoanIn(43, 0.5),
        new LoanOut(44, 9, 0.75),
        new HireStaff(45, 900, 2),
        new DismissStaff(46),
        new ExpandStand(StandSide.West, 1_500),
        new BuildStand(StandSide.NorthEast, StadiumWork.Corner),
        new MarkRead(0),
        new RenewContract(47, 2_000, 3),
        new PlayMatch(),
        new PlayMatch([MatchOrder.Sub(47, 12, 30), MatchOrder.Change(60, new Tactic(Formation.F433, Pressing.High, Tempo.Fast, DefensiveLine.High))]),
    ];

    [Theory(DisplayName = "Every command round-trips through the journal's JSON")]
    [MemberData(nameof(AllCommands))]
    public void Journal_round_trip(GameCommand command)
    {
        var entry = new JournalEntry(new DateOnly(2026, 8, 14), command);
        string json = entry.ToJson();
        Assert.DoesNotContain('\n', json);
        var back = JournalEntry.FromJson(json);
        Assert.Equal(entry.Date, back.Date);
        Assert.Equal(command.GetType(), back.Command.GetType());
        Assert.Equal(new JournalEntry(entry.Date, command).ToJson(), back.ToJson());
    }

    [Fact(DisplayName = "Journal lines are readable JSON with stable command names")]
    public void Journal_format()
    {
        string json = new JournalEntry(new DateOnly(2027, 1, 31), new ContinueCommand(400)).ToJson();
        Assert.Equal("""{"date":"2027-01-31","command":{"cmd":"continue","maxDays":400}}""", json);
        Assert.Equal("""{"date":"2027-01-31","command":{"cmd":"play-match","orders":[{"tick":47,"off":12,"on":30}]}}""",
            new JournalEntry(new DateOnly(2027, 1, 31), new PlayMatch([MatchOrder.Sub(47, 12, 30)])).ToJson());
        Assert.Throws<FormatException>(() => JournalEntry.FromJson("null"));
    }

    [Theory(DisplayName = "Every command runs through the session and is recorded, even when it fails")]
    [MemberData(nameof(AllCommands))]
    public void Commands_run_and_are_recorded(GameCommand command)
    {
        var w = WorldGenerator.Generate(21);
        var session = new GameSession(w);
        if (command is not StartCareer) session.Execute(new StartCareer(w.Competitions[2].Clubs[0].Value));
        var recorded = new List<JournalEntry>();
        session.CommandRecorded += recorded.Add;
        var result = session.Execute(command);
        Assert.False(string.IsNullOrEmpty(result.Message));
        Assert.Same(command, Assert.Single(recorded).Command);
    }

    [Fact(DisplayName = "Commands that need a club fail cleanly while the player is out of work")]
    public void Commands_without_a_club()
    {
        var w = WorldGenerator.Generate(22);
        var session = new GameSession(w);
        Assert.False(session.Execute(new ContinueCommand()).Ok);
        Assert.True(session.Execute(new StartCareer(null)).Ok);
        Assert.False(session.Execute(new StartCareer(null)).Ok);
        Assert.False(session.Execute(new SetTactic(Formation.F442, Pressing.Low, Tempo.Slow, DefensiveLine.Deep)).Ok);
        Assert.False(session.Execute(new HireStaff(1, 1, 1)).Ok);
        Assert.False(session.Execute(new DismissStaff(1)).Ok);
        Assert.False(session.Execute(new ExpandStand(StandSide.North, 1000)).Ok);
        Assert.False(session.Execute(new RenewContract(1, 1_000, 2)).Ok);
    }

    [Fact(DisplayName = "An autosave is asked for once a command has moved time into a new week")]
    public void Autosave_is_due_weekly()
    {
        var w = WorldGenerator.Generate(23);
        var session = new GameSession(w);
        int due = 0;
        session.AutosaveDue += _ => due++;
        session.Execute(new StartCareer(w.Competitions[0].Clubs[0].Value));
        Assert.Equal(0, due);
        while (w.Date.DayOfWeek != DayOfWeek.Sunday) session.Execute(new AdvanceDays(1));
        Assert.Equal(0, due);
        session.Execute(new AdvanceDays(1));
        Assert.Equal(1, due);
        session.Execute(new AdvanceDays(1));
        Assert.Equal(1, due);
        var r = session.Continue(20);
        Assert.Same(session.LastContinue, r);
        Assert.True(due >= 1);
    }
}
