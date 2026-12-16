using Clubhouse.Core.Careers;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Core.Sessions;

/// <summary>
/// The one door through which the player changes the world. The desktop app and the headless runner give
/// commands here; the session runs each one, reports it to the journal, and asks for an autosave when a new week
/// has started. Storage stays outside Core: whoever hosts the session listens to <see cref="CommandRecorded"/>
/// and <see cref="AutosaveDue"/>.
/// </summary>
public sealed class GameSession
{
    public GameSession(World world, SimulationOptions? options = null)
    {
        World = world;
        Simulator = new GameSimulator(world, options);
        _lastAutosaveWeek = Week(world.Date);
    }

    public World World { get; }
    public GameSimulator Simulator { get; }

    /// <summary>Raised after every command, with the line to append to the journal.</summary>
    public event Action<JournalEntry>? CommandRecorded;

    /// <summary>
    /// Raised after a command that moved time into a new week (Monday to Sunday) since the last autosave, and when
    /// Continue has stopped at kick-off of the player's match (so a match watched live can be gone back to).
    /// </summary>
    public event Action<World>? AutosaveDue;

    /// <summary>The result of the most recent Continue, with the inbox items it stopped on.</summary>
    public ContinueResult? LastContinue { get; internal set; }

    private long _lastAutosaveWeek;
    private DateOnly? _lastMatchAutosave;

    /// <summary>Run a player command and record it. Failed commands are recorded too: they replay the same way.</summary>
    public CommandResult Execute(GameCommand command)
    {
        var entry = new JournalEntry(World.Date, command);
        var result = command.Run(this);
        CommandRecorded?.Invoke(entry);
        bool newWeek = Week(World.Date) != _lastAutosaveWeek;
        bool beforeMatch = World.MatchesPending && _lastMatchAutosave != World.Date;
        if (command.AdvancesTime && (newWeek || beforeMatch))
        {
            _lastAutosaveWeek = Week(World.Date);
            if (World.MatchesPending) _lastMatchAutosave = World.Date;
            AutosaveDue?.Invoke(World);
        }
        return result;
    }

    /// <summary>Continue until something needs the player (and, with <paramref name="stopForMatches"/>, at kick-off of their matches).</summary>
    public ContinueResult Continue(int maxDays = 400, bool stopForMatches = false)
    {
        Execute(new ContinueCommand(maxDays, stopForMatches));
        return LastContinue!;
    }

    /// <summary>
    /// Replay a journal on this session's world: each entry must be dated on the world's current date, as it was
    /// when the player gave the command. <paramref name="afterEachDay"/> sees the world after every simulated day,
    /// which lets a replay print a hash per day and find the first day two runs differ.
    /// </summary>
    /// <exception cref="InvalidOperationException">An entry's date is not the world's date: the journal does not belong to this save.</exception>
    public void Replay(IEnumerable<JournalEntry> journal, Action<World>? afterEachDay = null, DateOnly? until = null)
    {
        void OnDay() => afterEachDay?.Invoke(World);
        Simulator.DayAdvanced += OnDay;
        try
        {
            foreach (var entry in journal)
            {
                if (until is { } stop && World.Date >= stop) break;
                if (entry.Date != World.Date)
                    throw new InvalidOperationException(
                        $"The journal has a {entry.Command.GetType().Name} on {entry.Date:yyyy-MM-dd}, but the world is on {World.Date:yyyy-MM-dd}. The journal does not belong to this save.");
                Execute(entry.Command);
            }
        }
        finally { Simulator.DayAdvanced -= OnDay; }
    }

    // Weeks run Monday to Sunday; day 0 (1 Jan 0001) was a Monday.
    static long Week(DateOnly d) => d.DayNumber / 7;
}
