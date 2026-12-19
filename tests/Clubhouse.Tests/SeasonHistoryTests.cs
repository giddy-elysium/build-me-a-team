using Clubhouse.App;
using Clubhouse.Core.Careers;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Simulation;
using Clubhouse.Data;
using Microsoft.Data.Sqlite;

namespace Clubhouse.Tests;

/// <summary>Grounds 2.0 slice G10b: season snapshots, the History page, and the ground drawn as it was.</summary>
public sealed class SeasonHistoryTests
{
    [Fact(DisplayName = "G10b AC-133 Given 10 played seasons, the history charts show 10 points from saved snapshots, and the ground drawn for season 3 has that season's recorded capacity")]
    public void Ten_seasons()
    {
        using var dir = new TempDir();
        var (w, sim) = TestWorlds.New(seed: 77);
        var club = w.Club(w.Competitions[1].Clubs[0]);
        int first = w.SeasonYear;
        for (int s = 0; s < 10; s++)
        {
            sim.AdvanceSeason();
            // after the third season's end the ground grows, so season 3 and today differ
            if (s == 2) club.Stands.First(x => !x.IsCorner && x.IsBuilt).Add("seated", 1, 1_500);
        }
        Assert.Equal(10 * w.Clubs.Count, w.SeasonSnapshots.Count);
        var mine = SeasonSnapshots.Of(w, club.Id);
        Assert.Equal(Enumerable.Range(first, 10), mine.Select(s => s.Season));
        Assert.All(mine, s => Assert.True(s.Capacity > 0 && s.AverageCrowd > 0 && s.Revenue > 0 && s.InfrastructureValue > 0));

        // saved and read back: the snapshots are the same rows
        string path = dir.File("ten.db");
        SaveFile.Write(w, path, "test", new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc));
        var (back, _) = SaveFile.Read(path);
        Assert.Equal(WorldHash.Compute(w), WorldHash.Compute(back));
        Assert.Equal(w.SeasonSnapshots, back.SeasonSnapshots);

        CareerCommands.Start(back, club.Id);
        var o = new InfrastructureViewModel(null!);
        o.Refresh(back);
        var saved = SeasonSnapshots.Of(back, club.Id);
        Assert.Equal(6, o.Charts.Count);
        Assert.All(o.Charts, c => Assert.Equal(10, c.Points));
        Assert.Equal(saved.Select(s => (double)s.Capacity), o.Charts[0].Values);
        Assert.Equal(saved.Select(s => (double)s.AverageCrowd), o.Charts[0].Second!);
        Assert.Equal(saved.Select(s => (double)s.Revenue), o.Charts.Single(c => c.Title == "Revenue").Values);
        Assert.Equal(saved.Select(s => (double)s.AcademyRating), o.Charts.Single(c => c.Title == "Academy rating").Values);
        Assert.Equal($"{first}/{(first + 1) % 100:00}", o.Charts[0].First);
        Assert.Contains("10 seasons", o.SnapshotNote);
        Assert.Equal(10, o.Seasons.Count);

        // the ground for season 3, drawn from its snapshot
        o.PastSeason = o.PastSeasons.Single(c => c.Value == first + 2);
        int drawn = o.PastDrawing!.Parts.Sum(p => p.Capacity);
        Assert.Equal(saved[2].Capacity, drawn);
        Assert.NotEqual(back.Club(club.Id).Stands.Sum(s => s.Capacity), drawn);
        Assert.Contains(saved[2].Capacity.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), o.PastNote);
    }

    [Fact(DisplayName = "G10b A snapshot holds enough to redraw the ground: parts, tiers, roofs, fittings and facility levels")]
    public void Ground_round_trip()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        var west = club.Stands.First(s => s.Side == StandSide.West);
        west.Add("premium", 2, 800);
        west.Roof = true;
        club.Ground.Floodlights = 2;
        club.Ground.Screens = 1 << (int)StandSide.East;
        club.Ground.Exterior = 1;
        SeasonSnapshots.Take(w, w.SeasonYear);
        var snap = w.SeasonSnapshots.Single(s => s.Club == club.Id);
        var then = SeasonSnapshots.Rebuild(club, snap);
        Assert.Equal(SeasonSnapshots.Ground(club), SeasonSnapshots.Ground(then));
        Assert.Equal(SeasonSnapshots.Facilities(club), SeasonSnapshots.Facilities(then));
        Assert.Equal(snap.Capacity, then.Stands.Sum(s => s.Capacity));
        Assert.Equal((2, 1, true), (then.Ground.Floodlights, then.Ground.Exterior, then.Ground.HasScreen(StandSide.East)));
        var drawing = GroundDrawing.Of(then, -1);
        var part = drawing.Parts.Single(p => p.Side == (int)StandSide.West);
        Assert.True(part.Roof);
        Assert.Contains(part.Bands, b => b is { Kind: "premium", Tier: 2, Seats: 800 });
        Assert.Equal(club.Facilities.Count(f => f.Level > 0), drawing.Facilities.Count);
    }

    [Fact(DisplayName = "G10b A save from before snapshots has none and says so; the history starts at the next season's end")]
    public void Older_saves()
    {
        using var dir = new TempDir();
        var (w, _, club) = TestWorlds.WithCareer();
        string path = dir.File("v15.db");
        SaveFile.Write(w, path, "test", new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc));
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DROP TABLE season_snapshot; UPDATE save_meta SET value = '15' WHERE key = 'schema_version'; PRAGMA user_version=15;";
            cmd.ExecuteNonQuery();
        }
        var (old, _) = SaveFile.Read(path);
        Assert.Empty(old.SeasonSnapshots);
        var o = new InfrastructureViewModel(null!);
        o.Refresh(old);
        Assert.Empty(o.Charts);
        Assert.False(o.HasSnapshots);
        Assert.Null(o.PastDrawing);
        Assert.Contains("starting at the end of 2026/27", o.SnapshotNote);

        var sim = new GameSimulator(old, new SimulationOptions(true));
        sim.AdvanceTo(new DateOnly(2027, 6, 2));
        Assert.Equal(old.Clubs.Count, old.SeasonSnapshots.Count);
        Assert.All(old.SeasonSnapshots, s => Assert.Equal(2026, s.Season));
        o.Refresh(old);
        Assert.All(o.Charts, c => Assert.Equal(1, c.Points));
        Assert.Contains("2026/27 to 2026/27: 1 season.", o.SnapshotNote);
        Assert.Equal(old.Club(club.Id).Stands.Sum(s => s.Capacity), o.PastDrawing!.Parts.Sum(p => p.Capacity));

        // a save from before snapshots, made after a season had ended: it says the seasons played aren't charted
        old.SeasonSnapshots.Clear();
        o.Refresh(old);
        Assert.Contains("starting at the end of 2027/28", o.SnapshotNote);
        Assert.Contains("made before the game kept season records", o.SnapshotNote);
    }
}
