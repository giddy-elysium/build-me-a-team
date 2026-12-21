using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Clubhouse.Data;

/// <summary>
/// One step of the save format: it turns a save of version <see cref="From"/> into version <see cref="From"/> + 1.
/// Steps run in order on an in-memory copy, inside one transaction; the save file itself is never changed.
/// </summary>
internal abstract class Migration
{
    public abstract int From { get; }
    /// <summary>What the step changes, in words (shown if it fails).</summary>
    public abstract string Name { get; }
    public abstract void Apply(SqliteConnection c, SqliteTransaction tx);

    protected static bool HasColumn(SqliteConnection c, SqliteTransaction tx, string table, string column)
        => Count(c, tx, $"SELECT count(*) FROM pragma_table_info('{table}') WHERE name = '{column}'") > 0;

    protected static bool HasTable(SqliteConnection c, SqliteTransaction tx, string table)
        => Count(c, tx, $"SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = '{table}'") > 0;

    static long Count(SqliteConnection c, SqliteTransaction tx, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        // Table and column names are the steps' own constants, never user input.
#pragma warning disable CA2100
        cmd.CommandText = sql;
#pragma warning restore CA2100
        return (long)cmd.ExecuteScalar()!;
    }
}

/// <summary>The save format's version steps, and running them.</summary>
internal static class Migrations
{
    /// <summary>Every step, in order. The last step's From + 1 is <see cref="SaveSchema.Version"/>.</summary>
    public static readonly Migration[] Steps = [new V1ToV2(), new V2ToV3(), new V3ToV4(), new V4ToV5(), new V5ToV6(), new V6ToV7(), new V7ToV8(), new V8ToV9(), new V9ToV10(), new V10ToV11(), new V11ToV12(), new V12ToV13(), new V13ToV14(), new V14ToV15(), new V15ToV16(), new V16ToV17()];

    /// <summary>
    /// Bring an open save up to the current version: copy it into memory, run each missing step in one transaction and
    /// return the copy. The source connection is left as it was.
    /// </summary>
    public static SqliteConnection Upgrade(SqliteConnection source, int version)
    {
        var memory = Sql.Open(":memory:", SqliteOpenMode.Memory);
        try
        {
            source.BackupDatabase(memory);
            using var tx = memory.BeginTransaction();
            foreach (var step in Steps.Where(s => s.From >= version).OrderBy(s => s.From))
            {
                try
                {
                    step.Apply(memory, tx);
                }
                catch (SqliteException e)
                {
                    throw new SaveFormatException($"The save could not be brought up to date ({step.Name}): {e.Message}", e);
                }
            }
            string v = SaveSchema.Version.ToString(CultureInfo.InvariantCulture);
            Sql.Exec(memory, $"UPDATE save_meta SET value = '{v}' WHERE key = 'schema_version';", tx);
            tx.Commit();
            Sql.Exec(memory, $"PRAGMA user_version={v};");
            return memory;
        }
        catch
        {
            memory.Dispose();
            throw;
        }
    }
}

/// <summary>
/// v1 to v2, the stadium model (M6a) and the infrastructure log: stands get tiers and a roof, every ground gets its
/// four corners (empty), projects record their kind of work, and the change log starts empty.
/// Early v1 saves already written by the M6a build have some of this, so each change checks first.
/// </summary>
internal sealed class V1ToV2 : Migration
{
    public override int From => 1;
    public override string Name => "stand tiers, roofs and corners";

    public override void Apply(SqliteConnection c, SqliteTransaction tx)
    {
        if (!HasColumn(c, tx, "stand", "tiers")) Sql.Exec(c, "ALTER TABLE stand ADD COLUMN tiers INTEGER NOT NULL DEFAULT 1;", tx);
        if (!HasColumn(c, tx, "stand", "roof")) Sql.Exec(c, "ALTER TABLE stand ADD COLUMN roof INTEGER NOT NULL DEFAULT 0;", tx);
        if (!HasColumn(c, tx, "facility_project", "work")) Sql.Exec(c, "ALTER TABLE facility_project ADD COLUMN work INTEGER NOT NULL DEFAULT 0;", tx);
        // Corners 4..7 (NE, SE, SW, NW), empty (status 3), for grounds saved with only their four sides.
        Sql.Exec(c, """
            INSERT INTO stand(club_id, ord, side, capacity, condition, status, closed_seats, tiers, roof)
            SELECT s.club_id, k.side, k.side, 0, 1.0, 3, 0, 1, 0
            FROM (SELECT club_id FROM stand GROUP BY club_id HAVING count(*) = 4) s
            CROSS JOIN (SELECT 4 AS side UNION ALL SELECT 5 UNION ALL SELECT 6 UNION ALL SELECT 7) k;
            """, tx);
        if (!HasTable(c, tx, "infra_change")) Sql.Exec(c, SaveSchema.InfraChange, tx);
    }
}

/// <summary>
/// v2 to v3, stand sections: each stand's seats become seated sections (a two-tier stand five-eighths on its lower tier,
/// the rest above), its capacity and tier count are then read from them; projects record the kind of seating they add.
/// </summary>
internal sealed class V2ToV3 : Migration
{
    public override int From => 2;
    public override string Name => "stand sections";

    public override void Apply(SqliteConnection c, SqliteTransaction tx)
    {
        Sql.Exec(c, SaveSchema.StandSection, tx);
        Sql.Exec(c, """
            INSERT INTO stand_section(club_id, stand_ord, ord, kind, tier, seats)
            SELECT club_id, ord, 0, 'seated', 1, CASE WHEN tiers >= 2 THEN capacity * 5 / 8 ELSE capacity END
            FROM stand WHERE capacity > 0;
            INSERT INTO stand_section(club_id, stand_ord, ord, kind, tier, seats)
            SELECT club_id, ord, 1, 'seated', 2, capacity - capacity * 5 / 8
            FROM stand WHERE capacity > 0 AND tiers >= 2;
            ALTER TABLE stand DROP COLUMN capacity;
            ALTER TABLE stand DROP COLUMN tiers;
            ALTER TABLE facility_project ADD COLUMN section TEXT NOT NULL DEFAULT 'seated';
            """, tx);
    }
}

/// <summary>
/// v3 to v4, the ground's fittings: every ground gets floodlights (broadcast standard in the top division, standard
/// elsewhere), no video screens and a plain exterior.
/// </summary>
internal sealed class V3ToV4 : Migration
{
    public override int From => 3;
    public override string Name => "floodlights, screens and exteriors";

    public override void Apply(SqliteConnection c, SqliteTransaction tx)
    {
        Sql.Exec(c, SaveSchema.GroundFeature, tx);
        Sql.Exec(c, """
            INSERT INTO ground_feature(club_id, floodlights, screens, exterior)
            SELECT club.id, CASE WHEN competition.tier = 1 THEN 2 ELSE 1 END, 0, 0
            FROM club JOIN competition ON competition.id = club.competition_id;
            """, tx);
    }
}

/// <summary>
/// v4 to v5, records and heritage: empty tables. Player records start from the first match played after the upgrade;
/// each club's history before the save began is generated from the seed when the save is read.
/// </summary>
internal sealed class V4ToV5 : Migration
{
    public override int From => 4;
    public override string Name => "player records and club history";

    public override void Apply(SqliteConnection c, SqliteTransaction tx) => Sql.Exec(c, SaveSchema.Heritage, tx);
}

/// <summary>
/// Facilities added to the catalogue after a save was made: each club gets those of the given categories its division
/// starts with, in the average condition of its other facilities, after the ones it has.
/// </summary>
internal abstract class NewFacilities : Migration
{
    /// <summary>The facility categories the step adds.</summary>
    protected abstract IEnumerable<string> Categories { get; }

    public override void Apply(SqliteConnection c, SqliteTransaction tx)
    {
        var categories = Categories.ToHashSet();
        var clubs = new List<(long Id, int Tier, double Condition, int Next, HashSet<string> Have)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT club.id, competition.tier,
                       coalesce((SELECT avg(condition) FROM facility WHERE facility.club_id = club.id), 0.9),
                       coalesce((SELECT max(ord) + 1 FROM facility WHERE facility.club_id = club.id), 0),
                       coalesce((SELECT group_concat(key, ' ') FROM facility WHERE facility.club_id = club.id), '')
                FROM club JOIN competition ON competition.id = club.competition_id ORDER BY club.id
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
                clubs.Add((r.GetInt64(0), r.GetInt32(1), Math.Round(r.GetDouble(2), 2), r.GetInt32(3),
                           r.GetString(4).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet()));
        }
        using var insert = c.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = "INSERT INTO facility(club_id, ord, key, level, condition, built) VALUES ($club, $ord, $key, $level, $condition, NULL);";
        var club = insert.Parameters.Add("$club", SqliteType.Integer);
        var ord = insert.Parameters.Add("$ord", SqliteType.Integer);
        var key = insert.Parameters.Add("$key", SqliteType.Text);
        var level = insert.Parameters.Add("$level", SqliteType.Integer);
        var condition = insert.Parameters.Add("$condition", SqliteType.Real);
        var cat = Clubhouse.Core.Infrastructure.Catalogue.Current;
        foreach (var (id, tier, cond, next, have) in clubs)
        {
            int i = next;
            foreach (var f in Clubhouse.Core.Clubs.StadiumFacilities.Starting(tier, cond))
            {
                if (have.Contains(f.Key) || cat.Find(f.Key) is not { } def || !categories.Contains(def.Category)) continue;
                club.Value = id;
                ord.Value = i++;
                key.Value = f.Key;
                level.Value = f.Level;
                condition.Value = cond;
                insert.ExecuteNonQuery();
            }
        }
    }
}

/// <summary>v11 to v12, the training centre: every club gets the training and medical facilities its division starts with.</summary>
internal sealed class V11ToV12 : NewFacilities
{
    public override int From => 11;
    public override string Name => "training centres";
    protected override IEnumerable<string> Categories => Clubhouse.Core.Infrastructure.Catalogue.TrainingCategories.Select(c => c.Key);
}

/// <summary>
/// v13 to v14, training grounds: a club whose training centre or academy has more than the stadium has room for gets
/// the training ground it would have started with, opened before the game began.
/// </summary>
internal sealed class V13ToV14 : Migration
{
    public override int From => 13;
    public override string Name => "training grounds";

    public override void Apply(SqliteConnection c, SqliteTransaction tx)
    {
        Sql.Exec(c, SaveSchema.TrainingGround, tx);
        var cat = Clubhouse.Core.Infrastructure.Catalogue.Current;
        var clubs = new SortedSet<long>();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT club_id, key, level FROM facility;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                if (cat.Find(r.GetString(1)) is { SiteLimit: > 0 } def && r.GetInt32(2) > def.SiteLimit) clubs.Add(r.GetInt64(0));
        }
        using var insert = c.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = "INSERT INTO training_ground(club_id, opened) VALUES ($club, $opened);";
        var club = insert.Parameters.Add("$club", SqliteType.Integer);
        insert.Parameters.AddWithValue("$opened", Clubhouse.Core.Clubs.TrainingGround.Founded.DayNumber);
        foreach (long id in clubs)
        {
            club.Value = id;
            insert.ExecuteNonQuery();
        }
    }
}

/// <summary>
/// v14 to v15, the project lifecycle: projects can be scheduled and paid in stages. Every project in an older save was
/// paid in full when it started, so work under way or finished is marked paid; work the board turned down cost nothing.
/// </summary>
internal sealed class V14ToV15 : Migration
{
    public override int From => 14;
    public override string Name => "project stages";

    public override void Apply(SqliteConnection c, SqliteTransaction tx)
    {
        if (HasColumn(c, tx, "facility_project", "staged")) return;
        Sql.Exec(c, """
            ALTER TABLE facility_project ADD COLUMN staged INTEGER NOT NULL DEFAULT 0;
            ALTER TABLE facility_project ADD COLUMN paid INTEGER NOT NULL DEFAULT 0;
            UPDATE facility_project SET paid = cost WHERE status IN (0, 1);
            """, tx);
    }
}

/// <summary>
/// v15 to v16, season snapshots: each club's figures at the end of each season. Older saves have none; the history
/// starts at the end of the season being played.
/// </summary>
internal sealed class V15ToV16 : Migration
{
    public override int From => 15;
    public override string Name => "season snapshots";

    public override void Apply(SqliteConnection c, SqliteTransaction tx)
    {
        if (!HasTable(c, tx, "season_snapshot")) Sql.Exec(c, SaveSchema.SeasonSnapshot, tx);
    }
}

/// <summary>
/// v16 to v17, campus plots: each club's campus buildings, built or being built, are put on plots of its site's layout by
/// the same fixed rule a new game uses (<see cref="Clubhouse.Core.Clubs.Campus.Defaults"/>).
/// </summary>
internal sealed class V16ToV17 : Migration
{
    public override int From => 16;
    public override string Name => "campus plots";

    public override void Apply(SqliteConnection c, SqliteTransaction tx)
    {
        if (HasTable(c, tx, "campus_plot")) return;
        Sql.Exec(c, SaveSchema.CampusPlot, tx);
        var cat = Clubhouse.Core.Infrastructure.Catalogue.Current;
        var clubs = new SortedDictionary<long, (bool Ground, HashSet<string> Have)>();
        (bool Ground, HashSet<string> Have) Of(long id) => clubs.TryGetValue(id, out var e) ? e : clubs[id] = (false, []);
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT club_id, key FROM facility WHERE level > 0
                UNION SELECT club_id, facility FROM facility_project WHERE work = 7 AND status IN (0, 3) AND facility IS NOT NULL;
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
                if (cat.Find(r.GetString(1)) is { } def) Of(r.GetInt64(0)).Have.Add(def.Key);
        }
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT club_id FROM training_ground;";
            using var r = cmd.ExecuteReader();
            while (r.Read()) clubs[r.GetInt64(0)] = (true, Of(r.GetInt64(0)).Have);
        }
        using var insert = c.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = "INSERT INTO campus_plot(club_id, site, plot, facility) VALUES ($club, $site, $plot, $facility);";
        var club = insert.Parameters.Add("$club", SqliteType.Integer);
        var site = insert.Parameters.Add("$site", SqliteType.Integer);
        var plot = insert.Parameters.Add("$plot", SqliteType.Text);
        var facility = insert.Parameters.Add("$facility", SqliteType.Text);
        foreach (var (id, (ground, have)) in clubs)
            foreach (var p in Clubhouse.Core.Clubs.Campus.Defaults(ground, have))
            {
                club.Value = id;
                site.Value = (long)p.Site;
                plot.Value = p.Plot;
                facility.Value = p.Facility;
                insert.ExecuteNonQuery();
            }
    }
}

/// <summary>v12 to v13, the youth academy: every club gets the academy facilities its division starts with.</summary>
internal sealed class V12ToV13 : NewFacilities
{
    public override int From => 12;
    public override string Name => "youth academies";
    protected override IEnumerable<string> Categories => Clubhouse.Core.Infrastructure.Catalogue.AcademyCategories.Select(c => c.Key);
}

/// <summary>v10 to v11, buildings on the estate: there are none yet.</summary>
internal sealed class V10ToV11 : Migration
{
    public override int From => 10;
    public override string Name => "estate buildings";

    public override void Apply(SqliteConnection c, SqliteTransaction tx) => Sql.Exec(c, SaveSchema.EstateBuilding, tx);
}

/// <summary>v9 to v10, land: no club has bought any yet.</summary>
internal sealed class V9ToV10 : Migration
{
    public override int From => 9;
    public override string Name => "land";

    public override void Apply(SqliteConnection c, SqliteTransaction tx) => Sql.Exec(c, SaveSchema.Land, tx);
}

/// <summary>
/// v8 to v9, estates: each club gets the setting its division and the seed give it, as a new world would, and its map
/// is made from that.
/// </summary>
internal sealed class V8ToV9 : Migration
{
    public override int From => 8;
    public override string Name => "club estates";

    public override void Apply(SqliteConnection c, SqliteTransaction tx)
    {
        Sql.Exec(c, SaveSchema.Estate, tx);
        ulong seed;
        var clubs = new List<(long Id, int Tier)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT value FROM save_meta WHERE key = 'seed';";
            seed = ulong.Parse((string)cmd.ExecuteScalar()!, System.Globalization.CultureInfo.InvariantCulture);
            cmd.CommandText = "SELECT club.id, competition.tier FROM club JOIN competition ON competition.id = club.competition_id ORDER BY club.id;";
            using var r = cmd.ExecuteReader();
            while (r.Read()) clubs.Add((r.GetInt64(0), r.GetInt32(1)));
        }
        using var insert = c.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = "INSERT INTO estate(club_id, setting, generator) VALUES ($club, $setting, $generator);";
        var club = insert.Parameters.Add("$club", SqliteType.Integer);
        var setting = insert.Parameters.Add("$setting", SqliteType.Integer);
        insert.Parameters.AddWithValue("$generator", Clubhouse.Core.Estate.EstateGenerator.Version);
        foreach (var (id, tier) in clubs)
        {
            club.Value = id;
            setting.Value = (int)Clubhouse.Core.Estate.EstateGenerator.SettingFor(seed, new Clubhouse.Core.Domain.ClubId((int)id), tier);
            insert.ExecuteNonQuery();
        }
    }
}

/// <summary>
/// v7 to v8, ground rules: no ground has failed one yet. The first monthly check finds what each fails and gives it
/// the rule's full grace period.
/// </summary>
internal sealed class V7ToV8 : Migration
{
    public override int From => 7;
    public override string Name => "ground rules";

    public override void Apply(SqliteConnection c, SqliteTransaction tx) => Sql.Exec(c, SaveSchema.GroundIssue, tx);
}

/// <summary>
/// v6 to v7, facility care: every club looks after its facilities at the standard level and leaves repairs to its
/// operations team.
/// </summary>
internal sealed class V6ToV7 : Migration
{
    public override int From => 6;
    public override string Name => "facility care";

    public override void Apply(SqliteConnection c, SqliteTransaction tx)
    {
        Sql.Exec(c, SaveSchema.FacilityCare, tx);
        Sql.Exec(c, "INSERT INTO facility_care(club_id, care, delegated) SELECT id, 1, 1 FROM club;", tx);
    }
}

/// <summary>
/// v5 to v6, stadium facilities: every ground gets the facilities its division starts with (from the catalogue), in the
/// average condition of its stands; projects can be facility work.
/// </summary>
internal sealed class V5ToV6 : Migration
{
    public override int From => 5;
    public override string Name => "stadium facilities";

    public override void Apply(SqliteConnection c, SqliteTransaction tx)
    {
        Sql.Exec(c, SaveSchema.Facility, tx);
        Sql.Exec(c, """
            ALTER TABLE facility_project ADD COLUMN facility TEXT;
            ALTER TABLE facility_project ADD COLUMN facility_level INTEGER NOT NULL DEFAULT 0;
            """, tx);
        var clubs = new List<(long Id, int Tier, double Condition)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT club.id, competition.tier,
                       coalesce((SELECT avg(condition) FROM stand WHERE stand.club_id = club.id AND stand.status <> 3), 0.9)
                FROM club JOIN competition ON competition.id = club.competition_id ORDER BY club.id
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read()) clubs.Add((r.GetInt64(0), r.GetInt32(1), Math.Round(r.GetDouble(2), 2)));
        }
        using var insert = c.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = "INSERT INTO facility(club_id, ord, key, level, condition, built) VALUES ($club, $ord, $key, $level, $condition, NULL);";
        var club = insert.Parameters.Add("$club", SqliteType.Integer);
        var ord = insert.Parameters.Add("$ord", SqliteType.Integer);
        var key = insert.Parameters.Add("$key", SqliteType.Text);
        var level = insert.Parameters.Add("$level", SqliteType.Integer);
        var condition = insert.Parameters.Add("$condition", SqliteType.Real);
        foreach (var (id, tier, cond) in clubs)
        {
            var start = Clubhouse.Core.Clubs.StadiumFacilities.Starting(tier, cond);
            for (int i = 0; i < start.Count; i++)
            {
                club.Value = id;
                ord.Value = i;
                key.Value = start[i].Key;
                level.Value = start[i].Level;
                condition.Value = cond;
                insert.ExecuteNonQuery();
            }
        }
    }
}
