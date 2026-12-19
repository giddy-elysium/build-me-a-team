using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Sessions;
using Clubhouse.Core.Simulation;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 2a: the stadium facility catalogue, facilities per club, building them, and the Facilities page.</summary>
public sealed class FacilityTests
{
    /// <summary>A career club (second division) with money and a happy board.</summary>
    static (World World, GameSimulator Sim, Club Club) Rich()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        return (w, sim, club);
    }

    static string Json(Func<string, string> change)
    {
        using var stream = typeof(Catalogue).Assembly.GetManifestResourceStream("Clubhouse.Core.Content.infrastructure.json")!;
        using var reader = new StreamReader(stream);
        return change(reader.ReadToEnd());
    }

    [Fact(DisplayName = "2a The catalogue has facilities in all seven categories, ten levels each, with a cost, time, upkeep, staff and lifespan")]
    public void Catalogue_facilities()
    {
        var cat = Catalogue.Current;
        Assert.Equal(8, cat.Version);
        Assert.Empty(cat.Check());
        Assert.Equal(7, Catalogue.Categories.Count);
        Assert.All(Catalogue.Categories, c => Assert.True(cat.Facilities.Count(f => f.Category == c.Key) >= 3, c.Name));
        Assert.All(cat.Facilities, f =>
        {
            Assert.Equal(10, f.MaxLevel);
            Assert.All(f.Levels, l => Assert.True(l.Cost > 0 && l.Days > 0 && l.Upkeep > 0 && l.Lifespan > 0, f.Key));
            // a higher level costs more to build and to run
            for (int i = 1; i < f.Levels.Count; i++) Assert.True(f.Levels[i].Cost > f.Levels[i - 1].Cost && f.Levels[i].Upkeep >= f.Levels[i - 1].Upkeep, f.Key);
            // early levels are cheap and give most of the effect: a small club gets something for little money
            Assert.True(f.Level(1).Cost <= 60_000, f.Key);
            foreach (var e in f.Level(10).Gives)
            {
                double early = f.Level(3).Gives.Single(x => x.Channel == e.Channel).Amount;
                Assert.InRange(early / e.Amount, 0.45, 0.65);
            }
        });
        Assert.Equal("Undersoil heating", cat.Facility("undersoil-heating").Name);
        Assert.Null(cat.Find("moat"));
        Assert.Throws<KeyNotFoundException>(() => cat.Facility("moat"));
    }

    [Fact(DisplayName = "2a A catalogue with a bad facility is refused, naming the problem")]
    public void Catalogue_checks()
    {
        var e = Assert.Throws<FormatException>(() => Catalogue.Parse(Json(j => j.Replace("\"category\": \"media\"", "\"category\": \"moats\""))));
        Assert.Contains("isn't a facility category", e.Message);
        e = Assert.Throws<FormatException>(() => Catalogue.Parse(Json(j => j.Replace("\"channel\": \"media.income\"", "\"channel\": \"media.fame\""))));
        Assert.Contains("'media.fame', which isn't a channel", e.Message);
        e = Assert.Throws<FormatException>(() => Catalogue.Parse(Json(j =>
        {
            // rename the facility itself, not the levels that need it
            int at = j.IndexOf("\"key\": \"cctv\",", StringComparison.Ordinal);
            return string.Concat(j.AsSpan(0, at), "\"key\": \"cameras\",", j.AsSpan(at + "\"key\": \"cctv\",".Length));
        })));
        Assert.Contains("needs 'cctv', which isn't a facility", e.Message);
    }

    [Fact(DisplayName = "2a Generated grounds start with the facilities of their division, higher divisions better equipped, prerequisites met")]
    public void Starting_facilities()
    {
        var w = WorldGenerator.Generate(77);
        double Levels(int tier) => w.Clubs.Where(c => w.Tier(c.Id) == tier).Average(c => c.Facilities.Sum(f => f.Level));
        Assert.True(Levels(1) > Levels(2) && Levels(2) > Levels(3));
        foreach (var club in w.Clubs)
        {
            int tier = w.Tier(club.Id);
            Assert.Equal(Catalogue.Current.Facilities.Where(f => f.StartLevel(tier) > 0).Select(f => (f.Key, f.StartLevel(tier))),
                         club.Facilities.Select(f => (f.Key, f.Level)));
            foreach (var f in club.Facilities)
                foreach (var n in Catalogue.Current.Facility(f.Key).Level(f.Level).Needs)
                    Assert.True(StadiumFacilities.LevelOf(club, n.Key) >= n.Level, $"{club.Name}: {f.Key} needs {n.Key}");
            Assert.InRange(club.Facilities.Select(f => f.Condition).DefaultIfEmpty(0.9).Min(), 0.0, 1.0);
        }
    }

    [Fact(DisplayName = "2a Building a facility level: paid up front, finished on its day, at full condition, with a message")]
    public void Build_and_finish()
    {
        var (w, sim, club) = Rich();
        club.Facilities.RemoveAll(f => f.Key == "solar");
        Assert.Equal(0, StadiumFacilities.LevelOf(club, "solar"));
        var level1 = Catalogue.Current.Facility("solar").Level(1);
        long before = club.Balance;

        var r = StadiumFacilities.Upgrade(w, club.Id, "solar");
        Assert.True(r.Ok, r.Message);
        Assert.Equal(before - level1.Cost, club.Balance);
        var p = Assert.Single(w.Projects, x => x.Work == StadiumWork.Facility);
        Assert.Equal(("solar", 1, ProjectStatus.InProgress, w.Date.AddDays(level1.Days)), (p.Facility, p.FacilityLevel, p.Status, p.End));
        Assert.Equal("one panel array (solar panels, level 1)", StadiumFacilities.Describe(p));

        // one level at a time for each facility
        var again = StadiumFacilities.Upgrade(w, club.Id, "solar");
        Assert.False(again.Ok);
        Assert.StartsWith("Level 1 is being built", again.Message);

        sim.AdvanceDays(level1.Days);
        Assert.Equal(ProjectStatus.Complete, p.Status);
        var built = club.Facilities.Single(f => f.Key == "solar");
        Assert.Equal((1, 1.0, (DateOnly?)p.End), (built.Level, built.Condition, built.Built));
        Assert.Contains(w.Career!.Inbox, i => i.Title == "Solar panels finished");
        // the club's facilities stay in catalogue order
        var order = Catalogue.Current.Facilities.Select(f => f.Key).ToList();
        Assert.Equal(club.Facilities.Select(f => order.IndexOf(f.Key)).Order(), club.Facilities.Select(f => order.IndexOf(f.Key)));

        Assert.True(StadiumFacilities.Upgrade(w, club.Id, "solar").Ok);
        sim.AdvanceDays(Catalogue.Current.Facility("solar").Level(2).Days);
        Assert.Equal(2, StadiumFacilities.LevelOf(club, "solar"));
        club.Facilities.Single(f => f.Key == "solar").Level = 10;
        Assert.Equal("Already at the top level: energy-positive ground.", StadiumFacilities.Next(w, club.Id, "solar").Why);
    }

    [Fact(DisplayName = "2a A facility level waits for what it needs; money and the board are checked as for the stands")]
    public void Needs_money_and_board()
    {
        var (w, _, club) = Rich();
        club.Facilities.RemoveAll(f => f.Key is "undersoil-heating" or "grow-lights");
        var (next, why) = StadiumFacilities.Next(w, club.Id, "grow-lights");
        Assert.Null(next);
        Assert.Equal("Needs undersoil heating at level 3 (partial heating) first.", why);
        Assert.False(StadiumFacilities.Upgrade(w, club.Id, "grow-lights").Ok);
        Assert.False(StadiumFacilities.Upgrade(w, club.Id, "moat").Ok);

        club.Balance = 10_000;
        var poor = StadiumFacilities.Upgrade(w, club.Id, "solar");
        Assert.False(poor.Ok);
        Assert.Contains("the club has £10,000", poor.Message);

        // above the manager's authority, an unhappy board says no, and the refusal is recorded
        club.Balance = 200_000_000;
        club.Board.Confidence = 20;
        club.Facilities.RemoveAll(f => f.Key is "vip-lounge" or "hospitality-suites");
        club.Facilities.Add(new Facility { Key = "vip-lounge", Level = 10 });
        club.Facilities.Add(new Facility { Key = "hospitality-suites", Level = 9 });
        Assert.True(Catalogue.Current.Facility("hospitality-suites").Level(10).Cost > Stadium.Authority(w.Tier(club.Id)));
        var no = StadiumFacilities.Upgrade(w, club.Id, "hospitality-suites");
        Assert.False(no.Ok);
        Assert.Contains(w.Projects, p => p.Facility == "hospitality-suites" && p.Status == ProjectStatus.Rejected);
        Assert.Equal(9, StadiumFacilities.LevelOf(club, "hospitality-suites"));
    }

    [Fact(DisplayName = "2a Facilities build alongside each other and alongside work on the stands")]
    public void Alongside_stand_work()
    {
        var (w, _, club) = Rich();
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, "solar").Ok);
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, "heating-efficiency").Ok);
        Assert.True(Stadium.Expand(w, club.Id, StandSide.North, 1_000).Ok);
        Assert.False(Stadium.Expand(w, club.Id, StandSide.South, 1_000).Ok);
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, "rainwater").Ok);
        Assert.Equal(3, w.Projects.Count(p => p.Work == StadiumWork.Facility && p.Status == ProjectStatus.InProgress));
        // stand work never offers a facility
        Assert.Equal("Facilities are built from the Facilities page.", Stadium.Plan(w, club.Id, StandSide.North, StadiumWork.Facility).Why);
    }

    [Fact(DisplayName = "2a Facilities and facility work are saved and read back exactly, and the command replays")]
    public void Saved_and_replayed()
    {
        using var dir = new TempDir();
        var (w, sim, club) = Rich();
        var session = new GameSession(w);
        Assert.True(session.Execute(new UpgradeFacility("solar")).Ok);
        sim.AdvanceDays(3);
        var meta = SaveFile.Write(w, dir.File("f.db"), "test", new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc));
        var (back, _) = SaveFile.Read(dir.File("f.db"));
        Assert.Equal(meta.WorldHash, back.ComputeHash());
        Assert.Null(WorldComparer.FirstDifference(w, back));
        var p = Assert.Single(back.Projects, x => x.Work == StadiumWork.Facility);
        Assert.Equal(("solar", 2), (p.Facility, p.FacilityLevel));

        string json = System.Text.Json.JsonSerializer.Serialize<GameCommand>(new UpgradeFacility("solar"));
        Assert.Contains("upgrade-facility", json);
        Assert.Equal(new UpgradeFacility("solar"), System.Text.Json.JsonSerializer.Deserialize<GameCommand>(json));
    }

    [Fact(DisplayName = "2a An older save gets the facilities its division starts with, in its stands' condition")]
    public void Older_saves_get_facilities()
    {
        using var dir = new TempDir();
        string path = dir.File("old.db");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "golden", "v2-infra-1a.db"), path);
        var (w, _) = SaveFile.Read(path);
        Assert.All(w.Clubs, c =>
        {
            int tier = w.Tier(c.Id);
            Assert.Equal(Catalogue.Current.Facilities.Where(f => f.StartLevel(tier) > 0).Select(f => f.Key), c.Facilities.Select(f => f.Key));
            var built = c.Stands.Where(s => s.Status != StandStatus.Empty).ToList();
            double condition = Math.Round(built.Count == 0 ? 0.9 : built.Average(s => s.Condition), 2);
            Assert.All(c.Facilities, f => Assert.Equal(condition, f.Condition, 6));
            Assert.All(c.Facilities, f => Assert.Null(f.Built));
        });
        Assert.All(w.Projects, p => Assert.Null(p.Facility));
    }

    [Fact(DisplayName = "2a The Facilities page lists the seven categories, filters by pill, and builds the chosen facility")]
    public async Task Facilities_page()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        var page = shell.Facilities;
        Assert.Equal(["Overview", "Projects", "Stadium", "Facilities", "Training centre", "Youth academy", "Estate", "Ground rules"], shell.Groups.Single(g => g.Title == "Grounds").Items.Select(i => i.Title));
        shell.NavigateTo("Facilities");
        Assert.Equal("Grounds › Facilities", shell.Breadcrumb);
        page.Refresh(shell.World);

        Assert.Equal(Catalogue.Categories.Select(c => c.Name), page.Groups.Select(g => g.Name));
        Assert.Equal(4, page.Tiles.Count);
        page.SelectedSubTab = 7;
        Assert.Equal("Sustainability", Assert.Single(page.Groups).Name);

        var solar = page.Groups[0].Rows.Single(r => r.Key == "solar");
        solar.Pick!.Execute(null);
        Assert.Same(solar, page.Selected);
        Assert.True(solar.IsSelected);
        Assert.True(page.HasNext);
        Assert.Equal("Level 2: Panels on the club shop", page.NextTitle);
        Assert.Contains(page.NextFacts, f => f.Label == "Upkeep a year");
        Assert.Contains("Running costs", page.NextGives);

        await page.BuildCommand.ExecuteAsync(null);
        Assert.True(page.HasFeedback);
        Assert.Equal("good", page.FeedbackKind);
        Assert.Equal("solar", page.Selected?.Key);
        Assert.StartsWith("Building, ready", page.Selected!.Status);
        Assert.False(page.HasNext);
        Assert.StartsWith("Level 2 is being built", page.NoNext);
        Assert.Contains(shell.Stadium.Projects, r => r.Stand == "Facilities");
        Assert.Null(shell.Stadium.Busy);
    }

    [Fact(DisplayName = "2a art The ground drawing carries each facility's level, so the picture can show it")]
    public void Drawing_has_facilities()
    {
        var (_, _, club) = Rich();
        var scene = GroundScene.Of(GroundDrawing.Of(club, 0));
        Assert.Equal(club.Facilities.Count(f => f.Level > 0), scene.Facilities.Count);
        Assert.All(club.Facilities.Where(f => f.Level > 0), f => Assert.Equal(f.Level, scene.Level(f.Key)));
        Assert.Equal(0, scene.Level("moat"));
        Assert.Equal(0, GroundScene.Of(new GroundDrawing([])).Level("catering"));
    }

    [Fact(DisplayName = "2a art The Facilities page draws the ground with a pin for each facility it has, by category, and a pin picks it")]
    public async Task Facilities_page_pins()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        var page = shell.Facilities;
        page.SelectedSubTab = 0;
        page.Refresh(shell.World);

        Assert.NotNull(page.Drawing);
        Assert.Equal(GroundLooks.Current, page.Look);
        var built = club.Facilities.Where(f => f.Level > 0 && Catalogue.Categories.Any(c => c.Key == Catalogue.Current.Facility(f.Key).Category))
            .Select(f => f.Key).ToList();
        Assert.Equal(built.Order(), page.Pins.Select(p => p.Key).Order());
        Assert.All(page.Pins, p => Assert.Equal(StadiumFacilities.LevelOf(club, p.Key), p.Level));

        // A category shows only its pins, and the same drawing (it isn't drawn again for a new category).
        var drawing = page.Drawing;
        page.SelectedSubTab = 1;
        Assert.Same(drawing, page.Drawing);
        Assert.All(page.Pins, p => Assert.Equal("pitch", Catalogue.Current.Facility(p.Key).Category));

        var pin = page.Pins[^1];
        pin.Pick();
        Assert.Equal(pin.Key, page.Selected?.Key);
        Assert.Equal(pin.Key, page.SelectedKey);
        Assert.StartsWith($"{pin.Name}: level {pin.Level}, ", pin.Tip);
    }
}
