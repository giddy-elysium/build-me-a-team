using System.Security.Cryptography;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Simulation;
using Clubhouse.Data;
using Microsoft.Data.Sqlite;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 1a: save migrations and golden saves, the catalogue, and the ground's change log.</summary>
public sealed class InfrastructureFoundationTests
{
    // ---------------------------------------------------------------- migrations and golden saves

    public static TheoryData<string, int, long, int> Golden => new()
    {
        // file, clubs, seats in the ground (all clubs), stand rows in the file before it is brought up to date
        { "v1-s3c.db", 68, 1_331_000, 272 },
        { "v1-m6a.db", 68, 1_446_300, 544 },
        { "v2-infra-1a.db", 68, 1_446_300, 544 },
    };

    [Theory(DisplayName = "Golden saves from earlier versions load, are brought up to date, and play on")]
    [MemberData(nameof(Golden))]
    public void Golden_saves_load(string file, int clubs, long seats, int standRows)
    {
        using var dir = new TempDir();
        string path = dir.File(file);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "golden", file), path);
        byte[] before = SHA256.HashData(File.ReadAllBytes(path));
        Assert.Equal(standRows, Rows(path, "stand"));

        // When it is loaded
        var (w, meta) = SaveFile.Read(path);

        // Then the file is untouched, and the world is the current version's
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(path)));
        Assert.Equal(SaveFile.SchemaVersion, meta.SchemaVersion);
        Assert.Equal(clubs, w.Clubs.Count);
        Assert.Equal(seats, w.Clubs.Sum(c => (long)c.Stands.Sum(s => s.Capacity)));
        Assert.All(w.Clubs, c => Assert.Equal(Stadium.Layout, c.Stands.Select(s => s.Side)));
        Assert.Empty(w.InfraChanges);

        // and it saves, loads the same, and plays on
        var meta2 = SaveFile.Write(w, dir.File("again.db"), "golden", new DateTime(2026, 12, 16, 0, 0, 0, DateTimeKind.Utc));
        var (again, _) = SaveFile.Read(dir.File("again.db"));
        Assert.Equal(meta2.WorldHash, again.ComputeHash());
        Assert.Null(WorldComparer.FirstDifference(w, again));
        var sim = new GameSimulator(w);
        sim.AdvanceDays(7);
        Assert.Equal(new DateOnly(2026, 7, 8), w.Date);
    }

    [Fact(DisplayName = "A save from before M6a gets four empty corners per ground and single-tier, roofless stands")]
    public void Pre_m6a_defaults()
    {
        using var dir = new TempDir();
        string path = dir.File("old.db");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "golden", "v1-s3c.db"), path);
        var (w, _) = SaveFile.Read(path);
        Assert.All(w.Clubs, c =>
        {
            Assert.All(c.Stands, s => Assert.Equal((1, false), (s.Tiers, s.Roof)));
            Assert.All(c.Stands.Where(s => s.IsCorner), s => Assert.Equal((0, StandStatus.Empty), (s.Capacity, s.Status)));
            Assert.All(c.Stands.Where(s => !s.IsCorner), s => Assert.True(s.Capacity > 0));
        });
    }

    [Fact(DisplayName = "A save made now is the current version and is read as it is")]
    public void Current_saves_need_no_steps()
    {
        using var dir = new TempDir();
        var (w, _) = TestWorlds.New();
        SaveFile.Write(w, dir.File("now.db"), "test", new DateTime(2026, 12, 16, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(SaveFile.SchemaVersion, UserVersion(dir.File("now.db")));
        Assert.Equal(14, SaveFile.SchemaVersion);
        Assert.Equal(Catalogue.Current.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), Meta(dir.File("now.db"), "catalogue_version"));
        Assert.Equal(SaveFile.SchemaVersion, Migrations.Steps[^1].From + 1);
        Assert.Equal(Enumerable.Range(1, Migrations.Steps.Length), Migrations.Steps.Select(s => s.From));
    }

    [Fact(DisplayName = "A migration step that fails names itself, and the save file is left as it was")]
    public void Failed_step_reports()
    {
        using var dir = new TempDir();
        string path = dir.File("broken.db");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "golden", "v1-s3c.db"), path);
        Exec(path, "DROP TABLE facility_project;");
        byte[] before = SHA256.HashData(File.ReadAllBytes(path));
        var e = Assert.Throws<SaveFormatException>(() => SaveFile.Read(path));
        Assert.Contains("stand tiers, roofs and corners", e.Message, StringComparison.Ordinal);
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(path)));
    }

    static long Rows(string path, string table)
    {
        using var c = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT count(*) FROM {table}";
        return (long)cmd.ExecuteScalar()!;
    }

    static long UserVersion(string path)
    {
        using var c = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";
        return (long)cmd.ExecuteScalar()!;
    }

    static string Meta(string path, string key)
    {
        using var c = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM save_meta WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        return (string)cmd.ExecuteScalar()!;
    }

    static void Exec(string path, string sql)
    {
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
    }

    // ---------------------------------------------------------------- catalogue

    [Fact(DisplayName = "The shipped catalogue loads and passes its checks")]
    public void Shipped_catalogue()
    {
        var cat = Catalogue.Current;
        Assert.Equal(7, cat.Version);
        Assert.Empty(cat.Check());
        Assert.Equal(["terrace", "seated", "safe-standing", "premium", "boxes", "accessible"], cat.StandSections.Select(s => s.Key));
        Assert.Equal("Executive boxes", cat.Section("boxes").Name);
        Assert.True(cat.Section("terrace").Atmosphere > cat.Section("seated").Atmosphere);
        Assert.True(cat.Section("boxes").PriceFactor > cat.Section("premium").PriceFactor);
        Assert.Throws<KeyNotFoundException>(() => cat.Section("moat"));
    }

    const string Seated = """{ "key": "seated", "name": "Seated", "costFactor": 1, "atmosphere": 0.3, "priceFactor": 1, "upkeepPerSeat": 2 }""";

    [Fact(DisplayName = "Old keys reach their replacements through aliases")]
    public void Aliases_resolve()
    {
        var cat = Catalogue.Parse($$"""{ "version": 2, "aliases": { "bench": "stool", "stool": "seated" }, "standSections": [ {{Seated}} ] }""");
        Assert.Equal("seated", cat.Resolve("bench"));
        Assert.Equal("Seated", cat.Section("bench").Name);
        Assert.Equal("terrace", cat.Resolve("terrace"));
    }

    [Theory(DisplayName = "A catalogue with problems is refused, naming them")]
    [InlineData($$"""{ "version": 0, "standSections": [ {{Seated}} ] }""", "version must be 1")]
    [InlineData("""{ "version": 1, "standSections": [] }""", "no stand sections")]
    [InlineData($$"""{ "version": 1, "standSections": [ {{Seated}}, {{Seated}} ] }""", "listed 2 times")]
    [InlineData("""{ "version": 1, "standSections": [ { "key": "x", "name": "X", "costFactor": -1, "atmosphere": 0.3, "priceFactor": 1, "upkeepPerSeat": 2 } ] }""", "below zero")]
    [InlineData("""{ "version": 1, "standSections": [ { "key": "x", "name": "X", "costFactor": 1, "atmosphere": 2, "priceFactor": 1, "upkeepPerSeat": 2 } ] }""", "outside 0 to 1")]
    [InlineData("""{ "version": 1, "standSections": [ { "key": "", "name": "X", "costFactor": 1, "atmosphere": 0.3, "priceFactor": 1, "upkeepPerSeat": 2 } ] }""", "no key or name")]
    [InlineData($$"""{ "version": 1, "aliases": { "a": "b" }, "standSections": [ {{Seated}} ] }""", "isn't in the catalogue")]
    [InlineData($$"""{ "version": 1, "aliases": { "seated": "seated" }, "standSections": [ {{Seated}} ] }""", "hides an entry")]
    [InlineData($$"""{ "version": 1, "standSections": [ {{Seated}} ], "moats": [] }""", "not valid")]
    [InlineData("null", "empty")]
    public void Bad_catalogues(string json, string problem)
    {
        var e = Assert.Throws<FormatException>(() => Catalogue.Parse(json));
        Assert.Contains(problem, e.Message, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- change log and history

    [Fact(DisplayName = "Finished stadium work is logged, and the ground can be rebuilt as it was on any past date")]
    public void Change_log_and_history()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        foreach (var s in club.Stands.Where(s => s.IsCorner))
        {
            s.Sections.Clear();
            (s.Status, s.Roof) = (StandStatus.Empty, false);
        }
        club.Stands[(int)StandSide.West].Roof = false;
        var start = w.Date;
        var original = Stadium.AsOf(w, club.Id, start);

        Assert.True(Stadium.Expand(w, club.Id, StandSide.North, 2_000).Ok);
        sim.AdvanceTo(w.Projects[^1].End);
        var afterExpansion = w.Date;
        Assert.True(Stadium.Build(w, club.Id, StandSide.West, StadiumWork.Roof).Ok);
        sim.AdvanceTo(w.Projects[^1].End);
        Assert.True(Stadium.Build(w, club.Id, StandSide.NorthEast, StadiumWork.Corner).Ok);
        sim.AdvanceTo(w.Projects[^1].End);

        var mine = w.InfraChanges.Where(x => x.Club == club.Id).ToList();
        Assert.Equal([InfraChangeKind.Expanded, InfraChangeKind.Roof, InfraChangeKind.CornerFilled], mine.Select(x => x.Kind));
        Assert.Equal(mine[0].SeatsBefore + 2_000, mine[0].SeatsAfter);
        Assert.Equal(mine[1].SeatsBefore, mine[1].SeatsAfter);
        Assert.Equal(0, mine[2].SeatsBefore);

        // Today's ground, as rebuilt, is today's ground
        Assert.Equal(club.Stands.Select(s => (s.Side, s.Capacity, s.Tiers, s.Roof)),
                     Stadium.AsOf(w, club.Id, w.Date).Select(s => (s.Side, s.Capacity, s.Tiers, s.Roof)));
        // At the start it was as it was
        Assert.Equal(original, Stadium.AsOf(w, club.Id, start));
        Assert.False(Stadium.AsOf(w, club.Id, start).Single(s => s.Side == StandSide.NorthEast).IsBuilt);
        // Just after the expansion: bigger North Stand, no West roof yet, empty corner
        var then = Stadium.AsOf(w, club.Id, afterExpansion);
        Assert.Equal(original[0].Capacity + 2_000, then.Single(s => s.Side == StandSide.North).Capacity);
        Assert.False(then.Single(s => s.Side == StandSide.West).Roof);
        Assert.False(then.Single(s => s.Side == StandSide.NorthEast).IsBuilt);
    }

    [Fact(DisplayName = "Over seasons, every club's rebuilt ground matches its recorded capacity at each season's end")]
    public void History_matches_every_season()
    {
        var (w, sim) = TestWorlds.New();
        var recorded = new List<(DateOnly Date, Dictionary<int, int> Capacity)>();
        for (int season = 0; season < 3; season++)
        {
            sim.AdvanceTo(new DateOnly(2027 + season, 6, 30));
            recorded.Add((w.Date, w.Clubs.ToDictionary(c => c.Id.Value, c => c.Stands.Sum(s => s.Capacity))));
        }
        Assert.NotEmpty(w.InfraChanges);   // AI clubs that sold out have expanded
        foreach (var (date, capacity) in recorded)
            foreach (var club in w.Clubs)
                Assert.Equal(capacity[club.Id.Value], Stadium.AsOf(w, club.Id, date).Sum(s => s.Capacity));
    }

    [Fact(DisplayName = "The change log is saved and loaded")]
    public void Change_log_saved()
    {
        using var dir = new TempDir();
        var (w, sim) = TestWorlds.New();
        sim.AdvanceTo(new DateOnly(2028, 6, 30));
        Assert.NotEmpty(w.InfraChanges);
        SaveFile.Write(w, dir.File("log.db"), "test", new DateTime(2026, 12, 16, 0, 0, 0, DateTimeKind.Utc));
        var (loaded, _) = SaveFile.Read(dir.File("log.db"));
        Assert.Equal(w.InfraChanges, loaded.InfraChanges);
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
    }
}
