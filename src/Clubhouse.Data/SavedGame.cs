using Clubhouse.Core.Domain;
using Clubhouse.Core.Sessions;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Data;

/// <summary>
/// A career being played: the <see cref="GameSession"/>, its career folder, and the command journal of the save it
/// was last loaded from or written to. Every command goes into <c>logs\commands-&lt;saveId&gt;.jsonl</c>, so that save
/// plus that journal reproduce the current world exactly. Saving starts a new journal for the new save.
/// Loading a save again starts its journal afresh: the journal always describes the latest play from that save.
/// </summary>
public sealed class SavedGame : IDisposable
{
    public const string StartSlot = "start";

    readonly CareerStore _store;
    StreamWriter? _journal;

    SavedGame(CareerStore store, CareerInfo career, World world, SaveMeta meta, SimulationOptions? options)
    {
        _store = store;
        Career = career;
        Session = new GameSession(world, options);
        Session.CommandRecorded += e => { _journal?.WriteLine(e.ToJson()); };
        Session.AutosaveDue += _ => { if (AutosaveEnabled) Autosave(); };
        StartJournal(meta);
    }

    public CareerInfo Career { get; }
    /// <summary>Where this career's saves live (the Saves page lists them).</summary>
    public CareerStore Store => _store;
    public string CareerFolder => _store.CareerDir(Career.Id);
    /// <summary>Weekly autosaves (on by default). Off, one journal covers all play since the last manual save.</summary>
    public bool AutosaveEnabled { get; set; } = true;
    public GameSession Session { get; }
    public World World => Session.World;
    /// <summary>The save the current journal starts from.</summary>
    public SaveMeta BaseSave { get; private set; } = null!;
    public string JournalPath { get; private set; } = "";
    /// <summary>Why the last autosave failed, if it did (the game carries on; the previous autosaves are intact).</summary>
    public string? LastAutosaveError { get; private set; }

    /// <summary>Start a new career: create its folder and write the first save (slot <c>start</c>).</summary>
    public static SavedGame New(CareerStore store, string careerName, World world, SimulationOptions? options = null)
    {
        var career = store.Create(careerName, world);
        var meta = store.Save(career.Id, StartSlot, world);
        return new SavedGame(store, career, world, meta, options);
    }

    /// <summary>Open a career at one of its saves.</summary>
    public static SavedGame Open(CareerStore store, string careerId, string slot, SimulationOptions? options = null)
    {
        var career = store.Career(careerId);
        var (world, meta) = store.Load(careerId, slot);
        return new SavedGame(store, career, world, meta, options);
    }

    /// <summary>A manual save, in slot <c>manual-&lt;name&gt;</c>.</summary>
    public SaveMeta Save(string name) => SaveTo("manual-" + name);

    /// <summary>Write the oldest of the three rotating autosaves.</summary>
    public SaveMeta? Autosave()
    {
        try
        {
            var meta = SaveTo(_store.NextAutosaveSlot(Career.Id));
            LastAutosaveError = null;
            return meta;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SaveFormatException)
        {
            LastAutosaveError = e.Message;
            return null;
        }
    }

    SaveMeta SaveTo(string slot)
    {
        _journal?.Flush();
        var meta = _store.Save(Career.Id, slot, World);
        StartJournal(meta);
        return meta;
    }

    void StartJournal(SaveMeta meta)
    {
        _journal?.Dispose();
        BaseSave = meta;
        JournalPath = _store.JournalPath(Career.Id, meta.SaveId);
        Directory.CreateDirectory(Path.GetDirectoryName(JournalPath)!);
        _journal = new StreamWriter(new FileStream(JournalPath, FileMode.Create, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
    }

    /// <summary>Read a journal file back (for replay).</summary>
    public static IEnumerable<JournalEntry> ReadJournal(string path)
    {
        foreach (var line in File.ReadLines(path))
            if (!string.IsNullOrWhiteSpace(line)) yield return JournalEntry.FromJson(line);
    }

    public void Dispose()
    {
        _journal?.Dispose();
        _journal = null;
    }
}
