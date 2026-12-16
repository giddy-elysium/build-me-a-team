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
/// <remarks>
/// Saving takes a snapshot of the world in memory (the caller's thread, which must be the world's writer), then
/// writes it to disk in the background while play goes on. Until the new save is safely on disk, each command goes
/// into both journals: the old save's, and the new one's. If the write fails, the new journal is deleted and the old
/// save with its journal still reproduces the game. Background writes run one at a time, in the order asked.
/// </remarks>
public sealed class SavedGame : IDisposable
{
    public const string StartSlot = "start";

    readonly CareerStore _store;
    readonly object _gate = new();
    StreamWriter? _journal;
    // Journals of saves still being written, oldest first; each command goes to these as well.
    readonly List<(SaveMeta Meta, string Path, StreamWriter Writer)> _pending = [];
    Task _writes = Task.CompletedTask;

    SavedGame(CareerStore store, CareerInfo career, World world, SaveMeta meta, SimulationOptions? options)
    {
        _store = store;
        Career = career;
        Session = new GameSession(world, options);
        Session.CommandRecorded += Record;
        Session.AutosaveDue += w => { if (AutosaveEnabled) _ = BeginAutosave(); };
        BaseSave = meta;
        JournalPath = _store.JournalPath(Career.Id, meta.SaveId);
        _journal = OpenJournal(JournalPath);
    }

    public CareerInfo Career { get; }
    /// <summary>Where this career's saves live (the Saves page lists them).</summary>
    public CareerStore Store => _store;
    public string CareerFolder => _store.CareerDir(Career.Id);
    /// <summary>Weekly autosaves (on by default). Off, one journal covers all play since the last manual save.</summary>
    public bool AutosaveEnabled { get; set; } = true;
    public GameSession Session { get; }
    public World World => Session.World;
    /// <summary>The save the current journal starts from (the last save safely on disk).</summary>
    public SaveMeta BaseSave { get; private set; }
    public string JournalPath { get; private set; }
    /// <summary>Why the last autosave failed, if it did (the game carries on; the previous autosaves are intact).</summary>
    public string? LastAutosaveError { get; private set; }
    /// <summary>Test hook: runs in each background write after the file is verified, before the swap.</summary>
    internal Action? BeforeSwap { get; set; }
    /// <summary>Raised on a background thread when an autosave could not be written.</summary>
    public event Action<string>? AutosaveFailed;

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

    /// <summary>A manual save, in slot <c>manual-&lt;name&gt;</c>, waiting until it is on disk.</summary>
    public SaveMeta Save(string name) => BeginSave(name).GetAwaiter().GetResult();

    /// <summary>
    /// Snapshot the world now and write it to slot <c>manual-&lt;name&gt;</c> in the background. Call on the world's
    /// writer; the task completes when the save is on disk (or fails with the reason).
    /// </summary>
    public Task<SaveMeta> BeginSave(string name)
    {
        string slot = "manual-" + name;
        _store.SlotPath(Career.Id, slot); // check the name before taking a snapshot
        return Begin(slot);
    }

    /// <summary>Write the oldest of the three rotating autosaves, waiting until it is on disk. Null if it failed.</summary>
    public SaveMeta? Autosave() => BeginAutosave().GetAwaiter().GetResult();

    /// <summary>Snapshot the world now and write the next autosave in the background. Never throws: failures are reported.</summary>
    public async Task<SaveMeta?> BeginAutosave()
    {
        try
        {
            var meta = await Begin(slot: null).ConfigureAwait(false);
            LastAutosaveError = null;
            return meta;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SaveFormatException)
        {
            LastAutosaveError = e.Message;
            AutosaveFailed?.Invoke(e.Message);
            return null;
        }
    }

    /// <summary>Completes when every save asked for so far has been written (or has failed).</summary>
    public Task WhenSaved()
    {
        lock (_gate) return _writes;
    }

    Task<SaveMeta> Begin(string? slot)
    {
        var snapshot = _store.Snapshot(World);
        string path = _store.JournalPath(Career.Id, snapshot.Meta.SaveId);
        lock (_gate)
        {
            var entry = (snapshot.Meta, path, OpenJournal(path));
            _pending.Add(entry);
            var write = _writes.ContinueWith(_ => Write(entry, slot, snapshot), CancellationToken.None,
                TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
            _writes = write.ContinueWith(_ => { }, TaskScheduler.Default);
            return write;
        }
    }

    Task<SaveMeta> Write((SaveMeta Meta, string Path, StreamWriter Writer) entry, string? slot, SaveSnapshot snapshot)
    {
        try
        {
            var meta = _store.Commit(Career.Id, slot, snapshot, BeforeSwap);
            lock (_gate)
            {
                // The new save is on disk: its journal becomes the one that matters.
                _pending.Remove(entry);
                _journal?.Dispose();
                _journal = entry.Writer;
                BaseSave = meta;
                JournalPath = entry.Path;
            }
            return Task.FromResult(meta);
        }
        catch (Exception e)
        {
            lock (_gate)
            {
                _pending.Remove(entry);
                entry.Writer.Dispose();
                TryDelete(entry.Path);
            }
            return Task.FromException<SaveMeta>(e);
        }
        finally
        {
            snapshot.Dispose();
        }
    }

    void Record(JournalEntry e)
    {
        string line = e.ToJson();
        lock (_gate)
        {
            _journal?.WriteLine(line);
            foreach (var p in _pending) p.Writer.WriteLine(line);
        }
    }

    static StreamWriter OpenJournal(string path)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        return new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
    }

    static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { /* a stray journal is harmless: no save refers to it */ }
    }

    /// <summary>Read a journal file back (for replay).</summary>
    public static IEnumerable<JournalEntry> ReadJournal(string path)
    {
        foreach (var line in File.ReadLines(path))
            if (!string.IsNullOrWhiteSpace(line)) yield return JournalEntry.FromJson(line);
    }

    /// <summary>Waits for saves still being written, then closes the journals.</summary>
    public void Dispose()
    {
        WhenSaved().GetAwaiter().GetResult(); // never faults: each save's own task carries its failure
        lock (_gate)
        {
            _journal?.Dispose();
            _journal = null;
            foreach (var p in _pending) p.Writer.Dispose();
            _pending.Clear();
        }
    }
}
