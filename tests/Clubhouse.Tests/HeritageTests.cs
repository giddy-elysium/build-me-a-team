using Clubhouse.App;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 1f: player records by club and season, and each club's history before the save.</summary>
public sealed class HeritageTests
{
    [Fact(DisplayName = "1f Every club has a history from before the save: founded, former grounds, players and managers of note, honours for the bigger clubs")]
    public void Generated_history()
    {
        var w = WorldGenerator.Generate(77);
        int n = w.Clubs.Count;
        foreach (var club in w.Clubs)
        {
            var items = w.Heritage.Where(h => h.Club == club.Id).ToList();
            Assert.Single(items, h => h.Kind == HeritageKind.Founded);
            Assert.InRange(items.Count(h => h.Kind == HeritageKind.FormerGround), 1, 2);
            Assert.InRange(items.Count(h => h.Kind == HeritageKind.HistoricPlayer), 3, 5);
            Assert.InRange(items.Count(h => h.Kind == HeritageKind.HistoricManager), 1, 2);
            if (club.Id.Value < n / 4) Assert.InRange(items.Count(h => h.Kind == HeritageKind.Honour), 2, 5);
            Assert.All(items, h => Assert.True(h.BeforeSave && h.Year < HeritageGenerator.FirstSeason, h.Text));
            Assert.Equal(items.Select(h => h.Year).Order(), items.Select(h => h.Year));
            int founded = items.Single(h => h.Kind == HeritageKind.Founded).Year;
            Assert.All(items, h => Assert.True(h.Year >= founded, h.Text));
        }
        Assert.Contains(w.Heritage, h => h.Text.EndsWith(" founded", StringComparison.Ordinal));
        Assert.Contains(w.Heritage, h => h.Text.StartsWith("Played at ", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "1f The history comes from the seed alone: the same world gets the same history, made again or made fresh")]
    public void Deterministic()
    {
        var a = WorldGenerator.Generate(77);
        var b = WorldGenerator.Generate(77);
        Assert.Equal(a.Heritage, b.Heritage);
        var before = a.Heritage.ToList();
        HeritageGenerator.Generate(a);
        Assert.Equal(before, a.Heritage);
        Assert.NotEqual(before, WorldGenerator.Generate(78).Heritage);
    }

    [Fact(DisplayName = "1f Each match adds to the players' records at their clubs: appearances, starts, minutes, goals and clean sheets")]
    public void Records_from_matches()
    {
        var (w, sim) = TestWorlds.New();
        Assert.Empty(w.PlayerRecords);
        sim.AdvanceDays(40);
        var played = w.Fixtures.Where(f => f.Played && f.Result is not null && f.SeasonYear == w.SeasonYear).ToList();
        Assert.NotEmpty(played);
        Assert.All(w.PlayerRecords, r =>
        {
            Assert.Equal(w.SeasonYear, r.Season);
            Assert.InRange(r.Starts, 0, r.Apps);
            Assert.InRange(r.Minutes, 0, 90 * r.Apps);
        });
        foreach (var club in w.Clubs.Take(10))
        {
            var home = played.Where(f => f.Home == club.Id).ToList();
            var away = played.Where(f => f.Away == club.Id).ToList();
            var rows = w.PlayerRecords.Where(r => r.Club == club.Id).ToList();
            int starters = home.Sum(f => f.Result!.HomeSheet.Starters.Count) + away.Sum(f => f.Result!.AwaySheet.Starters.Count);
            Assert.Equal(starters, rows.Sum(r => r.Starts));
            Assert.Equal(home.Sum(f => f.HomeGoals) + away.Sum(f => f.AwayGoals), rows.Sum(r => r.Goals));
            int clean = home.Count(f => f.AwayGoals == 0) + away.Count(f => f.HomeGoals == 0);
            Assert.InRange(rows.Sum(r => r.CleanSheets), 0, clean);
            Assert.All(rows.Where(r => r.CleanSheets > 0), r => Assert.Equal(Position.GK, w.Player(r.Player).Position));
            int matches = home.Count + away.Count;
            Assert.InRange(rows.Sum(r => r.Minutes), 0, 11 * 90 * matches);
        }
        Assert.Contains(w.PlayerRecords, r => r.CleanSheets > 0);
        Assert.Same(w.Record(w.PlayerRecords[0].Player, w.PlayerRecords[0].Club, w.SeasonYear), w.PlayerRecords[0]);
    }

    [Fact(DisplayName = "1f Records and history are saved; an older save gets its history from the seed and starts its records empty")]
    public void Saved_and_migrated()
    {
        using var dir = new TempDir();
        var (w, sim) = TestWorlds.New();
        sim.AdvanceDays(40);
        Assert.NotEmpty(w.PlayerRecords);
        SaveFile.Write(w, dir.File("s.db"), "test", new DateTime(2026, 12, 16, 0, 0, 0, DateTimeKind.Utc));
        var (loaded, _) = SaveFile.Read(dir.File("s.db"));
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        Assert.Null(WorldComparer.FirstDifference(w, loaded));
        var first = loaded.PlayerRecords[0];
        Assert.Same(first, loaded.Record(first.Player, first.Club, first.Season));

        w.PlayerRecords[0].Goals++;
        Assert.NotEqual(loaded.ComputeHash(), w.ComputeHash());

        foreach (var file in new[] { "v1-s3c.db", "v2-infra-1a.db" })
        {
            string path = dir.File(file);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "golden", file), path);
            var (old, _) = SaveFile.Read(path);
            Assert.Empty(old.PlayerRecords);
            Assert.NotEmpty(old.Heritage);
            var made = old.Heritage.ToList();
            HeritageGenerator.Generate(old);
            Assert.Equal(made, old.Heritage);
        }
    }

    [Fact(DisplayName = "1f Overview history: the club's past, and the players with the most appearances since the save began")]
    public async Task Overview()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var w = shell.World;
        var id = w.Career!.Club!.Value;

        var o = shell.Infrastructure;
        o.Refresh(w);
        Assert.Equal(w.Heritage.Count(h => h.Club == id), o.Heritage.Count);
        Assert.Equal("Founded", o.Heritage[0].Kind);
        Assert.Empty(o.Records);

        var squad = w.Squad(id).ToList();
        w.Record(squad[0].Id, id, w.SeasonYear).Apps = 30;
        w.Record(squad[0].Id, id, w.SeasonYear).Goals = 12;
        w.Record(squad[0].Id, id, w.SeasonYear + 1).Apps = 10;
        w.Record(squad[1].Id, id, w.SeasonYear).Apps = 35;
        o.Refresh(w);
        Assert.Equal(2, o.Records.Count);
        Assert.Equal((squad[0].Name, 40), (o.Records[0].Name, o.Records[0].Apps));
        Assert.Equal($"{w.SeasonYear}/{(w.SeasonYear + 1) % 100:00} to {w.SeasonYear + 1}/{(w.SeasonYear + 2) % 100:00}", o.Records[0].Seasons);
        Assert.Equal(35, o.Records[1].Apps);
    }
}
