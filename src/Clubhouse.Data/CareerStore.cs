using System.Text;
using System.Text.Json;
using Clubhouse.Core.Domain;

namespace Clubhouse.Data;

/// <summary>The contents of <c>career.json</c>.</summary>
public sealed record CareerInfo(string Id, string Name, DateTime CreatedUtc, string GameVersion, ulong Seed, string? ManagerName);

/// <summary>One save in a career's save list.</summary>
/// <param name="Recovered">The save was restored from its backup after an interrupted save; the text says what happened.</param>
/// <param name="Problem">Set when the save cannot be read; <see cref="Meta"/> is then null.</param>
public sealed record SaveSlot(string Name, string Path, SaveMeta? Meta, string? Recovered, string? Problem);

/// <summary>What recovery did when a career was opened.</summary>
public sealed record RecoveryReport(IReadOnlyList<string> DeletedTemporaryFiles, IReadOnlyList<string> RestoredSlots)
{
    public bool NothingToDo => DeletedTemporaryFiles.Count == 0 && RestoredSlots.Count == 0;
}

/// <summary>
/// Careers on disk: <c>&lt;root&gt;\careers\&lt;careerId&gt;\</c> with <c>career.json</c>, <c>saves\</c> and <c>logs\</c>.
/// Every way of listing or loading saves runs recovery first, so an interrupted save is repaired before anyone looks.
/// </summary>
public sealed class CareerStore(string root, Func<DateTime>? utcNow = null)
{
    public const int AutosaveSlots = 3;
    const string Ext = ".db";
    const string RecoveredMarker = ".recovered";
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    readonly Func<DateTime> _now = utcNow ?? (() => DateTime.UtcNow);

    // Slots being written in the background, by full path: recovery must not delete their temporary files, and the
    // next autosave must not pick them. Shared by every store in the process.
    static readonly HashSet<string> Writing = new(StringComparer.OrdinalIgnoreCase);

    static bool IsWriting(string slotPath) { lock (Writing) return Writing.Contains(Path.GetFullPath(slotPath)); }

    /// <summary><c>%LOCALAPPDATA%\Clubhouse</c>.</summary>
    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Clubhouse");

    public string Root { get; } = Path.GetFullPath(root);
    string CareersDir => Path.Combine(Root, "careers");
    public string CareerDir(string careerId) => Path.Combine(CareersDir, CheckName(careerId, nameof(careerId)));
    string SavesDir(string careerId) => Path.Combine(CareerDir(careerId), "saves");
    public string LogsDir(string careerId) => Path.Combine(CareerDir(careerId), "logs");
    public string SlotPath(string careerId, string slot) => Path.Combine(SavesDir(careerId), CheckName(slot, nameof(slot)) + Ext);
    public string JournalPath(string careerId, string saveId) => Path.Combine(LogsDir(careerId), $"commands-{CheckName(saveId, nameof(saveId))}.jsonl");

    internal DateTime Now() => _now();

    /// <summary>Create a career folder for a world. The world itself is written by the first save.</summary>
    public CareerInfo Create(string name, World world)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A career needs a name.", nameof(name));
        Directory.CreateDirectory(CareersDir);
        string baseId = Slug(name), id = baseId;
        for (int n = 2; Directory.Exists(Path.Combine(CareersDir, id)); n++) id = $"{baseId}-{n}";
        var info = new CareerInfo(id, name.Trim(), _now(), SaveFile.GameVersion, world.Seed,
            world.Career is { } c ? world.Manager(c.Manager).Name : null);
        Directory.CreateDirectory(SavesDir(id));
        Directory.CreateDirectory(LogsDir(id));
        File.WriteAllText(Path.Combine(CareerDir(id), "career.json"), JsonSerializer.Serialize(info, Json));
        return info;
    }

    public IReadOnlyList<CareerInfo> Careers()
    {
        if (!Directory.Exists(CareersDir)) return [];
        var list = new List<CareerInfo>();
        foreach (var dir in Directory.GetDirectories(CareersDir).Order(StringComparer.Ordinal))
        {
            string file = Path.Combine(dir, "career.json");
            if (!File.Exists(file)) continue;
            try { if (JsonSerializer.Deserialize<CareerInfo>(File.ReadAllText(file), Json) is { } info) list.Add(info); }
            catch (JsonException) { /* not a career folder we can read; leave it alone */ }
        }
        return list;
    }

    public CareerInfo Career(string careerId)
        => JsonSerializer.Deserialize<CareerInfo>(File.ReadAllText(Path.Combine(CareerDir(careerId), "career.json")), Json)
           ?? throw new SaveFormatException($"career.json of {careerId} is empty.");

    /// <summary>The career's saves, newest first, after recovery.</summary>
    public IReadOnlyList<SaveSlot> Saves(string careerId)
    {
        Recover(careerId);
        var slots = new List<SaveSlot>();
        foreach (var path in Directory.GetFiles(SavesDir(careerId), "*" + Ext))
            if (ReadSlot(path) is { } slot) slots.Add(slot);
        return [.. slots.OrderByDescending(s => s.Meta?.SavedAtUtc ?? DateTime.MinValue).ThenBy(s => s.Name, StringComparer.Ordinal)];
    }

    /// <summary>
    /// One entry of the save list, or null if a background save is swapping a new file into the slot right now: for a
    /// moment the file is missing or cannot be opened, and the next look at the list shows it.
    /// </summary>
    internal static SaveSlot? ReadSlot(string path, bool retried = false)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        string? recovered = null;
        try
        {
            recovered = File.Exists(path + RecoveredMarker) ? File.ReadAllText(path + RecoveredMarker) : null;
            return new SaveSlot(name, path, SaveFile.ReadMeta(path), recovered, null);
        }
        catch (SaveFormatException e) { return new SaveSlot(name, path, null, recovered, e.Message); }
        catch (Exception e) when (e is IOException or Microsoft.Data.Sqlite.SqliteException && !retried)
        {
            if (IsWriting(path) || !File.Exists(path)) return null;
            return ReadSlot(path, retried: true); // the swap may have finished just now
        }
    }

    /// <summary>
    /// Repair what an interrupted save can leave behind: delete <c>*.tmp</c>; if a save is missing or unreadable and
    /// its <c>.bak</c> is readable, restore the backup (a damaged file is kept as <c>.damaged</c>) and mark the slot recovered.
    /// </summary>
    public RecoveryReport Recover(string careerId)
    {
        string dir = SavesDir(careerId);
        Directory.CreateDirectory(dir);
        var deleted = new List<string>();
        var restored = new List<string>();
        foreach (var tmp in Directory.GetFiles(dir, "*" + Ext + ".tmp"))
        {
            if (IsWriting(tmp[..^".tmp".Length])) continue;
            File.Delete(tmp);
            deleted.Add(Path.GetFileName(tmp));
        }
        foreach (var bak in Directory.GetFiles(dir, "*" + Ext + ".bak"))
        {
            string slot = bak[..^".bak".Length];
            if (IsWriting(slot)) continue;
            bool missing = !File.Exists(slot);
            if (!missing && Readable(slot)) continue;
            if (!Readable(bak)) continue;
            if (!missing) File.Move(slot, slot + ".damaged", overwrite: true);
            File.Copy(bak, slot);
            string why = missing
                ? "The last save of this slot was interrupted; the previous save was restored."
                : "This save was damaged; the previous save was restored (the damaged file is kept as .damaged).";
            File.WriteAllText(slot + RecoveredMarker, why);
            restored.Add(Path.GetFileNameWithoutExtension(slot));
        }
        return new RecoveryReport(deleted, restored);
    }

    static bool Readable(string path)
    {
        try { SaveFile.ReadMeta(path); return true; }
        catch (SaveFormatException) { return false; }
    }

    /// <summary>Save the world into a named slot (manual saves are <c>manual-&lt;name&gt;</c>).</summary>
    public SaveMeta Save(string careerId, string slot, World world, Action? beforeSwap = null)
    {
        using var snapshot = Snapshot(world);
        return Commit(careerId, slot, snapshot, beforeSwap);
    }

    /// <summary>Build a save of the world in memory, with a new save id (see <see cref="SaveFile.Snapshot"/>).</summary>
    public SaveSnapshot Snapshot(World world, SaveTimings? timings = null) => SaveFile.Snapshot(world, NewSaveId(), _now(), timings);

    /// <summary>Write a snapshot into a slot. Safe to run in the background: recovery leaves the slot alone meanwhile.</summary>
    /// <param name="slot">The slot, or null for the next autosave slot (chosen when the write starts).</param>
    public SaveMeta Commit(string careerId, string? slot, SaveSnapshot snapshot, Action? beforeSwap = null)
    {
        string path;
        lock (Writing)
        {
            path = Path.GetFullPath(SlotPath(careerId, slot ?? NextAutosaveSlot(careerId)));
            if (!Writing.Add(path)) throw new IOException($"{Path.GetFileName(path)} is already being saved.");
        }
        try
        {
            Recover(careerId);
            var meta = SaveFile.Commit(snapshot, path, beforeSwap);
            if (File.Exists(path + RecoveredMarker)) File.Delete(path + RecoveredMarker);
            return meta;
        }
        finally
        {
            lock (Writing) Writing.Remove(path);
        }
    }

    /// <summary>The slot the next autosave writes: an empty one, otherwise the oldest.</summary>
    public string NextAutosaveSlot(string careerId)
    {
        var existing = Enumerable.Range(1, AutosaveSlots).Select(i => $"autosave-{i}").ToList();
        existing.RemoveAll(s => IsWriting(SlotPath(careerId, s)));
        foreach (var slot in existing) if (!File.Exists(SlotPath(careerId, slot))) return slot;
        return existing.OrderBy(s => SavedAt(SlotPath(careerId, s))).ThenBy(s => s, StringComparer.Ordinal).First();
    }

    static DateTime SavedAt(string path)
    {
        try { return SaveFile.ReadMeta(path).SavedAtUtc; }
        catch (SaveFormatException) { return DateTime.MinValue; }
    }

    public (World World, SaveMeta Meta) Load(string careerId, string slot)
    {
        Recover(careerId);
        return SaveFile.Read(SlotPath(careerId, slot));
    }

    static string NewSaveId() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>Career, slot and save names become file names: letters, digits, '-' and '_' only.</summary>
    static string CheckName(string name, string param)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 64 || !name.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))
            throw new ArgumentException($"'{name}' is not a valid name: use letters, digits, '-' and '_' (up to 64).", param);
        return name;
    }

    static string Slug(string name)
    {
        var sb = new StringBuilder();
        foreach (char ch in name.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch)) sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
            if (sb.Length >= 40) break;
        }
        string s = sb.ToString().Trim('-');
        return s.Length == 0 ? "career" : s;
    }
}
