using System.Security.Cryptography;
using Clubhouse.Core.Careers;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Sessions;
using Clubhouse.Core.Simulation;
using Clubhouse.Data;
using Microsoft.Data.Sqlite;

namespace Clubhouse.Tests;

/// <summary>A folder under the system temp directory, deleted afterwards.</summary>
internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "clubhouse-tests", Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Given/When/Then acceptance criteria covered by slice S2: saves, recovery, replay and schema versions (IDs match the wiki).</summary>
public class PersistenceTests
{
    /// <summary>
    /// A world in mid-season with a player career and a bit of everything: played matches with events, transfers,
    /// loans, a stand under construction, inbox decisions, a chosen line-up and a custom tactic.
    /// </summary>
    internal static World BusyWorld()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        Delegates.SetDelegation(w, Department.Recruitment, DelegationMode.AskMe);
        club.Tactic = new Tactic(Formation.F433, Pressing.High, Tempo.Fast, DefensiveLine.High);
        (club.KitPrimary, club.KitSecondary) = (0x123456, 0xABCDEF);
        club.Balance += 10_000_000;
        Assert.True(Stadium.Expand(w, club.Id, StandSide.North, 1_000).Ok);
        sim.AdvanceTo(new DateOnly(2026, 10, 20));
        var squad = w.Squad(club.Id).Where(p => p.IsAvailable(w.Date)).ToList();
        var xi = squad.Where(p => p.Position == Position.GK).Take(1).Concat(squad.Where(p => p.Position != Position.GK).Take(10)).Select(p => p.Id).ToList();
        Assert.True(Delegates.SetSelection(w, xi, squad.Where(p => !xi.Contains(p.Id)).Take(5).Select(p => p.Id).ToList()).Ok);
        sim.AdvanceTo(new DateOnly(2027, 2, 10));
        Assert.NotEmpty(w.Transfers);
        Assert.Contains(w.Fixtures, f => f.Result is not null);
        Assert.NotEmpty(w.Career!.Inbox);
        return w;
    }

    static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    // ---------------------------------------------------------------- AC-24

    [Fact(DisplayName = "AC-24 Save and load round-trip: same hash, same fields, same future")]
    public void AC24_round_trip()
    {
        using var dir = new TempDir();
        // Given a world in the middle of a season
        var w = BusyWorld();
        // When it is saved and loaded
        var meta = SaveFile.Write(w, dir.File("slot.db"), "test", new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc));
        var (loaded, readMeta) = SaveFile.Read(dir.File("slot.db"));

        // Then the world hash is identical
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        Assert.Equal(meta, readMeta);
        Assert.Equal(meta.WorldHash, loaded.ComputeHash());
        // and every field of every object matches
        Assert.Null(WorldComparer.FirstDifference(w, loaded));
        // and both worlds go on to simulate the same next 60 days
        var simA = new GameSimulator(w);
        var simB = new GameSimulator(loaded);
        for (int day = 0; day < 60; day++)
        {
            simA.AdvanceDay(); simB.AdvanceDay();
            Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        }
    }

    [Fact(DisplayName = "AC-24 A new career round-trips before any match is played")]
    public void AC24_new_world_round_trip()
    {
        using var dir = new TempDir();
        var w = WorldGenerator.Generate(77);
        SaveFile.Write(w, dir.File("new.db"), "new", DateTime.UnixEpoch);
        var (loaded, meta) = SaveFile.Read(dir.File("new.db"));
        Assert.Null(WorldComparer.FirstDifference(w, loaded));
        Assert.Null(meta.ManagerName);
        Assert.Equal(w.Date, meta.GameDate);
    }

    [Fact(DisplayName = "Kits: every club has a readable kit, and a save from before kits gets the kits its seed gives")]
    public void Kits_round_trip_and_old_saves()
    {
        using var dir = new TempDir();
        var w = WorldGenerator.Generate(77);
        Assert.All(w.Clubs, c => Assert.True(Kits.Contrast(c.KitPrimary, c.KitSecondary) >= 2.2, c.Name));
        Assert.True(w.Clubs.Select(c => c.KitPrimary).Distinct().Count() >= 8);
        Assert.Equal(Kits.For(77, new ClubId(5)), (w.Clubs[5].KitPrimary, w.Clubs[5].KitSecondary));

        // A save written before kits: no club_kit table
        SaveFile.Write(w, dir.File("old.db"), "old", DateTime.UnixEpoch);
        using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dir.File("old.db"), Pooling = false }.ToString()))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DROP TABLE club_kit";
            cmd.ExecuteNonQuery();
        }
        var loaded = SaveFile.Read(dir.File("old.db")).World;
        Assert.Null(WorldComparer.FirstDifference(w, loaded));
    }

    [Fact(DisplayName = "The field-by-field comparison reports the first difference")]
    public void Comparer_finds_differences()
    {
        using var dir = new TempDir();
        var w = BusyWorld();
        SaveFile.Write(w, dir.File("c.db"), "c", DateTime.UnixEpoch);
        var loaded = SaveFile.Read(dir.File("c.db")).World;
        var p = loaded.ActivePlayers.First(p => p.Club is null || p.Id.Value > 100);
        p.FreeAgentSince = new DateOnly(2001, 1, 1);
        Assert.Contains($"Players[{p.Id.Value}].FreeAgentSince", WorldComparer.FirstDifference(w, loaded), StringComparison.Ordinal);
        loaded = SaveFile.Read(dir.File("c.db")).World;
        loaded.Career!.DepartmentLog.RemoveAt(0);
        Assert.Contains("DepartmentLog", WorldComparer.FirstDifference(w, loaded), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "The world hash changes when any saved value changes")]
    public void Hash_covers_saved_state()
    {
        var w = BusyWorld();
        ulong before = w.ComputeHash();
        var p = w.ActivePlayers.First();
        p.Potential += 0.5;
        Assert.NotEqual(before, w.ComputeHash());
        p.Potential -= 0.5;
        Assert.Equal(before, w.ComputeHash());
        w.Career!.Inbox[0].Read = !w.Career.Inbox[0].Read;
        Assert.NotEqual(before, w.ComputeHash());
    }

    // ---------------------------------------------------------------- AC-25

    [Fact(DisplayName = "AC-25 Interrupted save: the previous save loads, the tmp file is removed, the list shows recovery")]
    public void AC25_interrupted_save_recovery()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        var (w, sim, _) = TestWorlds.WithCareer();
        var career = store.Create("Recovery", w);
        store.Save(career.Id, "manual-a", w);
        ulong first = w.ComputeHash();
        sim.AdvanceDays(10);
        store.Save(career.Id, "manual-a", w);   // now there is a .bak holding the first save
        string slot = store.SlotPath(career.Id, "manual-a");
        Assert.True(File.Exists(slot + ".bak"));

        // Given a save interrupted after the temporary file was written but before the swap completed
        File.Copy(slot, slot + ".tmp");
        File.Delete(slot);

        // When the game starts and lists the career's saves
        var saves = store.Saves(career.Id);

        // Then the previous save loads intact, the tmp file is cleaned up, and the save list shows the recovery
        Assert.False(File.Exists(slot + ".tmp"));
        var entry = Assert.Single(saves);
        Assert.NotNull(entry.Recovered);
        Assert.Null(entry.Problem);
        var (loaded, _) = store.Load(career.Id, "manual-a");
        Assert.Equal(first, loaded.ComputeHash());

        // and the next successful save of the slot clears the recovery mark
        store.Save(career.Id, "manual-a", loaded);
        Assert.Null(store.Saves(career.Id).Single().Recovered);
    }

    [Fact(DisplayName = "AC-25 A truncated tmp file is deleted and the save it was replacing is untouched")]
    public void AC25_truncated_tmp()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        var w = WorldGenerator.Generate(5);
        var career = store.Create("Truncated", w);
        store.Save(career.Id, "manual-x", w);
        string slot = store.SlotPath(career.Id, "manual-x");
        string sha = Sha(slot);
        var bytes = File.ReadAllBytes(slot);
        File.WriteAllBytes(slot + ".tmp", bytes[..(bytes.Length / 3)]);

        var report = store.Recover(career.Id);

        Assert.Equal(["manual-x.db.tmp"], report.DeletedTemporaryFiles);
        Assert.Empty(report.RestoredSlots);
        Assert.Equal(sha, Sha(slot));
        Assert.Equal(w.ComputeHash(), store.Load(career.Id, "manual-x").World.ComputeHash());
        Assert.True(store.Recover(career.Id).NothingToDo);
    }

    [Fact(DisplayName = "AC-25 A damaged save is replaced by its backup and kept aside")]
    public void AC25_damaged_save_restored_from_backup()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        var (w, sim) = TestWorlds.New(9);
        var career = store.Create("Damaged", w);
        store.Save(career.Id, "autosave-1", w);
        ulong first = w.ComputeHash();
        sim.AdvanceDays(3);
        store.Save(career.Id, "autosave-1", w);
        string slot = store.SlotPath(career.Id, "autosave-1");
        File.WriteAllBytes(slot, [1, 2, 3, 4]);

        var report = store.Recover(career.Id);

        Assert.Equal(["autosave-1"], report.RestoredSlots);
        Assert.True(File.Exists(slot + ".damaged"));
        Assert.Equal(first, store.Load(career.Id, "autosave-1").World.ComputeHash());
    }

    [Fact(DisplayName = "AC-25 A save that fails before the swap leaves the previous save as it was")]
    public void AC25_failure_before_swap()
    {
        using var dir = new TempDir();
        var (w, sim) = TestWorlds.New(11);
        string slot = dir.File("slot.db");
        SaveFile.Write(w, slot, "one", DateTime.UnixEpoch);
        string sha = Sha(slot);
        sim.AdvanceDays(5);

        Assert.Throws<IOException>(() => SaveFile.Write(w, slot, "two", DateTime.UnixEpoch, beforeSwap: () => throw new IOException("power cut")));

        Assert.Equal(sha, Sha(slot));
        Assert.False(File.Exists(slot + ".tmp"));
        Assert.Equal("one", SaveFile.ReadMeta(slot).SaveId);
    }

    // ---------------------------------------------------------------- AC-26

    /// <summary>Play a short career through a <see cref="SavedGame"/>, recording the world hash after every day.</summary>
    static (SavedGame Game, List<ulong> Hashes) PlayCareer(CareerStore store, bool autosave)
    {
        var world = WorldGenerator.Generate(1234);
        var game = SavedGame.New(store, "Replay test", world);
        game.AutosaveEnabled = autosave;
        var hashes = new List<ulong>();
        game.Session.Simulator.DayAdvanced += () => hashes.Add(world.ComputeHash());
        var s = game.Session;
        var club = world.Competitions[1].Clubs[0];
        Assert.True(s.Execute(new StartCareer(club.Value)).Ok);
        s.Execute(new SetDelegation(Department.Recruitment, DelegationMode.AskMe, 2_000_000));
        s.Execute(new SetTactic(Formation.F4231, Pressing.High, Tempo.Normal, DefensiveLine.Normal));
        s.Execute(new AdvanceDays(20));
        var end = new DateOnly(2026, 12, 1);
        while (world.Date < end)
        {
            s.Continue(end.DayNumber - world.Date.DayNumber);
            foreach (var d in world.Career!.PendingDecisions.ToList())
                s.Execute(new ResolveDecision(d.Id, Approve: d.Id % 2 == 0));
        }
        return (game, hashes);
    }

    [Fact(DisplayName = "AC-26 Determinism: the same save and journal replay to the same hash every day, twice")]
    public void AC26_replay_is_deterministic()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        // Given a career played from its first save, with every command in the journal
        var (game, original) = PlayCareer(store, autosave: false);
        string journal = game.JournalPath;
        ulong final = game.World.ComputeHash();
        game.Dispose();
        Assert.True(original.Count > 100);

        // When the journal is replayed twice on that save
        List<ulong> Replay()
        {
            var (world, _) = store.Load(game.Career.Id, SavedGame.StartSlot);
            var hashes = new List<ulong>();
            new GameSession(world).Replay(SavedGame.ReadJournal(journal), w => hashes.Add(w.ComputeHash()));
            Assert.Equal(final, world.ComputeHash());
            return hashes;
        }
        var first = Replay();
        var second = Replay();

        // Then every daily world hash matches, and matches the original play
        Assert.Equal(original, first);
        Assert.Equal(first, second);
    }

    [Fact(DisplayName = "AC-26 Autosaves rotate, and each autosave's journal replays to the next save")]
    public async Task AC26_autosave_journals_chain()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        var (game, _) = PlayCareer(store, autosave: true);
        // Autosaves are written in the background. Wait for them, so the newest save and its journal are the ones
        // read below; on a slow machine later autosaves could otherwise rotate over the slot read here.
        await game.WhenSaved();
        string careerId = game.Career.Id;
        ulong final = game.World.ComputeHash();
        string lastJournal = game.JournalPath;
        var baseSave = game.BaseSave;
        game.Dispose();

        // Three rotating autosaves plus the start save
        var saves = store.Saves(careerId);
        Assert.Equal(["autosave-1", "autosave-2", "autosave-3", "start"], saves.Select(s => s.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.All(saves, s => Assert.Null(s.Problem));

        // The latest autosave plus its journal reproduces the final world
        var slot = saves.Single(s => s.Meta!.SaveId == baseSave.SaveId);
        var (world, _) = store.Load(careerId, slot.Name);
        new GameSession(world).Replay(SavedGame.ReadJournal(lastJournal));
        Assert.Equal(final, world.ComputeHash());
    }

    [Fact(DisplayName = "Replay refuses a journal that does not belong to the save")]
    public void Replay_refuses_foreign_journal()
    {
        var w = WorldGenerator.Generate(3);
        var entries = new[] { new JournalEntry(w.Date.AddDays(5), new AdvanceDays(1)) };
        var ex = Assert.Throws<InvalidOperationException>(() => new GameSession(w).Replay(entries));
        Assert.Contains("does not belong", ex.Message, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- AC-27

    [Fact(DisplayName = "AC-27 A save from a newer version is refused with a clear message and left unchanged")]
    public void AC27_newer_schema_refused()
    {
        using var dir = new TempDir();
        string path = dir.File("future.db");
        SaveFile.Write(WorldGenerator.Generate(4), path, "future", DateTime.UnixEpoch);
        // Given a save with a newer schema version than the game supports
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"PRAGMA user_version={SaveFile.SchemaVersion + 1};";
            cmd.ExecuteNonQuery();
        }
        string sha = Sha(path);

        // When it is loaded
        var ex = Assert.Throws<SaveFormatException>(() => SaveFile.Read(path));

        // Then it is refused with a clear message, and the file is not modified
        Assert.Contains("newer version", ex.Message, StringComparison.Ordinal);
        Assert.Equal(sha, Sha(path));
        Assert.False(File.Exists(path + "-journal"));
    }

    [Fact(DisplayName = "Files that are not saves are refused with a message")]
    public void Not_a_save()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("notes.db"), "hello");
        Assert.Throws<SaveFormatException>(() => SaveFile.Read(dir.File("notes.db")));
        using (var c = new SqliteConnection($"Data Source={dir.File("empty.db")};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "CREATE TABLE t(x);";
            cmd.ExecuteNonQuery();
        }
        Assert.Contains("not a Clubhouse save", Assert.Throws<SaveFormatException>(() => SaveFile.Read(dir.File("empty.db"))).Message, StringComparison.Ordinal);
        Assert.Throws<FileNotFoundException>(() => SaveFile.Read(dir.File("missing.db")));
    }

    // ---------------------------------------------------------------- AC-03 (save case)

    [Fact(DisplayName = "AC-03 Rollover, save, load, rollover again: the same world, nothing applied twice")]
    public void AC03_rollover_save_load_rollover()
    {
        using var dir = new TempDir();
        // Given a finished season that has rolled over once
        var (w, sim) = TestWorlds.AtSeasonEnd();
        sim.AdvanceDay();
        ulong once = w.ComputeHash();
        int txns = w.Finance.Count, fixtures = w.Fixtures.Count;

        // When it is saved, loaded, and the rollover runs again
        SaveFile.Write(w, dir.File("rollover.db"), "r", DateTime.UnixEpoch);
        var (loaded, _) = SaveFile.Read(dir.File("rollover.db"));
        SeasonRollover.Run(loaded);

        // Then the world is identical, with no duplicate payments, fixtures or movements
        Assert.Equal(once, loaded.ComputeHash());
        Assert.Equal(txns, loaded.Finance.Count);
        Assert.Equal(fixtures, loaded.Fixtures.Count);
    }

    // ---------------------------------------------------------------- careers

    [Fact(DisplayName = "Several careers live side by side, each with its own saves")]
    public void Multiple_careers()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path, () => new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc));
        using var a = SavedGame.New(store, "My Career", WorldGenerator.Generate(1));
        using var b = SavedGame.New(store, "My Career", WorldGenerator.Generate(2));
        Assert.Equal(["my-career", "my-career-2"], store.Careers().Select(c => c.Id).ToArray());
        Assert.Equal(2UL, store.Career("my-career-2").Seed);

        b.Session.Execute(new AdvanceDays(3));
        var meta = b.Save("before-derby");
        Assert.Single(store.Saves(a.Career.Id));
        Assert.Equal(["manual-before-derby", "start"], store.Saves(b.Career.Id).Select(s => s.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(b.World.Date, meta.GameDate);
        Assert.EndsWith($"commands-{meta.SaveId}.jsonl", b.JournalPath, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Autosave writes the oldest of three slots")]
    public void Autosave_rotation()
    {
        using var dir = new TempDir();
        var clock = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var store = new CareerStore(dir.Path, () => clock = clock.AddMinutes(1));
        using var game = SavedGame.New(store, "Rotation", WorldGenerator.Generate(8));
        var slots = new List<string>();
        for (int i = 0; i < 5; i++)
        {
            string next = store.NextAutosaveSlot(game.Career.Id);
            Assert.NotNull(game.Autosave());
            slots.Add(next);
        }
        Assert.Equal(["autosave-1", "autosave-2", "autosave-3", "autosave-1", "autosave-2"], slots);
        Assert.Null(game.LastAutosaveError);
    }

    [Fact(DisplayName = "The save list leaves out a slot while a background save swaps its new file in, instead of failing")]
    public void Save_list_during_swap()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        var (w, sim, _) = TestWorlds.WithCareer();
        var career = store.Create("Swap", w);
        store.Save(career.Id, "manual-a", w);
        store.Save(career.Id, "manual-b", w);
        string slot = store.SlotPath(career.Id, "manual-a");
        sim.AdvanceDays(3);

        IReadOnlyList<SaveSlot>? locked = null;
        SaveSlot? missing = new("x", slot, null, null, null);
        using var snapshot = store.Snapshot(w);
        var meta = store.Commit(career.Id, "manual-a", snapshot, beforeSwap: () =>
        {
            // The swap replaces the file: for a moment it cannot be opened, then it is not there at all.
            using (new FileStream(slot, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                locked = store.Saves(career.Id);
            File.Delete(slot);
            missing = CareerStore.ReadSlot(slot);
        });

        Assert.NotNull(locked);
        Assert.All(locked, s => Assert.Null(s.Problem));
        Assert.Contains(locked, s => s.Name == "manual-b");
        Assert.Null(missing);
        Assert.Equal(meta.SaveId, store.Saves(career.Id).Single(s => s.Name == "manual-a").Meta!.SaveId);
    }

    [Fact(DisplayName = "Career and slot names cannot leave the career folder")]
    public void Names_are_checked()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        Assert.Throws<ArgumentException>(() => store.SlotPath("x", "../escape"));
        Assert.Throws<ArgumentException>(() => store.CareerDir("..\\other"));
        Assert.Throws<ArgumentException>(() => store.Create("  ", WorldGenerator.Generate(1)));
        Assert.Equal("career", store.Create("!!!", WorldGenerator.Generate(1)).Id);
        Assert.Empty(new CareerStore(dir.File("nothing-here")).Careers());
    }
}
