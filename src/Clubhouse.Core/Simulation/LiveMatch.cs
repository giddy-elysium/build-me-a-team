using Clubhouse.Core.Careers;
using Clubhouse.Core.Competition;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Match;

namespace Clubhouse.Core.Simulation;

/// <summary>
/// The player's match, played minute by minute for the match centre. It reads the world and never writes to it:
/// it builds the same engine, with the same teams and random stream, that <see cref="GameSimulator.FinishDay"/>
/// will, and keeps the player's substitutions and tactic changes as <see cref="MatchOrder"/>s at the steps they
/// took effect. Sending those orders in a <c>PlayMatch</c> command plays the identical match into the world.
/// </summary>
/// <remarks>The world must not change while a live match is open: the shell runs no other command meanwhile.</remarks>
public sealed class LiveMatch
{
    readonly List<MatchEvent> _events = [];
    readonly List<MatchOrder> _orders = [];
    readonly MatchEngine _engine;

    LiveMatch(World world, Fixture fixture, int side, MatchEngine engine)
    {
        Fixture = fixture;
        PlayerSide = side;
        _engine = engine;
        Home = world.Club(fixture.Home);
        Away = world.Club(fixture.Away);
    }

    /// <summary>The player's match waiting to be played today, or null when there is none.</summary>
    public static LiveMatch? Open(World world)
    {
        if (!world.MatchesPending || GameSimulator.PlayerFixtureToday(world) is not { } f) return null;
        var home = Delegates.ChooseTeam(world, world.Club(f.Home), world.Date).Sheet;
        var away = Delegates.ChooseTeam(world, world.Club(f.Away), world.Date).Sheet;
        return new LiveMatch(world, f, f.Home == world.Career!.Club ? 0 : 1, GameSimulator.CreateEngine(world, f, home, away));
    }

    public Fixture Fixture { get; }
    public Club Home { get; }
    public Club Away { get; }
    /// <summary>0 when the player's club is at home, 1 away.</summary>
    public int PlayerSide { get; }
    public MatchEngine Engine => _engine;
    public IReadOnlyList<MatchEvent> Events => _events;
    public IReadOnlyList<MatchOrder> Orders => _orders;
    public bool IsOver => _engine.IsFinished;
    public int HomeGoals => _events.Count(e => e.Kind == MatchEventKind.Goal && e.Side == 0);
    public int AwayGoals => _events.Count(e => e.Kind == MatchEventKind.Goal && e.Side == 1);
    public string Clock => _engine.Tick == 0 ? "0'" : _engine.Added > 0 ? $"{_engine.Minute}+{_engine.Added}'" : $"{_engine.Minute}'";

    /// <summary>Play the next step (kick-off or one minute). Returns its events.</summary>
    public IReadOnlyList<MatchEvent> Step()
    {
        var step = new List<MatchEvent>(8);
        _engine.Step(step);
        _events.AddRange(step);
        return step;
    }

    /// <summary>Play to the final whistle.</summary>
    public void Finish() { while (!IsOver) Step(); }

    /// <summary>Bring <paramref name="on"/> on for <paramref name="off"/> at the start of the next minute.</summary>
    public bool Substitute(PersonId off, PersonId on)
    {
        int tick = _engine.Tick;
        if (!_engine.Substitute(PlayerSide, off, on)) return false;
        _orders.Add(MatchOrder.Sub(tick, off.Value, on.Value));
        return true;
    }

    /// <summary>Change the player's tactic from the next minute. Returns false after the final whistle.</summary>
    public bool ChangeTactic(Tactic tactic)
    {
        if (IsOver || tactic == _engine.TacticOf(PlayerSide)) return false;
        _orders.Add(MatchOrder.Change(_engine.Tick, tactic));
        _engine.ChangeTactic(PlayerSide, tactic);
        return true;
    }

    /// <summary>The match so far as a result (statistics and commentary read it).</summary>
    public MatchResult Result() => _engine.BuildResult(_events);
}
