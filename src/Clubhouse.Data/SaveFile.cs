using System.Globalization;
using System.Text.Json;
using Clubhouse.Core.Competition;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Microsoft.Data.Sqlite;

namespace Clubhouse.Data;

/// <summary>The save file could not be used: a newer schema, a damaged file, or not a save at all.</summary>
public sealed class SaveFormatException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Where the time of one save went (milliseconds), for the benchmark.</summary>
public sealed class SaveTimings
{
    /// <summary>Building the save in memory (<see cref="Rows"/>, <see cref="Commit"/>): the only part the game waits for.</summary>
    public double Rows, Commit;
    /// <summary>Writing it to disk, checking it and swapping it in: done in the background while the game goes on.</summary>
    public double Write, Check, Verify, Swap;
    public double Snapshot => Rows + Commit;
    public double Total => Rows + Commit + Write + Check + Verify + Swap;
    public override string ToString() => FormattableString.Invariant(
        $"snapshot {Snapshot:0} (rows {Rows:0}, commit {Commit:0}); background {Write + Check + Verify + Swap:0} (write {Write:0}, integrity {Check:0}, verify {Verify:0}, swap {Swap:0}) ms");
}

/// <summary>
/// A save built in memory: an in-memory SQLite database holding the world as it was when the snapshot was taken.
/// Taking one is the only part of saving that has to happen while nothing changes the world; writing it to disk
/// (<see cref="SaveFile.Commit"/>) can then run on any thread while the game carries on.
/// </summary>
public sealed class SaveSnapshot : IDisposable
{
    internal SaveSnapshot(SqliteConnection memory, SaveMeta meta, SaveTimings? timings)
    {
        Memory = memory;
        Meta = meta;
        Timings = timings;
    }

    internal SqliteConnection Memory { get; }
    internal SaveTimings? Timings { get; }
    public SaveMeta Meta { get; }
    public void Dispose() => Memory.Dispose();
}
/// <summary>What the save list shows about a save without loading the world.</summary>
public sealed record SaveMeta(
    int SchemaVersion, string GameVersion, string SaveId, ulong WorldHash, ulong Seed, DateOnly GameDate,
    DateTime SavedAtUtc, string? ManagerName, string? ClubName);

/// <summary>
/// Reads and writes one save file. A write never damages the previous save: it goes to <c>*.tmp</c>, is checked
/// (SQLite integrity check, then loaded back and its world hash compared), and only then swapped in with
/// <see cref="File.Replace(string, string, string?)"/>, which keeps the old file as <c>*.bak</c>.
/// </summary>
public static class SaveFile
{
    public static int SchemaVersion => SaveSchema.Version;

    /// <summary>The game build writing saves (from the assembly's informational version).</summary>
    public static string GameVersion { get; } =
        typeof(SaveFile).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "0.0.0";

    static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    /// <summary>Write the world to <paramref name="path"/> safely. Returns the metadata written.</summary>
    /// <param name="beforeSwap">Test hook: runs after the temporary file is complete and verified, before the swap.</param>
    /// <param name="timings">Filled with the time each step took, when given.</param>
    public static SaveMeta Write(World world, string path, string saveId, DateTime savedAtUtc, Action? beforeSwap = null, SaveTimings? timings = null)
    {
        using var snapshot = Snapshot(world, saveId, savedAtUtc, timings);
        return Commit(snapshot, path, beforeSwap);
    }

    /// <summary>
    /// Build the save in memory. The world must not change meanwhile (run it on the game's worker); afterwards it
    /// may, because the snapshot holds its own copy.
    /// </summary>
    public static SaveSnapshot Snapshot(World world, string saveId, DateTime savedAtUtc, SaveTimings? timings = null)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        ulong hash = world.ComputeHash();
        var meta = new SaveMeta(SaveSchema.Version, GameVersion, saveId, hash, world.Seed, world.Date, savedAtUtc,
            world.Career is { } c ? world.Manager(c.Manager).Name : null,
            world.Career?.Club is { } club ? world.Club(club).Name : null);
        var conn = Sql.Open(":memory:", SqliteOpenMode.Memory);
        try
        {
            Sql.Exec(conn, "PRAGMA page_size=8192;");
            Sql.Exec(conn, $"PRAGMA user_version={SaveSchema.Version};");
            using (var tx = conn.BeginTransaction())
            {
                Sql.Exec(conn, SaveSchema.Create, tx);
                Sql.Exec(conn, SaveSchema.InfraChange, tx);
                Sql.Exec(conn, SaveSchema.StandSection, tx);
                Sql.Exec(conn, SaveSchema.GroundFeature, tx);
                Sql.Exec(conn, SaveSchema.Heritage, tx);
                Sql.Exec(conn, SaveSchema.Facility, tx);
                Sql.Exec(conn, SaveSchema.FacilityCare, tx);
                Sql.Exec(conn, SaveSchema.GroundIssue, tx);
                Sql.Exec(conn, SaveSchema.Estate, tx);
                Sql.Exec(conn, SaveSchema.Land, tx);
                Sql.Exec(conn, SaveSchema.EstateBuilding, tx);
                Sql.Exec(conn, SaveSchema.TrainingGround, tx);
                Sql.Exec(conn, SaveSchema.SeasonSnapshot, tx);
                Sql.Exec(conn, SaveSchema.CampusPlot, tx);
                WriteWorld(conn, tx, world, meta);
                Sql.Exec(conn, SaveSchema.Indexes, tx);
                if (timings is not null) { timings.Rows = sw.Elapsed.TotalMilliseconds; sw.Restart(); }
                tx.Commit();
                if (timings is not null) timings.Commit = sw.Elapsed.TotalMilliseconds;
            }
            return new SaveSnapshot(conn, meta, timings);
        }
        catch
        {
            conn.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Write a snapshot to <paramref name="path"/>: copy it to <c>*.tmp</c>, run SQLite's integrity check, load it back
    /// and compare its world hash with the snapshot's, and only then swap it in. Safe to run off the game's worker.
    /// </summary>
    /// <param name="beforeSwap">Test hook: runs after the temporary file is complete and verified, before the swap.</param>
    public static SaveMeta Commit(SaveSnapshot snapshot, string path, Action? beforeSwap = null)
    {
        var timings = snapshot.Timings;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        double Lap() { double ms = sw.Elapsed.TotalMilliseconds; sw.Restart(); return ms; }
        string full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string tmp = full + ".tmp";
        if (File.Exists(tmp)) File.Delete(tmp);
        try
        {
            // Everything happens on one connection: reopening a file that was just written costs hundreds of
            // milliseconds on Windows (it is scanned again), and SQLite already flushes the file to disk on commit.
            using (var conn = Sql.Open(tmp, SqliteOpenMode.ReadWriteCreate))
            {
                // The temporary file is thrown away if anything fails, so it needs no rollback journal.
                // synchronous=FULL: the copy returns only once the file is on disk, before the swap.
                Sql.Exec(conn, "PRAGMA journal_mode=OFF; PRAGMA synchronous=FULL; PRAGMA page_size=8192;");
                snapshot.Memory.BackupDatabase(conn);
                if (timings is not null) timings.Write = Lap();
                var check = Sql.Scalar(conn, "PRAGMA integrity_check;") as string;
                if (check != "ok") throw new SaveFormatException($"The new save failed SQLite's integrity check: {check}");
                if (timings is not null) timings.Check = Lap();
                if (ReadWorld(conn, ReadMeta(conn)).ComputeHash() != snapshot.Meta.WorldHash)
                    throw new SaveFormatException("The new save does not load back to the same world. The previous save is unchanged.");
                if (timings is not null) timings.Verify = Lap();
            }

            beforeSwap?.Invoke();
            if (File.Exists(full)) File.Replace(tmp, full, full + ".bak", ignoreMetadataErrors: true);
            else File.Move(tmp, full);
            if (timings is not null) timings.Swap = Lap();
            return snapshot.Meta;
        }
        catch
        {
            if (File.Exists(tmp)) File.Delete(tmp);
            throw;
        }
    }
    /// <summary>Read the metadata only (for the save list).</summary>
    public static SaveMeta ReadMeta(string path)
    {
        using var conn = OpenForRead(path);
        return ReadMeta(conn);
    }

    /// <summary>Load a save. Refuses saves from a newer game without touching the file.</summary>
    public static (World World, SaveMeta Meta) Read(string path)
    {
        using var conn = OpenForRead(path);
        var meta = ReadMeta(conn);
        try
        {
            return (ReadWorld(conn, meta), meta);
        }
        catch (Exception e) when (e is SqliteException or InvalidCastException or JsonException or KeyNotFoundException
                                    or ArgumentOutOfRangeException or EndOfStreamException or OverflowException)
        {
            throw new SaveFormatException($"The save {Path.GetFileName(path)} is damaged: {e.Message}", e);
        }
    }

    static SqliteConnection OpenForRead(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("No such save.", path);
        var conn = Sql.Open(path, SqliteOpenMode.ReadOnly);
        try
        {
            long version = (long)Sql.Scalar(conn, "PRAGMA user_version;")!;
            if (version > SaveSchema.Version)
                throw new SaveFormatException(
                    $"This save was made by a newer version of Clubhouse (save format {version}; this version reads up to {SaveSchema.Version}). Update the game to load it.");
            if (version < 1) throw new SaveFormatException($"{Path.GetFileName(path)} is not a Clubhouse save.");
            if (version == SaveSchema.Version) return conn;
            // An older save: bring a copy up to date in memory, and leave the file as it is.
            var upgraded = Migrations.Upgrade(conn, (int)version);
            conn.Dispose();
            return upgraded;
        }
        catch (Exception e)
        {
            // Close the file before reporting, or recovery could not move a damaged save aside.
            conn.Dispose();
            if (e is SqliteException) throw new SaveFormatException($"{Path.GetFileName(path)} cannot be opened: {e.Message}", e);
            throw;
        }
    }

    // ------------------------------------------------------------------ writing

    static void WriteWorld(SqliteConnection c, SqliteTransaction tx, World w, SaveMeta meta)
    {
        Inserter T(string table, int columns) => new(c, tx, table, columns);
        var inv = CultureInfo.InvariantCulture;

        using (var t = T("save_meta", 2))
        {
            t.Row("schema_version", meta.SchemaVersion.ToString(inv));
            t.Row("catalogue_version", Clubhouse.Core.Infrastructure.Catalogue.Current.Version.ToString(inv));
            t.Row("game_version", meta.GameVersion);
            t.Row("save_id", meta.SaveId);
            t.Row("saved_at", meta.SavedAtUtc.ToString("O", inv));
            t.Row("world_hash", meta.WorldHash.ToString("X16", inv));
            t.Row("seed", w.Seed.ToString(inv));
            t.Row("date", w.Date.ToString("yyyy-MM-dd", inv));
            t.Row("season_year", w.SeasonYear.ToString(inv));
            t.Row("next_fixture_id", w.FixtureIdCounter.ToString(inv));
            t.Row("managerless_club_days", w.ManagerlessClubDays.ToString(inv));
            t.Row("club_days", w.ClubDays.ToString(inv));
            t.Row("matches_pending", w.MatchesPending ? "1" : "0");
            t.Row("person_slots", w.Players.Count.ToString(inv));
            if (meta.ManagerName is { } m) t.Row("manager_name", m);
            if (meta.ClubName is { } cl) t.Row("club_name", cl);
        }
        using (var t = T("operation_ledger", 1)) foreach (var k in w.Ledger.Keys) t.Row(k);

        using (var t = T("competition", 7))
        using (var cc = T("competition_club", 3))
            foreach (var comp in w.Competitions)
            {
                t.Row(comp.Id.Value, comp.Name, comp.Tier, comp.Detail, comp.Level,
                      JsonSerializer.Serialize(comp.Rules, Json), JsonSerializer.Serialize(comp.Economics, Json));
                for (int i = 0; i < comp.Clubs.Count; i++) cc.Row(comp.Id.Value, i, comp.Clubs[i].Value);
            }
        using (var t = T("movement", 5))
            for (int i = 0; i < w.Movements.Count; i++)
            {
                var m = w.Movements[i];
                t.Row(i, m.Upper.Value, m.Lower.Value, m.Relegated, m.Promoted);
            }

        using (var t = T("club", 17))
        using (var kit = T("club_kit", 3))
        using (var staff = T("club_staff", 3))
        using (var stand = T("stand", 7))
        using (var section = T("stand_section", 6))
        using (var ground = T("ground_feature", 4))
        using (var facility = T("facility", 6))
        using (var care = T("facility_care", 3))
        using (var issue = T("ground_issue", 6))
        using (var estate = T("estate", 3))
        using (var land = T("land", 5))
        using (var talk = T("land_talk", 4))
        using (var building = T("estate_building", 8))
        using (var site = T("training_ground", 2))
        using (var plot = T("campus_plot", 4))
        using (var board = T("board", 18))
        using (var obj = T("board_objective", 7))
            foreach (var cl in w.Clubs)
            {
                t.Row(cl.Id.Value, cl.Name, cl.ShortName, cl.Competition.Value, cl.Reputation, cl.Balance, cl.WageBudget, cl.TransferBudget,
                      cl.Manager?.Value, cl.Tactic.Formation, cl.Tactic.Pressing, cl.Tactic.Tempo, cl.Tactic.Line,
                      cl.Caretaker?.Value, cl.VacantSince, cl.HireDecisionDate, cl.CurrentStint);
                kit.Row(cl.Id.Value, (long)cl.KitPrimary, (long)cl.KitSecondary);
                for (int r = 0; r < cl.StaffByRole.Length; r++)
                    if (cl.StaffByRole[r] is { } s) staff.Row(cl.Id.Value, r, s.Value);
                ground.Row(cl.Id.Value, cl.Ground.Floodlights, cl.Ground.Screens, cl.Ground.Exterior);
                care.Row(cl.Id.Value, (long)cl.Maintenance, cl.MaintenanceDelegated);
                estate.Row(cl.Id.Value, (long)cl.Setting, (long)Clubhouse.Core.Estate.EstateGenerator.Version);
                for (int i = 0; i < cl.Land.Count; i++) land.Row(cl.Id.Value, i, cl.Land[i].Parcel, cl.Land[i].Price, cl.Land[i].Bought);
                for (int i = 0; i < cl.LandTalks.Count; i++) talk.Row(cl.Id.Value, i, cl.LandTalks[i].Parcel, cl.LandTalks[i].Until);
                if (cl.TrainingGround is { } opened) site.Row(cl.Id.Value, opened);
                foreach (var cp in cl.Campus) plot.Row(cl.Id.Value, (long)cp.Site, cp.Plot, cp.Facility);
                for (int i = 0; i < cl.Buildings.Count; i++)
                {
                    var eb = cl.Buildings[i];
                    building.Row(cl.Id.Value, i, eb.Key, eb.X, eb.Y, eb.Turned, eb.Built, eb.Condition);
                }
                for (int i = 0; i < cl.GroundIssues.Count; i++)
                {
                    var g = cl.GroundIssues[i];
                    issue.Row(cl.Id.Value, i, g.Rule, g.Since, g.Deadline, g.Enforced);
                }
                for (int i = 0; i < cl.Facilities.Count; i++)
                {
                    var f = cl.Facilities[i];
                    facility.Row(cl.Id.Value, i, f.Key, f.Level, f.Condition, f.Built);
                }
                for (int i = 0; i < cl.Stands.Length; i++)
                {
                    var s = cl.Stands[i];
                    stand.Row(cl.Id.Value, i, s.Side, s.Condition, s.Status, s.ClosedSeats, s.Roof);
                    for (int k = 0; k < s.Sections.Count; k++)
                        section.Row(cl.Id.Value, i, k, s.Sections[k].Kind, s.Sections[k].Tier, s.Sections[k].Seats);
                }
                var b = cl.Board;
                board.Row(cl.Id.Value, (int)b.Ambition, (int)b.Patience, (int)b.Prudence, (int)b.Wealth, b.SquadRank, b.ExpectedPpg,
                          b.Confidence, b.Results, b.Finances, b.ObjectivesScore, b.MatchesInCharge, b.UltimatumMatchesLeft,
                          b.WarningSent, b.WageBillAtAppointment, b.WageWarningSent, b.WageBreachMonths, b.RecentPoints.ToArray());
                for (int i = 0; i < b.Objectives.Count; i++)
                {
                    var o = b.Objectives[i];
                    obj.Row(cl.Id.Value, i, o.Kind, o.Target, o.Importance, o.Text, o.Status);
                }
            }

        using (var person = T("person", 5))
        using (var player = T("player", 23))
        using (var manager = T("manager", 6))
        using (var staff = T("staff", 10))
            for (int id = 0; id < w.Players.Count; id++)
            {
                if (w.Players[id] is { } p)
                {
                    person.Row(id, PersonKind.Player, p.FirstName, p.LastName, p.BirthDate);
                    player.Row(id, p.Position, (int)p.Finishing, (int)p.Passing, (int)p.Tackling, (int)p.Pace, (int)p.Stamina,
                               (int)p.Positioning, (int)p.Goalkeeping, (int)p.Aggression, p.Potential, p.Fitness, p.Morale, p.InjuredUntil,
                               p.BanMatches, p.SeasonYellows, p.Retired, p.Club?.Value, p.FreeAgentSince, p.LoanId, p.Listed, p.Apps, p.Goals);
                }
                else if (w.Managers[id] is { } m)
                {
                    person.Row(id, PersonKind.Manager, m.FirstName, m.LastName, m.BirthDate);
                    manager.Row(id, m.Reputation, m.Club?.Value, m.UnemployedSince, m.Retired, m.IsHuman);
                }
                else if (w.Staff[id] is { } s)
                {
                    person.Row(id, PersonKind.Staff, s.FirstName, s.LastName, s.BirthDate);
                    staff.Row(id, s.Role, (int)s.Coaching, (int)s.Tactical, (int)s.Judging, (int)s.Medical, (int)s.Youth,
                              s.Club?.Value, s.UnemployedSince, s.Retired);
                }
            }

        using (var t = T("contract", 8))
            foreach (var k in w.Contracts)
                t.Row(k.Id.Value, k.Person.Value, k.Club.Value, k.Kind, k.Start, k.End, k.WeeklyWage, k.Status);
        using (var t = T("manager_stint", 13))
            for (int i = 0; i < w.Stints.Count; i++)
            {
                var s = w.Stints[i];
                t.Row(i, s.Manager.Value, s.Club.Value, s.Start, s.Tier, s.End, s.EndReason, s.EndDetail, s.Played, s.Won, s.Drawn, s.Lost, s.ExpectedPoints);
            }

        using (var t = T("fixture", 13))
            for (int i = 0; i < w.Fixtures.Count; i++)
            {
                var f = w.Fixtures[i];
                t.Row(i, f.Id.Value, f.Competition.Value, f.SeasonYear, f.Round, f.Date, f.Home.Value, f.Away.Value, f.Played,
                      f.HomeGoals, f.AwayGoals, f.Attendance, f.Result is { } r ? MatchCodec.Encode(r) : null);
            }
        using (var t = T("finance_chunk", 4))
            foreach (var (first, year, count, data) in FinanceCodec.Chunks(w.Finance)) t.Row(first, year, count, data);
        using (var t = T("honour", 5))
            for (int i = 0; i < w.Honours.Count; i++)
            {
                var x = w.Honours[i];
                t.Row(i, x.SeasonYear, x.Competition.Value, x.Club.Value, x.Kind);
            }
        using (var t = T("season_record", 5))
        using (var rows = T("season_table_row", 11))
            for (int i = 0; i < w.SeasonRecords.Count; i++)
            {
                var r = w.SeasonRecords[i];
                t.Row(i, r.SeasonYear, r.Competition.Value, r.TopScorer?.Value, r.TopScorerGoals);
                for (int j = 0; j < r.Table.Count; j++)
                {
                    var x = r.Table[j];
                    rows.Row(i, j, x.Club.Value, x.Position, x.Played, x.Won, x.Drawn, x.Lost, x.GoalsFor, x.GoalsAgainst, x.Points);
                }
            }
        using (var t = T("news", 2))
            for (int i = 0; i < w.News.Count; i++) t.Row(i, w.News[i]);

        using (var t = T("transfer", 9))
            for (int i = 0; i < w.Transfers.Count; i++)
            {
                var x = w.Transfers[i];
                t.Row(i, x.Id, x.Date, x.SeasonYear, x.Player.Value, x.From?.Value, x.To.Value, x.Fee, x.Kind);
            }
        using (var t = T("loan", 8))
            foreach (var l in w.Loans)
                t.Row(l.Id, l.Player.Value, l.Parent.Value, l.Borrower.Value, l.Start, l.End, l.WageShare, l.Active);
        using (var t = T("infra_change", 7))
            for (int i = 0; i < w.InfraChanges.Count; i++)
            {
                var x = w.InfraChanges[i];
                t.Row(i, x.Date, x.Club.Value, x.Stand, x.Kind, x.SeatsBefore, x.SeatsAfter);
            }
        using (var t = T("player_club_season", 9))
            for (int i = 0; i < w.PlayerRecords.Count; i++)
            {
                var x = w.PlayerRecords[i];
                t.Row(i, x.Player.Value, x.Club.Value, x.Season, x.Apps, x.Starts, x.Minutes, x.Goals, x.CleanSheets);
            }
        using (var t = T("heritage_item", 6))
            for (int i = 0; i < w.Heritage.Count; i++)
            {
                var x = w.Heritage[i];
                t.Row(i, x.Club.Value, x.Year, x.Kind, x.Text, x.BeforeSave);
            }
        using (var t = T("season_snapshot", 11))
            foreach (var x in w.SeasonSnapshots)
                t.Row(x.Season, x.Club.Value, x.Capacity, x.AverageCrowd, x.Reputation, x.InfrastructureValue, x.TrainingRating, x.AcademyRating,
                      x.Revenue, x.Facilities, x.Ground);
        using (var t = T("facility_project", 15))
            foreach (var p in w.Projects)
                t.Row(p.Id, p.Club.Value, p.Stand, p.Cost, p.AddedSeats, p.ClosedSeats, p.Start, p.End, p.Status, p.Work, p.Section, p.Facility, p.FacilityLevel,
                      p.Staged, p.Paid);

        if (w.Career is { } career) WriteCareer(c, tx, career);
    }

    static void WriteCareer(SqliteConnection c, SqliteTransaction tx, PlayerCareer career)
    {
        using (var t = new Inserter(c, tx, "career", 6))
            t.Row(1, career.Manager.Value, career.Club?.Value, career.NextInboxId, Ids(career.SelectedStarters), Ids(career.SelectedBench));
        using (var t = new Inserter(c, tx, "delegation", 3))
            foreach (var (d, del) in career.Delegations) t.Row(d, del.Mode, del.ApprovalLimit);
        using (var t = new Inserter(c, tx, "inbox_item", 17))
            for (int i = 0; i < career.Inbox.Count; i++)
            {
                var x = career.Inbox[i];
                t.Row(i, x.Id, x.Date, x.Category, x.Title, x.Body, x.StopsTime, x.Decision, x.Outcome, x.Read, x.Subject,
                      x.Wage, x.Years, x.Amount, x.Other, x.Share, x.Expires);
            }
        using (var t = new Inserter(c, tx, "department_log", 6))
            for (int i = 0; i < career.DepartmentLog.Count; i++)
            {
                var x = career.DepartmentLog[i];
                t.Row(i, x.Date, x.Department, x.Delegate, x.Action, x.Reason);
            }
        using (var t = new Inserter(c, tx, "job_application", 1))
            foreach (var a in career.Applications) t.Row(a);
        using (var t = new Inserter(c, tx, "job_offer", 4))
            for (int i = 0; i < career.Offers.Count; i++)
            {
                var o = career.Offers[i];
                t.Row(i, o.Club.Value, o.Expires, o.InboxId);
            }
    }

    static byte[]? Ids(List<PersonId>? ids)
    {
        if (ids is null) return null;
        var bytes = new byte[ids.Count * 4];
        for (int i = 0; i < ids.Count; i++) BitConverter.TryWriteBytes(bytes.AsSpan(i * 4), ids[i].Value);
        return bytes;
    }

    static List<PersonId>? Ids(byte[]? bytes)
    {
        if (bytes is null) return null;
        var list = new List<PersonId>(bytes.Length / 4);
        for (int i = 0; i + 4 <= bytes.Length; i += 4) list.Add(new PersonId(BitConverter.ToInt32(bytes, i)));
        return list;
    }

    // ------------------------------------------------------------------ reading

    static SaveMeta ReadMeta(SqliteConnection c)
    {
        var kv = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            foreach (var r in Sql.Rows(c, "SELECT key, value FROM save_meta")) kv[r.GetString(0)] = r.GetString(1);
        }
        catch (SqliteException e)
        {
            throw new SaveFormatException($"The save has no readable metadata: {e.Message}", e);
        }
        string Get(string key) => kv.TryGetValue(key, out var v) ? v : throw new SaveFormatException($"The save is missing '{key}'.");
        var inv = CultureInfo.InvariantCulture;
        return new SaveMeta(
            int.Parse(Get("schema_version"), inv), Get("game_version"), Get("save_id"),
            ulong.Parse(Get("world_hash"), NumberStyles.HexNumber, inv), ulong.Parse(Get("seed"), inv),
            DateOnly.ParseExact(Get("date"), "yyyy-MM-dd", inv),
            DateTime.Parse(Get("saved_at"), inv, DateTimeStyles.RoundtripKind),
            kv.GetValueOrDefault("manager_name"), kv.GetValueOrDefault("club_name"));
    }

    static World ReadWorld(SqliteConnection c, SaveMeta meta)
    {
        var inv = CultureInfo.InvariantCulture;
        var kv = Sql.Rows(c, "SELECT key, value FROM save_meta").ToDictionary(r => r.GetString(0), r => r.GetString(1), StringComparer.Ordinal);
        var w = new World
        {
            Seed = meta.Seed, Date = meta.GameDate, SeasonYear = int.Parse(kv["season_year"], inv),
            FixtureIdCounter = int.Parse(kv["next_fixture_id"], inv),
            ManagerlessClubDays = long.Parse(kv["managerless_club_days"], inv), ClubDays = long.Parse(kv["club_days"], inv),
            // Saves from before S3c have no key: their day was always finished.
            MatchesPending = kv.GetValueOrDefault("matches_pending") == "1",
        };
        w.Ledger.Restore(Sql.Rows(c, "SELECT key FROM operation_ledger").Select(r => r.GetString(0)).ToList());

        var clubsOf = new Dictionary<int, List<ClubId>>();
        foreach (var r in Sql.Rows(c, "SELECT competition_id, club_id FROM competition_club ORDER BY competition_id, ord"))
        {
            int comp = r.GetInt32(0);
            if (!clubsOf.TryGetValue(comp, out var list)) clubsOf[comp] = list = [];
            list.Add(new ClubId(r.GetInt32(1)));
        }
        foreach (var r in Sql.Rows(c, "SELECT id, name, tier, detail, level, rules_json, economics_json FROM competition ORDER BY id"))
        {
            var comp = new LeagueCompetition
            {
                Id = new CompetitionId(Expect(r.GetInt32(0), w.Competitions.Count, "competition")), Name = r.GetString(1), Tier = r.GetInt32(2),
                Rules = JsonSerializer.Deserialize<CompetitionRules>(r.GetString(5), Json)!,
                Economics = JsonSerializer.Deserialize<DivisionEconomics>(r.GetString(6), Json)!,
                Detail = (DetailLevel)r.GetInt32(3), Level = r.GetDouble(4),
            };
            comp.Clubs = clubsOf.GetValueOrDefault(comp.Id.Value) ?? [];
            w.Competitions.Add(comp);
        }
        foreach (var r in Sql.Rows(c, "SELECT upper_id, lower_id, relegated, promoted FROM movement ORDER BY ord"))
            w.Movements.Add(new MovementRule(new CompetitionId(r.GetInt32(0)), new CompetitionId(r.GetInt32(1)), r.GetInt32(2), r.GetInt32(3)));

        foreach (var r in Sql.Rows(c, """
            SELECT id, name, short_name, competition_id, reputation, balance, wage_budget, transfer_budget, manager_id,
                   formation, pressing, tempo, line, caretaker_id, vacant_since, hire_decision_date, current_stint
            FROM club ORDER BY id
            """))
        {
            w.Clubs.Add(new Club
            {
                Id = new ClubId(Expect(r.GetInt32(0), w.Clubs.Count, "club")), Name = r.GetString(1), ShortName = r.GetString(2),
                Competition = new CompetitionId(r.GetInt32(3)), Reputation = r.GetInt32(4), Balance = r.GetInt64(5),
                WageBudget = r.GetInt64(6), TransferBudget = r.GetInt64(7), Manager = Person(r.NInt(8)),
                Tactic = new Tactic((Formation)r.GetInt32(9), (Pressing)r.GetInt32(10), (Tempo)r.GetInt32(11), (DefensiveLine)r.GetInt32(12)),
                Caretaker = Person(r.NInt(13)), VacantSince = r.NDate(14), HireDecisionDate = r.NDate(15), CurrentStint = r.NInt(16),
            });
        }
        // Kits arrived after the first saves: a save without them gets the kits its seed gives (the same as the generator's).
        if (Sql.Scalar(c, "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'club_kit'") is long n && n > 0)
            foreach (var r in Sql.Rows(c, "SELECT club_id, kit_primary, kit_secondary FROM club_kit"))
                (w.Clubs[r.GetInt32(0)].KitPrimary, w.Clubs[r.GetInt32(0)].KitSecondary) = ((uint)r.GetInt64(1), (uint)r.GetInt64(2));
        else Kits.Assign(w);
        foreach (var r in Sql.Rows(c, "SELECT club_id, role, person_id FROM club_staff"))
            w.Clubs[r.GetInt32(0)].StaffByRole[r.GetInt32(1)] = new PersonId(r.GetInt32(2));
        var stands = new List<Stand>[w.Clubs.Count];
        for (int i = 0; i < stands.Length; i++) stands[i] = [];
        foreach (var r in Sql.Rows(c, "SELECT club_id, side, condition, status, closed_seats, roof FROM stand ORDER BY club_id, ord"))
            stands[r.GetInt32(0)].Add(new Stand
            {
                Side = (StandSide)r.GetInt32(1), Condition = r.GetDouble(2),
                Status = (StandStatus)r.GetInt32(3), ClosedSeats = r.GetInt32(4), Roof = r.Bool(5),
            });
        foreach (var r in Sql.Rows(c, "SELECT club_id, floodlights, screens, exterior FROM ground_feature"))
            w.Clubs[r.GetInt32(0)].Ground = new GroundFeatures { Floodlights = r.GetInt32(1), Screens = r.GetInt32(2), Exterior = r.GetInt32(3) };
        foreach (var r in Sql.Rows(c, "SELECT club_id, stand_ord, kind, tier, seats FROM stand_section ORDER BY club_id, stand_ord, ord"))
            stands[r.GetInt32(0)][r.GetInt32(1)].Sections.Add(new StandSection { Kind = r.GetString(2), Tier = r.GetInt32(3), Seats = r.GetInt32(4) });
        for (int i = 0; i < stands.Length; i++) w.Clubs[i].Stands = [.. stands[i]];
        // Facilities by key; one the catalogue no longer has (and no alias leads on from) is dropped.
        var catalogue = Clubhouse.Core.Infrastructure.Catalogue.Current;
        foreach (var r in Sql.Rows(c, "SELECT club_id, key, level, condition, built FROM facility ORDER BY club_id, ord"))
            if (catalogue.Find(r.GetString(1)) is { } def)
                w.Clubs[r.GetInt32(0)].Facilities.Add(new Facility
                {
                    Key = def.Key, Level = Math.Clamp(r.GetInt32(2), 1, def.MaxLevel), Condition = r.GetDouble(3), Built = r.NDate(4),
                });
        foreach (var r in Sql.Rows(c, "SELECT club_id, care, delegated FROM facility_care"))
        {
            var cl = w.Clubs[r.GetInt32(0)];
            cl.Maintenance = Enum.IsDefined((MaintenanceLevel)r.GetInt32(1)) ? (MaintenanceLevel)r.GetInt32(1) : MaintenanceLevel.Standard;
            cl.MaintenanceDelegated = r.GetInt32(2) != 0;
        }
        foreach (var r in Sql.Rows(c, "SELECT club_id, setting, generator FROM estate"))
        {
            // a map made by another generator would put plots in other places
            if (r.GetInt32(2) != Clubhouse.Core.Estate.EstateGenerator.Version)
                throw new InvalidDataException($"This save's estates were made by map generator {r.GetInt32(2)}; this version makes them with {Clubhouse.Core.Estate.EstateGenerator.Version}.");
            w.Clubs[r.GetInt32(0)].Setting = (Clubhouse.Core.Estate.Setting)r.GetInt32(1);
        }
        foreach (var r in Sql.Rows(c, "SELECT club_id, parcel, price, bought FROM land ORDER BY club_id, ord"))
            w.Clubs[r.GetInt32(0)].Land.Add(new LandHolding { Parcel = r.GetInt32(1), Price = r.GetInt64(2), Bought = r.Date(3) });
        // a building the catalogue no longer has (and no alias leads on from) is dropped
        foreach (var r in Sql.Rows(c, "SELECT club_id, key, x, y, turned, built, condition FROM estate_building ORDER BY club_id, ord"))
            if (catalogue.FindBuilding(r.GetString(1)) is { } bdef)
                w.Clubs[r.GetInt32(0)].Buildings.Add(new EstateBuilding
                {
                    Key = bdef.Key, X = r.GetInt32(2), Y = r.GetInt32(3), Turned = r.Bool(4), Built = r.Date(5), Condition = r.GetDouble(6),
                });
        foreach (var r in Sql.Rows(c, "SELECT club_id, opened FROM training_ground ORDER BY club_id"))
            w.Clubs[r.GetInt32(0)].TrainingGround = r.Date(1);
        // a facility the catalogue no longer has gives up its plot
        foreach (var r in Sql.Rows(c, "SELECT club_id, site, plot, facility FROM campus_plot ORDER BY club_id, site, plot"))
            if (catalogue.Find(r.GetString(3)) is { } pdef)
                w.Clubs[r.GetInt32(0)].Campus.Add(new CampusPlacement
                {
                    Site = (Clubhouse.Core.Clubs.CampusSite)r.GetInt32(1), Plot = r.GetString(2), Facility = pdef.Key,
                });
        foreach (var r in Sql.Rows(c, "SELECT club_id, parcel, until FROM land_talk ORDER BY club_id, ord"))
            w.Clubs[r.GetInt32(0)].LandTalks.Add(new LandTalk { Parcel = r.GetInt32(1), Until = r.Date(2) });
        foreach (var r in Sql.Rows(c, "SELECT club_id, rule, since, deadline, enforced FROM ground_issue ORDER BY club_id, ord"))
            w.Clubs[r.GetInt32(0)].GroundIssues.Add(new GroundIssue
            {
                Rule = r.GetString(1), Since = r.Date(2), Deadline = r.Date(3), Enforced = r.Bool(4),
            });
        foreach (var r in Sql.Rows(c, """
            SELECT club_id, ambition, patience, prudence, wealth, squad_rank, expected_ppg, confidence, results, finances,
                   objectives_score, matches_in_charge, ultimatum_matches_left, warning_sent, wage_bill_at_appointment,
                   wage_warning_sent, wage_breach_months, recent_points
            FROM board
            """))
        {
            var b = w.Clubs[r.GetInt32(0)].Board;
            b.Ambition = r.Byte(1); b.Patience = r.Byte(2); b.Prudence = r.Byte(3); b.Wealth = r.Byte(4);
            b.SquadRank = r.GetInt32(5); b.ExpectedPpg = r.GetDouble(6); b.Confidence = r.GetDouble(7); b.Results = r.GetDouble(8);
            b.Finances = r.GetDouble(9); b.ObjectivesScore = r.GetDouble(10); b.MatchesInCharge = r.GetInt32(11);
            b.UltimatumMatchesLeft = r.NInt(12); b.WarningSent = r.Bool(13); b.WageBillAtAppointment = r.GetInt64(14);
            b.WageWarningSent = r.Bool(15); b.WageBreachMonths = r.GetInt32(16);
            b.RecentPoints = [.. r.Blob(17) ?? []];
        }
        foreach (var r in Sql.Rows(c, "SELECT club_id, kind, target, importance, text, status FROM board_objective ORDER BY club_id, ord"))
            w.Clubs[r.GetInt32(0)].Board.Objectives.Add(
                new Objective((ObjectiveKind)r.GetInt32(1), r.GetInt32(2), (Importance)r.GetInt32(3), r.GetString(4)) { Status = (ObjectiveStatus)r.GetInt32(5) });

        ReadPeople(c, w, int.Parse(kv["person_slots"], inv));

        foreach (var r in Sql.Rows(c, "SELECT id, person_id, club_id, kind, start_date, end_date, weekly_wage, status FROM contract ORDER BY id"))
            w.Contracts.Add(new Contract
            {
                Id = new ContractId(Expect(r.GetInt32(0), w.Contracts.Count, "contract")), Person = new PersonId(r.GetInt32(1)),
                Club = new ClubId(r.GetInt32(2)), Kind = (ContractKind)r.GetInt32(3), Start = r.Date(4), End = r.Date(5),
                WeeklyWage = r.GetInt64(6), Status = (ContractStatus)r.GetInt32(7),
            });
        foreach (var r in Sql.Rows(c, """
            SELECT id, manager_id, club_id, start_date, tier, end_date, end_reason, end_detail, played, won, drawn, lost, expected_points
            FROM manager_stint ORDER BY id
            """))
        {
            Expect(r.GetInt32(0), w.Stints.Count, "manager stint");
            w.Stints.Add(new ManagerStint
            {
                Manager = new PersonId(r.GetInt32(1)), Club = new ClubId(r.GetInt32(2)), Start = r.Date(3), Tier = r.GetInt32(4),
                End = r.NDate(5), EndReason = (StintEnd)r.GetInt32(6), EndDetail = r.NString(7),
                Played = r.GetInt32(8), Won = r.GetInt32(9), Drawn = r.GetInt32(10), Lost = r.GetInt32(11), ExpectedPoints = r.GetDouble(12),
            });
        }

        foreach (var r in Sql.Rows(c, """
            SELECT id, competition_id, season_year, round, date, home_id, away_id, played, home_goals, away_goals, attendance, events
            FROM fixture ORDER BY ord
            """))
        {
            w.Fixtures.Add(new Fixture
            {
                Id = new FixtureId(r.GetInt32(0)), Competition = new CompetitionId(r.GetInt32(1)), SeasonYear = r.GetInt32(2),
                Round = r.GetInt32(3), Date = r.Date(4), Home = new ClubId(r.GetInt32(5)), Away = new ClubId(r.GetInt32(6)),
                Played = r.Bool(7), HomeGoals = r.GetInt32(8), AwayGoals = r.GetInt32(9), Attendance = r.GetInt32(10),
                Result = r.Blob(11) is { } blob ? MatchCodec.Decode(blob, w) : null,
            });
        }
        foreach (var r in Sql.Rows(c, "SELECT first_ord, data FROM finance_chunk ORDER BY first_ord"))
        {
            Expect(r.GetInt32(0), w.Finance.Count, "finance chunk");
            FinanceCodec.Decode(r.Blob(1)!, w.Finance);
        }
        foreach (var r in Sql.Rows(c, "SELECT season_year, competition_id, club_id, kind FROM honour ORDER BY ord"))
            w.Honours.Add(new Honour(r.GetInt32(0), new CompetitionId(r.GetInt32(1)), new ClubId(r.GetInt32(2)), (HonourKind)r.GetInt32(3)));

        var tables = new Dictionary<int, List<SeasonTableRow>>();
        foreach (var r in Sql.Rows(c, """
            SELECT record_ord, club_id, position, played, won, drawn, lost, goals_for, goals_against, points
            FROM season_table_row ORDER BY record_ord, ord
            """))
        {
            int rec = r.GetInt32(0);
            if (!tables.TryGetValue(rec, out var list)) tables[rec] = list = [];
            list.Add(new SeasonTableRow(new ClubId(r.GetInt32(1)), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5),
                                        r.GetInt32(6), r.GetInt32(7), r.GetInt32(8), r.GetInt32(9)));
        }
        foreach (var r in Sql.Rows(c, "SELECT ord, season_year, competition_id, top_scorer, top_scorer_goals FROM season_record ORDER BY ord"))
            w.SeasonRecords.Add(new SeasonRecord(r.GetInt32(1), new CompetitionId(r.GetInt32(2)), tables.GetValueOrDefault(r.GetInt32(0)) ?? [],
                                                 Person(r.NInt(3)), r.GetInt32(4)));
        foreach (var r in Sql.Rows(c, "SELECT text FROM news ORDER BY ord")) w.News.Add(r.GetString(0));

        foreach (var r in Sql.Rows(c, "SELECT id, date, season_year, player_id, from_club, to_club, fee, kind FROM transfer ORDER BY ord"))
            w.Transfers.Add(new Transfer(r.GetInt32(0), r.Date(1), r.GetInt32(2), new PersonId(r.GetInt32(3)),
                                         r.NInt(4) is { } from ? new ClubId(from) : null, new ClubId(r.GetInt32(5)), r.GetInt64(6), (TransferKind)r.GetInt32(7)));
        foreach (var r in Sql.Rows(c, "SELECT id, player_id, parent_id, borrower_id, start_date, end_date, wage_share, active FROM loan ORDER BY id"))
            w.Loans.Add(new Loan
            {
                Id = Expect(r.GetInt32(0), w.Loans.Count, "loan"), Player = new PersonId(r.GetInt32(1)), Parent = new ClubId(r.GetInt32(2)),
                Borrower = new ClubId(r.GetInt32(3)), Start = r.Date(4), End = r.Date(5), WageShare = r.GetDouble(6), Active = r.Bool(7),
            });
        foreach (var r in Sql.Rows(c, "SELECT date, club_id, stand, kind, seats_before, seats_after FROM infra_change ORDER BY ord"))
            w.InfraChanges.Add(new InfraChange(r.Date(0), new ClubId(r.GetInt32(1)), (StandSide)r.GetInt32(2), (InfraChangeKind)r.GetInt32(3),
                                               r.GetInt32(4), r.GetInt32(5)));
        foreach (var r in Sql.Rows(c, """
            SELECT id, club_id, stand, cost, added_seats, closed_seats, start_date, end_date, status, work, section, facility, facility_level,
                   staged, paid
            FROM facility_project ORDER BY id
            """))
            w.Projects.Add(new FacilityProject
            {
                Id = Expect(r.GetInt32(0), w.Projects.Count, "project"), Club = new ClubId(r.GetInt32(1)), Stand = (StandSide)r.GetInt32(2),
                Cost = r.GetInt64(3), AddedSeats = r.GetInt32(4), ClosedSeats = r.GetInt32(5), Start = r.Date(6), End = r.Date(7),
                Status = (ProjectStatus)r.GetInt32(8), Work = (StadiumWork)r.GetInt32(9), Section = r.GetString(10),
                Facility = r.IsDBNull(11) ? null : catalogue.Resolve(r.GetString(11)), FacilityLevel = r.GetInt32(12),
                Staged = r.Bool(13), Paid = r.GetInt64(14),
            });

        foreach (var r in Sql.Rows(c, """
            SELECT player_id, club_id, season, apps, starts, minutes, goals, clean_sheets FROM player_club_season ORDER BY ord
            """))
            w.PlayerRecords.Add(new PlayerClubSeason
            {
                Player = new PersonId(r.GetInt32(0)), Club = new ClubId(r.GetInt32(1)), Season = r.GetInt32(2),
                Apps = r.GetInt32(3), Starts = r.GetInt32(4), Minutes = r.GetInt32(5), Goals = r.GetInt32(6), CleanSheets = r.GetInt32(7),
            });
        foreach (var r in Sql.Rows(c, "SELECT club_id, year, kind, text, before_save FROM heritage_item ORDER BY ord"))
            w.Heritage.Add(new HeritageItem(new ClubId(r.GetInt32(0)), r.GetInt32(1), (HeritageKind)r.GetInt32(2), r.GetString(3), r.Bool(4)));
        foreach (var r in Sql.Rows(c, """
            SELECT season, club_id, capacity, average_crowd, reputation, infrastructure_value, training_rating, academy_rating, revenue,
                   facilities, ground
            FROM season_snapshot ORDER BY season, club_id
            """))
            w.SeasonSnapshots.Add(new SeasonSnapshot(r.GetInt32(0), new ClubId(r.GetInt32(1)), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4),
                r.GetInt64(5), r.GetInt32(6), r.GetInt32(7), r.GetInt64(8), r.GetString(9), r.GetString(10)));
        // A save from before club history existed: generate it from the seed, as a new world would have.
        if (w.Heritage.Count == 0 && w.Clubs.Count > 0) Clubhouse.Core.Generation.HeritageGenerator.Generate(w);

        ReadCareer(c, w);
        w.InvalidateRosters();
        return w;
    }

    static void ReadPeople(SqliteConnection c, World w, int slots)
    {
        for (int i = 0; i < slots; i++) w.NextPersonId();
        var names = new Dictionary<int, (string First, string Last, DateOnly Birth)>();
        foreach (var r in Sql.Rows(c, "SELECT id, first_name, last_name, birth_date FROM person"))
            names[r.GetInt32(0)] = (r.GetString(1), r.GetString(2), r.Date(3));

        foreach (var r in Sql.Rows(c, """
            SELECT person_id, position, finishing, passing, tackling, pace, stamina, positioning, goalkeeping, aggression,
                   potential, fitness, morale, injured_until, ban_matches, season_yellows, retired, club_id, free_agent_since,
                   loan_id, listed, apps, goals
            FROM player
            """))
        {
            int id = r.GetInt32(0);
            var (first, last, birth) = names[id];
            w.Players[id] = new Player
            {
                Id = new PersonId(id), FirstName = first, LastName = last, BirthDate = birth, Position = (Position)r.GetInt32(1),
                Finishing = r.Byte(2), Passing = r.Byte(3), Tackling = r.Byte(4), Pace = r.Byte(5), Stamina = r.Byte(6),
                Positioning = r.Byte(7), Goalkeeping = r.Byte(8), Aggression = r.Byte(9), Potential = r.GetDouble(10),
                Fitness = r.GetDouble(11), Morale = r.GetDouble(12), InjuredUntil = r.NDate(13), BanMatches = r.GetInt32(14),
                SeasonYellows = r.GetInt32(15), Retired = r.Bool(16), Club = r.NInt(17) is { } cl ? new ClubId(cl) : null,
                FreeAgentSince = r.NDate(18), LoanId = r.NInt(19), Listed = r.Bool(20), Apps = r.GetInt32(21), Goals = r.GetInt32(22),
            };
        }
        foreach (var r in Sql.Rows(c, "SELECT person_id, reputation, club_id, unemployed_since, retired, is_human FROM manager"))
        {
            int id = r.GetInt32(0);
            var (first, last, birth) = names[id];
            w.Managers[id] = new Manager
            {
                Id = new PersonId(id), FirstName = first, LastName = last, BirthDate = birth, Reputation = r.GetInt32(1),
                Club = r.NInt(2) is { } cl ? new ClubId(cl) : null, UnemployedSince = r.NDate(3), Retired = r.Bool(4), IsHuman = r.Bool(5),
            };
        }
        foreach (var r in Sql.Rows(c, """
            SELECT person_id, role, coaching, tactical, judging, medical, youth, club_id, unemployed_since, retired FROM staff
            """))
        {
            int id = r.GetInt32(0);
            var (first, last, birth) = names[id];
            w.Staff[id] = new Staff
            {
                Id = new PersonId(id), FirstName = first, LastName = last, BirthDate = birth, Role = (StaffRole)r.GetInt32(1),
                Coaching = r.Byte(2), Tactical = r.Byte(3), Judging = r.Byte(4), Medical = r.Byte(5), Youth = r.Byte(6),
                Club = r.NInt(7) is { } cl ? new ClubId(cl) : null, UnemployedSince = r.NDate(8), Retired = r.Bool(9),
            };
        }
    }

    static void ReadCareer(SqliteConnection c, World w)
    {
        PlayerCareer? career = null;
        foreach (var r in Sql.Rows(c, "SELECT manager_id, club_id, next_inbox_id, selected_starters, selected_bench FROM career"))
            career = new PlayerCareer
            {
                Manager = new PersonId(r.GetInt32(0)), Club = r.NInt(1) is { } cl ? new ClubId(cl) : null, NextInboxId = r.GetInt32(2),
                SelectedStarters = Ids(r.Blob(3)), SelectedBench = Ids(r.Blob(4)),
            };
        if (career is null) return;
        foreach (var r in Sql.Rows(c, "SELECT department, mode, approval_limit FROM delegation"))
        {
            var d = career.Delegations[(Department)r.GetInt32(0)];
            d.Mode = (DelegationMode)r.GetInt32(1); d.ApprovalLimit = r.GetInt64(2);
        }
        foreach (var r in Sql.Rows(c, """
            SELECT id, date, category, title, body, stops_time, decision, outcome, read, subject, wage, years, amount, other, share, expires
            FROM inbox_item ORDER BY ord
            """))
            career.Inbox.Add(new InboxItem
            {
                Id = r.GetInt32(0), Date = r.Date(1), Category = (InboxCategory)r.GetInt32(2), Title = r.GetString(3), Body = r.GetString(4),
                StopsTime = r.Bool(5), Decision = (DecisionKind)r.GetInt32(6), Outcome = (DecisionOutcome)r.GetInt32(7), Read = r.Bool(8),
                Subject = r.GetInt32(9), Wage = r.GetInt64(10), Years = r.GetInt32(11), Amount = r.GetInt64(12), Other = r.GetInt32(13),
                Share = r.GetDouble(14), Expires = r.NDate(15),
            });
        foreach (var r in Sql.Rows(c, "SELECT date, department, delegate, action, reason FROM department_log ORDER BY ord"))
            career.DepartmentLog.Add(new DepartmentLogEntry(r.Date(0), (Department)r.GetInt32(1), r.GetString(2), r.GetString(3), r.GetString(4)));
        foreach (var r in Sql.Rows(c, "SELECT club_id FROM job_application")) career.Applications.Add(r.GetInt32(0));
        foreach (var r in Sql.Rows(c, "SELECT club_id, expires, inbox_id FROM job_offer ORDER BY ord"))
            career.Offers.Add(new JobOffer(new ClubId(r.GetInt32(0)), r.Date(1), r.GetInt32(2)));
        w.Career = career;
    }

    static PersonId? Person(int? id) => id is { } v ? new PersonId(v) : null;

    /// <summary>ID-indexed lists must load without gaps: entity N sits at index N.</summary>
    static int Expect(int id, int index, string what)
        => id == index ? id : throw new SaveFormatException($"The save's {what} IDs have a gap at {index} (found {id}).");
}
