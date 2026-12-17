using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Match;
using Clubhouse.Core.Random;
using Clubhouse.Core.Simulation;
using Clubhouse.Data;
using Microsoft.Data.Sqlite;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 4a: the training centre.</summary>
public sealed class TrainingCentreTests
{
    static readonly string[] Keys = ["training-pitches", "coaching-rooms", "player-hub", "gym", "training-medical", "sports-science"];

    /// <summary>A club with exactly the facilities a second-division ground starts with, new, and a coach and physio.</summary>
    static (World World, Club Club) Reference()
    {
        var (w, _) = TestWorlds.New();
        var club = w.Clubs.First(c => c.StaffIn(StaffRole.FirstTeamCoach) is not null && c.StaffIn(StaffRole.HeadPhysio) is not null);
        club.Facilities = StadiumFacilities.Starting(ChannelCurve.ReferenceTier, 1.0);
        club.Buildings.Clear();
        Assert.True(TrainingCentre.Players(w, club.Id) <= TrainingCentre.Capacity(club));
        return (w, club);
    }

    static void SetLevel(Club club, string key, int level)
    {
        var f = club.Facilities.FirstOrDefault(f => f.Key == key);
        if (f is null) club.Facilities.Add(new Facility { Key = key, Level = level, Condition = 1 });
        else f.Level = level;
    }

    [Fact(DisplayName = "4a The catalogue has six training-centre facilities of ten levels, and the pitches' capacity grows")]
    public void Catalogue_training()
    {
        var cat = Catalogue.Current;
        var training = cat.Facilities.Where(f => Catalogue.TrainingCategories.Any(c => c.Key == f.Category)).Select(f => f.Key).ToList();
        Assert.Equal(Keys, training);
        Assert.All(training, k => Assert.Equal(10, cat.Facility(k).MaxLevel));
        var caps = cat.Facility(TrainingCentre.Pitches).Levels.Select(l => l.Capacity).ToList();
        Assert.True(caps.Zip(caps.Skip(1)).All(p => p.Second > p.First));
        Assert.True(caps[0] > TrainingCentre.BorrowedPitch);
        Assert.Empty(cat.Check());
    }

    [Fact(DisplayName = "4a A club with a second-division ground's facilities develops, gets injured and recovers as before")]
    public void Reference_is_neutral()
    {
        var (w, club) = Reference();
        Assert.Equal(1, TrainingCentre.DevelopmentFactor(w, club.Id), 9);
        Assert.Equal(1, TrainingCentre.InjuryRisk(w, club.Id), 9);
        Assert.Equal(1, TrainingCentre.RecoveryFactor(w, club.Id), 9);
        Assert.InRange(TrainingCentre.Rating(w, club.Id), 1, 99);
    }

    [Fact(DisplayName = "4a Better facilities develop players faster, injure fewer and shorten lay-offs, with diminishing returns")]
    public void Better_facilities_help()
    {
        var (w, club) = Reference();
        foreach (var k in Keys) SetLevel(club, k, 10);
        double dev = TrainingCentre.DevelopmentFactor(w, club.Id), risk = TrainingCentre.InjuryRisk(w, club.Id), layoff = TrainingCentre.RecoveryFactor(w, club.Id);
        Assert.True(dev > 1, $"{dev}");
        Assert.True(risk < 1, $"{risk}");
        Assert.True(layoff < 1, $"{layoff}");
        Assert.True(dev < 1.5);

        foreach (var k in Keys) SetLevel(club, k, 1);
        Assert.True(TrainingCentre.DevelopmentFactor(w, club.Id) < 1);
        Assert.True(TrainingCentre.InjuryRisk(w, club.Id) > 1);
        Assert.True(TrainingCentre.RecoveryFactor(w, club.Id) > 1);

        // the curve: the first steps give more than the last
        Assert.True(ChannelCurve.Curve(0.2, 1) - ChannelCurve.Curve(0.1, 1) > ChannelCurve.Curve(1.1, 1) - ChannelCurve.Curve(1.0, 1));
        Assert.Equal(-ChannelCurve.Curve(0.3, 0.6), ChannelCurve.Curve(-0.3, 0.6), 12);
    }

    [Fact(DisplayName = "4a Worn facilities, an empty coaching post and a crowded training ground all give less")]
    public void Wear_staff_and_room()
    {
        var (w, club) = Reference();
        double dev = TrainingCentre.DevelopmentFactor(w, club.Id);
        foreach (var f in club.Facilities) f.Condition = 0.2;
        Assert.True(TrainingCentre.DevelopmentFactor(w, club.Id) < dev);
        foreach (var f in club.Facilities) f.Condition = 1;

        var coach = club.StaffByRole[(int)StaffRole.FirstTeamCoach];
        club.StaffByRole[(int)StaffRole.FirstTeamCoach] = null;
        Assert.False(ChannelCurve.Staffed(w, club.Id, TrainingCentre.Development));
        Assert.True(TrainingCentre.DevelopmentFactor(w, club.Id) < dev);
        club.StaffByRole[(int)StaffRole.FirstTeamCoach] = coach;

        SetLevel(club, TrainingCentre.Pitches, 1);
        int room = TrainingCentre.Capacity(club);
        Assert.Equal(Catalogue.Current.Facility(TrainingCentre.Pitches).Level(1).Capacity, room);
        if (TrainingCentre.Players(w, club.Id) > room)
            Assert.Equal(room / (double)TrainingCentre.Players(w, club.Id), TrainingCentre.Room(w, club.Id), 9);
        club.Facilities.RemoveAll(f => f.Key == TrainingCentre.Pitches);
        Assert.Equal(TrainingCentre.BorrowedPitch, TrainingCentre.Capacity(club));
        Assert.True(TrainingCentre.Room(w, club.Id) < 1);
    }

    [Fact(DisplayName = "4a A side's injury risk changes how often its players get injured in a match")]
    public void Engine_injury_risk()
    {
        var (w, _) = TestWorlds.New();
        int Injuries(double risk)
        {
            int n = 0;
            for (int i = 0; i < 300; i++)
            {
                var r = new MatchEngine(Selection.Pick(w, w.Clubs[2], w.Date), Selection.Pick(w, w.Clubs[3], w.Date), Rng.For(5, "inj", i),
                                        homeInjuryRisk: risk, awayInjuryRisk: risk).SimulateInstant();
                n += r.Events.Count(e => e.Kind == MatchEventKind.Injury);
            }
            return n;
        }
        Assert.True(Injuries(3) > Injuries(0.5));
    }

    [Fact(DisplayName = "4a A save from before the training centre gets the facilities its division starts with")]
    public void Migration_adds_training()
    {
        using var dir = new TempDir();
        var (w, _) = TestWorlds.New();
        string path = dir.File("t.db");
        SaveFile.Write(w, path, "test", new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc));
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"DELETE FROM facility WHERE key IN ({string.Join(", ", Keys.Select(k => $"'{k}'"))});"
                              + "DROP TABLE training_ground; UPDATE save_meta SET value = '11' WHERE key = 'schema_version'; PRAGMA user_version=11;";
            cmd.ExecuteNonQuery();
        }
        var (back, _) = SaveFile.Read(path);
        foreach (var club in back.Clubs)
        {
            int tier = back.Tier(club.Id);
            foreach (var k in Keys)
                Assert.Equal(Catalogue.Current.Facility(k).StartLevel(tier), StadiumFacilities.LevelOf(club, k));
        }
    }

    [Fact(DisplayName = "4a The Training centre page lists the training facilities, rates them and builds the next level")]
    public async Task Training_page()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        var page = shell.Training;
        Assert.Equal(FacilityPage.Training, page.Kind);
        Assert.Equal("Training centre", page.Title);
        shell.NavigateTo("Training centre");
        page.Refresh(shell.World);
        Assert.Equal(Catalogue.TrainingCategories.Select(c => c.Name), page.Groups.Select(g => g.Name));
        Assert.Null(page.Drawing);
        Assert.Empty(page.Pins);
        Assert.Equal(4, page.Tiles.Count);
        Assert.Equal("Training rating", page.Tiles[0].Caption);
        Assert.Equal(3, page.Effects.Count);
        Assert.NotEqual("", page.Note);

        page.Groups[0].Rows.First(r => r.Key == TrainingCentre.Pitches).Pick!.Execute(null);
        Assert.Equal(TrainingCentre.Pitches, page.Selected?.Key);
        if (page.HasNext)
        {
            await page.BuildCommand.ExecuteAsync(null);
            Assert.NotNull(StadiumFacilities.Building(shell.World, club.Id, TrainingCentre.Pitches));
        }

        // the stadium's page keeps to the stadium's facilities
        shell.Facilities.Refresh(shell.World);
        Assert.DoesNotContain(shell.Facilities.Groups.SelectMany(g => g.Rows), r => Keys.Contains(r.Key));
    }
}
