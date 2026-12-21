using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Match;
using Clubhouse.Core.Sessions;

namespace Clubhouse.Tests;

/// <summary>Player commands refused for each reason they can be: no career, no club, nothing to act on, or a bad day.</summary>
public sealed class CommandRefusalTests
{
    const string NoClub = "You are not managing a club.";

    /// <summary>Every command that acts on the player's club.</summary>
    public static TheoryData<GameCommand> ClubCommands() =>
    [
        new SetTactic(Formation.F442, Pressing.Low, Tempo.Slow, DefensiveLine.Deep),
        new HireStaff(1, 1_000, 2),
        new DismissStaff(1),
        new ExpandStand(StandSide.North, 1_000),
        new BuildStand(StandSide.West, StadiumWork.Roof),
        new UpgradeFacility("gym"),
        new CancelProject(0),
        new SubmitProposal(0),
        new WithdrawProposal(0),
        new ReplanProposal(0, new DateOnly(2027, 1, 1)),
        new RepairFacility("gym"),
        new RefurbishFacility("gym"),
        new BuyLand(0, 1_000),
        new BuildTrainingGround(),
        new BuildOnEstate("club-shop", 0, 0, false),
        new UpgradeOnEstate(0, 0),
        new Demolish(0, 0),
        new SetMaintenance(MaintenanceLevel.Thorough, true),
    ];

    [Theory(DisplayName = "Commands: each club command is refused before a career has started")]
    [MemberData(nameof(ClubCommands))]
    public void Refused_without_a_career(GameCommand command)
    {
        var w = WorldGenerator.Generate(31);
        var session = new GameSession(w);
        var r = session.Execute(command);
        Assert.False(r.Ok);
        Assert.Equal(NoClub, r.Message);
    }

    [Theory(DisplayName = "Commands: each club command is refused while the player is out of work, and the world is left as it was")]
    [MemberData(nameof(ClubCommands))]
    public void Refused_out_of_work(GameCommand command)
    {
        var w = WorldGenerator.Generate(32);
        var session = new GameSession(w);
        Assert.True(session.Execute(new StartCareer(null)).Ok);
        ulong before = WorldHash.Compute(w);
        var r = session.Execute(command);
        Assert.False(r.Ok);
        Assert.Equal(NoClub, r.Message);
        Assert.Equal(before, WorldHash.Compute(w));
    }

    [Fact(DisplayName = "Commands: Continue needs a career and a day still to come; marking read needs an item that exists")]
    public void Continue_and_mark_read()
    {
        var w = WorldGenerator.Generate(33);
        var session = new GameSession(w);
        Assert.Equal("No player career.", session.Execute(new ContinueCommand(5)).Message);
        Assert.Equal("No such inbox item.", session.Execute(new MarkRead(0)).Message);
        Assert.True(session.Execute(new StartCareer(w.Competitions[1].Clubs[0].Value)).Ok);

        var today = session.Execute(new ContinueCommand(5, Until: w.Date));
        Assert.False(today.Ok);
        Assert.EndsWith("is not in the future.", today.Message, StringComparison.Ordinal);
        Assert.False(session.Execute(new ContinueCommand(5, Until: w.Date.AddDays(-3))).Ok);

        Assert.Equal("No such inbox item.", session.Execute(new MarkRead(-1)).Message);
        var item = w.Career!.Inbox.FirstOrDefault();
        if (item is not null)
        {
            Assert.True(session.Execute(new MarkRead(item.Id)).Ok);
            Assert.True(item.Read);
        }

        var until = w.Date.AddDays(3);
        var r = session.Execute(new ContinueCommand(30, Until: until));
        Assert.True(r.Ok, r.Message);
        Assert.True(w.Date <= until);
    }

    [Fact(DisplayName = "Commands: playing a match is refused when none is waiting, and a career can't be started twice")]
    public void Play_match_and_start_twice()
    {
        var w = WorldGenerator.Generate(34);
        var session = new GameSession(w);
        var none = session.Execute(new PlayMatch());
        Assert.False(none.Ok);
        Assert.Equal("There is no match waiting to be played today.", none.Message);

        var start = session.Execute(new StartCareer(w.Competitions[0].Clubs[0].Value, "Jo", "Hart"));
        Assert.True(start.Ok);
        Assert.StartsWith("You are the manager of ", start.Message, StringComparison.Ordinal);
        var again = session.Execute(new StartCareer(null));
        Assert.False(again.Ok);
        Assert.Equal("This world already has a player career.", again.Message);
    }

    [Fact(DisplayName = "Commands: a match day stopped at kick-off is played on, giving the full-time score of the player's match")]
    public void Play_match_after_kick_off()
    {
        var w = WorldGenerator.Generate(35);
        var session = new GameSession(w);
        session.Execute(new StartCareer(w.Competitions[1].Clubs[0].Value));
        for (int i = 0; i < 20 && !w.MatchesPending; i++) session.Execute(new ContinueCommand(400, StopForMatches: true));
        Assert.True(w.MatchesPending);
        var r = session.Execute(new PlayMatch());
        Assert.True(r.Ok, r.Message);
        Assert.StartsWith("Full-time: ", r.Message, StringComparison.Ordinal);
        Assert.False(w.MatchesPending);
        Assert.False(session.Execute(new PlayMatch()).Ok);
    }

    [Fact(DisplayName = "Commands: a club's own commands succeed for the club the player manages")]
    public void Club_commands_for_the_manager()
    {
        var w = WorldGenerator.Generate(36);
        var session = new GameSession(w);
        session.Execute(new StartCareer(w.Competitions[1].Clubs[0].Value));
        var club = w.Club(w.Career!.Club!.Value);

        var tactic = session.Execute(new SetTactic(Formation.F433, Pressing.High, Tempo.Fast, DefensiveLine.High));
        Assert.True(tactic.Ok);
        Assert.Equal(Formation.F433, club.Tactic.Formation);

        var care = session.Execute(new SetMaintenance(MaintenanceLevel.Minimal, false));
        Assert.True(care.Ok);
        Assert.Equal((MaintenanceLevel.Minimal, false), (club.Maintenance, club.MaintenanceDelegated));
        Assert.Contains("yours to order", care.Message, StringComparison.Ordinal);
        Assert.Contains("operations team", session.Execute(new SetMaintenance(MaintenanceLevel.Standard, true)).Message, StringComparison.Ordinal);

        // a project id the club doesn't have is refused by each project command
        foreach (var c in new GameCommand[] { new CancelProject(9_999), new SubmitProposal(9_999), new WithdrawProposal(9_999), new ReplanProposal(-1, w.Date) })
            Assert.Equal("The club has no such project.", session.Execute(c).Message);
        Assert.False(session.Execute(new UpgradeFacility("moat")).Ok);
        Assert.False(session.Execute(new RepairFacility("moat")).Ok);
        Assert.False(session.Execute(new RefurbishFacility("moat")).Ok);
        Assert.False(session.Execute(new Demolish(-5, -5)).Ok);
        Assert.False(session.Execute(new UpgradeOnEstate(-5, -5)).Ok);
    }
}
