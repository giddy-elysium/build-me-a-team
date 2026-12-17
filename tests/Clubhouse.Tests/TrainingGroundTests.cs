using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;
using Microsoft.Data.Sqlite;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 4c: a training ground of the club's own.</summary>
public sealed class TrainingGroundTests
{
    /// <summary>A career club with money and a happy board, training at the stadium with its pitches at the stadium's limit.</summary>
    static (World World, Club Club) AtStadium()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        club.TrainingGround = null;
        foreach (var f in club.Facilities)
            if (Catalogue.Current.Find(f.Key) is { SiteLimit: > 0 } def) f.Level = Math.Min(f.Level, def.SiteLimit);
        return (w, club);
    }

    [Fact(DisplayName = "4c At the stadium there is room for the lower levels only; the higher divisions start with a training ground")]
    public void Room_at_the_stadium()
    {
        var limited = Catalogue.Current.Facilities.Where(f => f.SiteLimit > 0).ToList();
        Assert.NotEmpty(limited);
        Assert.All(limited, f => Assert.Contains(Catalogue.AllCategories, c => c.Key == f.Category && Catalogue.Categories.All(s => s.Key != c.Key)));

        var (w, club) = AtStadium();
        var pitches = Catalogue.Current.Facility(TrainingCentre.Pitches);
        var (next, why) = StadiumFacilities.Next(w, club.Id, pitches.Key);
        Assert.Null(next);
        Assert.Contains("training ground", why);

        var (fresh, _) = TestWorlds.New();
        foreach (var c in fresh.Clubs)
            Assert.Equal(TrainingGround.NeedsOne(c), c.TrainingGround is not null);
        Assert.Contains(fresh.Clubs, c => c.TrainingGround is not null);
        Assert.Contains(fresh.Clubs, c => c.TrainingGround is null);
    }

    [Fact(DisplayName = "4c A training ground is paid at once, opens after its building time and lifts the limit; it costs upkeep")]
    public void Build_and_open()
    {
        var (w, club) = AtStadium();
        long cost = TrainingGround.Cost(w.Tier(club.Id)), balance = club.Balance, upkeep = FacilityEffects.UpkeepPerYear(club);
        var r = TrainingGround.Build(w, club.Id);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(balance - cost, club.Balance);
        var p = Assert.Single(w.Projects, p => p.Work == StadiumWork.TrainingGround);
        Assert.False(Stadium.IsGroundProject(p));
        Assert.Equal(TrainingGround.Description, StadiumFacilities.Describe(p));
        Assert.StartsWith("The training ground is being built", TrainingGround.CantBuild(w, club.Id));
        Assert.False(TrainingGround.Build(w, club.Id).Ok);

        w.Date = p.End;
        Stadium.Daily(w);
        Assert.Equal(w.Date, club.TrainingGround);
        Assert.Null(StadiumFacilities.Next(w, club.Id, TrainingCentre.Pitches).Why);
        Assert.Equal(upkeep + TrainingGround.UpkeepPerYear, FacilityEffects.UpkeepPerYear(club));
        Assert.StartsWith("The club has had a training ground", TrainingGround.CantBuild(w, club.Id));
    }

    [Fact(DisplayName = "4c The club must have the money, and above the manager's authority the board decides")]
    public void Money_and_board()
    {
        var (w, club) = AtStadium();
        long cost = TrainingGround.Cost(w.Tier(club.Id));
        club.Balance = cost - 1;
        Assert.StartsWith("It costs", TrainingGround.CantBuild(w, club.Id));
        club.Balance = 500_000_000;
        club.Board.Confidence = 0;
        var r = TrainingGround.Build(w, club.Id);
        if (cost > Stadium.Authority(w.Tier(club.Id)) && !Stadium.BoardDecision(w, club.Id, cost).Approved) Assert.False(r.Ok);
    }

    [Fact(DisplayName = "4c A training ground is saved and read back, the command replays, and older saves get the one they need")]
    public void Saved_and_migrated()
    {
        using var dir = new TempDir();
        var (w, club) = AtStadium();
        var session = new GameSession(w);
        Assert.True(session.Execute(new BuildTrainingGround()).Ok);
        w.Date = w.Projects[^1].End;
        Stadium.Daily(w);
        string path = dir.File("g.db");
        var meta = SaveFile.Write(w, path, "test", new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc));
        var (back, _) = SaveFile.Read(path);
        Assert.Equal(meta.WorldHash, back.ComputeHash());
        Assert.Null(WorldComparer.FirstDifference(w, back));
        Assert.Equal(club.TrainingGround, back.Club(club.Id).TrainingGround);

        string json = System.Text.Json.JsonSerializer.Serialize<GameCommand>(new BuildTrainingGround());
        Assert.Contains("build-training-ground", json);
        Assert.IsType<BuildTrainingGround>(System.Text.Json.JsonSerializer.Deserialize<GameCommand>(json));

        // a v13 save: no training_ground table; the migration gives one to every club that has outgrown the stadium
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DROP TABLE training_ground; UPDATE save_meta SET value = '13' WHERE key = 'schema_version'; PRAGMA user_version=13;";
            cmd.ExecuteNonQuery();
        }
        var (old, _) = SaveFile.Read(path);
        foreach (var o in old.Clubs)
            Assert.Equal(TrainingGround.NeedsOne(o), o.TrainingGround == TrainingGround.Founded);
    }

    [Fact(DisplayName = "4c The Training centre page shows where the club trains and buys a training ground")]
    public async Task Page_buys_ground()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        club.TrainingGround = null;
        var page = shell.Training;
        shell.NavigateTo("Training centre");
        page.Refresh(shell.World);
        Assert.True(page.ShowSite);
        Assert.False(shell.Facilities.ShowSite);
        Assert.StartsWith("The club trains at the stadium", page.SiteText);
        if (page.CanBuildSite)
        {
            await page.BuildSiteCommand.ExecuteAsync(null);
            Assert.NotNull(TrainingGround.Building(shell.World, club.Id));
            page.Refresh(shell.World);
            Assert.False(page.CanBuildSite);
            Assert.StartsWith("The club's own training ground is being built", page.SiteText);
        }
    }
}
