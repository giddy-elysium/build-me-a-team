using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;
using Microsoft.Data.Sqlite;

namespace Clubhouse.Tests;

/// <summary>Grounds 2.0 slice G4a: campus sites, layouts and plots, and where each building stands.</summary>
public sealed class CampusTests
{
    /// <summary>A career club with money and a happy board, training at the stadium, with no sports science or boarding yet.</summary>
    static (World World, Club Club) AtStadium()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        club.TrainingGround = null;
        club.Facilities.RemoveAll(f => f.Key is "sports-science" or "boarding");
        if (club.Facilities.FirstOrDefault(f => f.Key == "gym") is { Level: < 2 } gym) gym.Level = 2;
        club.Campus.Clear();
        Campus.PlaceAll(w, club);
        return (w, club);
    }

    static void Day(World w)
    {
        w.Date = w.Date.AddDays(1);
        Stadium.Daily(w);
    }

    [Fact(DisplayName = "G4a Every layout's plots are inside its site, don't overlap, and fit every campus building")]
    public void Layouts_are_sound()
    {
        foreach (var layout in Campus.Layouts)
        {
            Assert.Equal(layout.Plots.Count, layout.Plots.Select(p => p.Id).Distinct().Count());
            foreach (var p in layout.Plots)
            {
                Assert.True(p.X0 >= layout.Bounds[0] && p.Y0 >= layout.Bounds[1] && p.X1 <= layout.Bounds[2] && p.Y1 <= layout.Bounds[3], $"{layout.Key} {p.Id} is off the site");
                Assert.True(p.W > 0 && p.D > 0);
                if (p.Kind == PlotKind.Building) Assert.Equal(Campus.Dimensions(p.Size), (p.W, p.D));
                foreach (var q in layout.Plots.Where(q => q != p))
                    Assert.False(p.X0 < q.X1 && q.X0 < p.X1 && p.Y0 < q.Y1 && q.Y0 < p.Y1, $"{layout.Key} {p.Id} overlaps {q.Id}");
            }
        }
        // the plot sizes agree with the art's, and every building with art needs a plot
        foreach (var (facility, size) in Campus.Needs)
            Assert.Equal(size.ToString().ToLowerInvariant(), ArtCatalogue.Current.Building(facility)!.Plot);
        foreach (var b in ArtCatalogue.Current.Buildings) Assert.True(Campus.Needs.ContainsKey(b.Facility), b.Facility);
        Assert.Equal(ArtCatalogue.PlotSizes["small"], Campus.Dimensions(PlotSize.Small));
        Assert.Equal(ArtCatalogue.PlotSizes["medium"], Campus.Dimensions(PlotSize.Medium));
        Assert.Equal(ArtCatalogue.PlotSizes["large"], Campus.Dimensions(PlotSize.Large));

        // the shared site takes every building; each training-ground layout takes its own campus's
        var all = Campus.Defaults(false, Campus.Needs.Keys);
        Assert.Equal(Campus.Needs.Count, all.Count);
        Assert.All(all, p => Assert.Equal(CampusSite.Stadium, p.Site));
        var own = Campus.Defaults(true, Campus.Needs.Keys);
        Assert.Equal(Campus.Needs.Count, own.Count);
        foreach (var p in own)
            Assert.NotNull((Campus.KindOf(p.Facility) == CampusKind.Senior ? Campus.Large : Campus.Standard).Plot(p.Plot));
        Assert.Equal(CampusKind.Academy, Campus.KindOf("boarding"));
        Assert.Equal(CampusKind.Senior, Campus.KindOf("gym"));
    }

    [Fact(DisplayName = "G4a A new building goes on the plot picked, or the closest free fit; taken, small or unknown plots are refused")]
    public void Placement_rules()
    {
        var (w, club) = AtStadium();
        Assert.Null(Campus.PlacementOf(club, "sports-science"));
        var free = Campus.FreePlots(club, "sports-science");
        Assert.NotEmpty(free);
        Assert.All(free, p => Assert.Null(Campus.FacilityOn(club, p.Id)));
        Assert.Equal(PlotSize.Small, free[0].Size); // the closest fit comes first

        // a plot that's taken, one that's too small, one that isn't in this layout
        string taken = Campus.PlacementOf(club, "gym")!.Plot;
        Assert.Contains("is taken by the", Campus.CantPlace(club, "sports-science", taken));
        Assert.Contains("too small", Campus.CantPlace(club, "boarding", Campus.Small.Plots.First(p => p.Kind == PlotKind.Building && p.Size == PlotSize.Small && Campus.FacilityOn(club, p.Id) is null).Id));
        Assert.Contains("no plot", Campus.CantPlace(club, "sports-science", "L-B5"));
        Assert.Contains("isn't a building", Campus.CantPlace(club, "training-pitches", free[0].Id));
        Assert.False(StadiumFacilities.Upgrade(w, club.Id, "sports-science", plot: taken).Ok);
        Assert.Null(StadiumFacilities.Building(w, club.Id, "sports-science"));

        // the manager's pick: a plot that isn't the automatic choice
        var pick = free[^1];
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, "sports-science", plot: pick.Id).Ok);
        Assert.Equal(pick.Id, Campus.PlacementOf(club, "sports-science")!.Plot);
        Assert.Equal(CampusSite.Stadium, Campus.PlacementOf(club, "sports-science")!.Site);

        // calling off the first level gives the plot back
        var p = StadiumFacilities.Building(w, club.Id, "sports-science")!;
        Assert.True(Projects.Cancel(w, club.Id, p.Id).Ok);
        Assert.Null(Campus.PlacementOf(club, "sports-science"));

        // with no pick, the closest free fit; it stays there as it grows
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, "sports-science").Ok);
        Assert.Equal(free[0].Id, Campus.PlacementOf(club, "sports-science")!.Plot);
        while (StadiumFacilities.Building(w, club.Id, "sports-science") is not null) Day(w);
        Assert.Equal(1, StadiumFacilities.LevelOf(club, "sports-science"));
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, "sports-science").Ok);
        var again = StadiumFacilities.Building(w, club.Id, "sports-science")!;
        Assert.True(Projects.Cancel(w, club.Id, again.Id).Ok);
        Assert.Equal(free[0].Id, Campus.PlacementOf(club, "sports-science")!.Plot);
        Assert.Single(club.Campus, c => c.Facility == "sports-science");

        // the command carries the plot
        string json = System.Text.Json.JsonSerializer.Serialize<GameCommand>(new UpgradeFacility("gym", Plot: "S-B4"));
        Assert.Contains("S-B4", json);
        Assert.Equal(new UpgradeFacility("gym", Plot: "S-B4"), System.Text.Json.JsonSerializer.Deserialize<GameCommand>(json));
        Assert.DoesNotContain("plot", System.Text.Json.JsonSerializer.Serialize<GameCommand>(new UpgradeFacility("gym")), StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "G4a New worlds place every campus building by the fixed rule, the same every time")]
    public void New_worlds_place_buildings()
    {
        var a = WorldGenerator.Generate(20261219);
        var b = WorldGenerator.Generate(20261219);
        foreach (var club in a.Clubs)
        {
            var built = club.Facilities.Where(f => f.Level > 0 && Campus.Needs.ContainsKey(f.Key)).Select(f => f.Key).ToHashSet();
            Assert.Equal(built.Order(), club.Campus.Select(p => p.Facility).Order());
            Assert.All(club.Campus, p => Assert.Equal(Campus.SiteOf(club), p.Site));
            Assert.Equal(club.Campus.Select(p => (p.Site, p.Plot, p.Facility)),
                         Campus.Defaults(club.TrainingGround is not null, built).Select(p => (p.Site, p.Plot, p.Facility)));
            Assert.Equal(club.Campus.Select(p => (p.Plot, p.Facility)), b.Club(club.Id).Campus.Select(p => (p.Plot, p.Facility)));
        }
        Assert.Contains(a.Clubs, c => c.TrainingGround is not null && c.Campus.Count > 0);
        Assert.Contains(a.Clubs, c => c.TrainingGround is null && c.Campus.Count > 0);
    }

    [Fact(DisplayName = "G4a When the training ground opens, the campus buildings move to its layouts")]
    public void Training_ground_moves_buildings()
    {
        var (w, club) = AtStadium();
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, "sports-science").Ok);
        Assert.All(club.Campus, p => Assert.Equal(CampusSite.Stadium, p.Site));
        Assert.True(TrainingGround.Build(w, club.Id).Ok);
        while (club.TrainingGround is null) Day(w);
        Assert.NotEmpty(club.Campus);
        Assert.All(club.Campus, p => Assert.Equal(CampusSite.TrainingGround, p.Site));
        foreach (var p in club.Campus)
            Assert.NotNull(Campus.LayoutOf(club, Campus.KindOf(p.Facility)).Plot(p.Plot));
        // work under way moved with it
        Assert.NotNull(Campus.PlacementOf(club, "sports-science"));
    }

    [Fact(DisplayName = "G4a Plots keep through a save, and a v15 save places its buildings by the fixed rule")]
    public void Saves()
    {
        using var dir = new TempDir();
        var (w, club) = AtStadium();
        var pick = Campus.FreePlots(club, "sports-science")[^1];
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, "sports-science", plot: pick.Id).Ok);
        string path = dir.File("g4a.db");
        SaveFile.Write(w, path, "test", new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc));
        var (back, _) = SaveFile.Read(path);
        Assert.Equal(WorldHash.Compute(w), WorldHash.Compute(back));
        Assert.Equal(pick.Id, Campus.PlacementOf(back.Club(club.Id), "sports-science")!.Plot);

        // a v15 save: no campus_plot table; every club's buildings, built or being built, are placed
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DROP TABLE campus_plot; UPDATE save_meta SET value = '15' WHERE key = 'schema_version'; PRAGMA user_version=15;";
            cmd.ExecuteNonQuery();
        }
        var (old, _) = SaveFile.Read(path);
        foreach (var o in old.Clubs)
        {
            var have = o.Facilities.Where(f => f.Level > 0).Select(f => f.Key)
                .Concat(old.Projects.Where(p => p.Club == o.Id && p.Booked && p.Work == StadiumWork.Facility).Select(p => p.Facility!));
            Assert.Equal(Campus.Defaults(o.TrainingGround is not null, have).Select(p => (p.Site, p.Plot, p.Facility)).Order(),
                         o.Campus.Select(p => (p.Site, p.Plot, p.Facility)).Order());
        }
        var mine = old.Club(club.Id);
        Assert.NotNull(Campus.PlacementOf(mine, "sports-science"));
        Assert.Equal(PlotSize.Small, Campus.Small.Plot(Campus.PlacementOf(mine, "sports-science")!.Plot)!.Size);
    }

    // ---------------------------------------------------------------- G4b: the Training centre page as a campus

    [Fact(DisplayName = "G4b AC-126 Given a gym upgrade from level 4 to 5, the gym's outside changes (a new stage); from 5 to 6 it doesn't, but a detail does")]
    public void Gym_stages()
    {
        var (w, club) = AtStadium();
        var gym = club.Facilities.First(f => f.Key == "gym");
        BuildingLook Drawn(int level)
        {
            gym.Level = level;
            var scene = CampusScene.Of(w, club.Id, CampusKind.Senior);
            return Assert.Single(scene.Pieces, p => p.Facility == "gym").Look!;
        }
        var four = Drawn(4);
        var five = Drawn(5);
        var six = Drawn(6);
        Assert.NotEqual(four.Stage, five.Stage);
        Assert.NotEqual(four.Outline, five.Outline);
        Assert.Equal(five.Stage, six.Stage);
        Assert.Equal(five.Outline, six.Outline);
        Assert.NotEqual(five.Details.Select(d => d.Part).Order(), six.Details.Select(d => d.Part).Order());
        // and the scene is drawn again for each, since what it shows changed
        gym.Level = 5;
        string v5 = CampusScene.Of(w, club.Id, CampusKind.Senior).Version;
        gym.Level = 6;
        Assert.NotEqual(v5, CampusScene.Of(w, club.Id, CampusKind.Senior).Version);
    }

    [Fact(DisplayName = "G4b The campus shows every plot: buildings from their art, pitches by level, building work in its phase, and planned work as a ghost")]
    public void Scene_shows_the_campus()
    {
        var (w, club) = AtStadium();
        var scene = CampusScene.Of(w, club.Id, CampusKind.Senior);
        Assert.Equal(Campus.Small.Plots.Count, scene.Pieces.Count);
        Assert.True(scene.Shared);
        foreach (var p in club.Campus)
        {
            var piece = scene.Piece(p.Plot)!;
            Assert.Equal(p.Facility, piece.Facility);
            Assert.Equal(Campus.KindOf(p.Facility) == CampusKind.Senior, piece.Ours);
        }
        int pitches = ArtCatalogue.Current.PitchesOf("training-pitches")!.PitchesAt(StadiumFacilities.LevelOf(club, "training-pitches"));
        Assert.Equal(Math.Min(pitches, 2), scene.Pieces.Count(p => p.Kind == PlotKind.Pitch && p.Facility == "training-pitches" && p.InUse));

        // a preview draws the building as a ghost on the plot picked
        var free = Campus.FreePlots(club, "sports-science");
        var ghost = CampusScene.Of(w, club.Id, CampusKind.Senior, "sports-science", free[^1].Id).Piece(free[^1].Id)!;
        Assert.True(ghost.Preview);
        Assert.Equal("sports-science", ghost.Facility);

        // building work is drawn in its phase, and the phase follows the work
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, "sports-science").Ok);
        string plot = Campus.PlacementOf(club, "sports-science")!.Plot;
        var start = CampusScene.Of(w, club.Id, CampusKind.Senior).Piece(plot)!;
        var p0 = StadiumFacilities.Building(w, club.Id, "sports-science")!;
        Assert.Equal("site", start.Look?.Phase ?? "site");
        w.Date = p0.Start.AddDays((p0.End.DayNumber - p0.Start.DayNumber) / 2);
        var middle = CampusScene.Of(w, club.Id, CampusKind.Senior).Piece(plot)!;
        Assert.Contains("being built", middle.Tip);
        Assert.NotEqual(start.Tip, middle.Tip);

        // work planned for later is a ghost on its plot
        var (w2, club2) = AtStadium();
        Assert.True(StadiumFacilities.Upgrade(w2, club2.Id, "sports-science", terms: new ProjectTerms(StartOn: w2.Date.AddDays(30))).Ok);
        var planned = CampusScene.Of(w2, club2.Id, CampusKind.Senior).Piece(Campus.PlacementOf(club2, "sports-science")!.Plot)!;
        Assert.True(planned.Preview);
        Assert.Contains("planned", planned.Tip);
    }

    [Fact(DisplayName = "G4b The Training centre page picks buildings and plots on the campus, previews a new building on the plot chosen, and builds it there")]
    public async Task Page_places_buildings()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        club.TrainingGround = null;
        club.Facilities.RemoveAll(f => f.Key == "sports-science");
        if (club.Facilities.FirstOrDefault(f => f.Key == "gym") is { Level: < 2 } gym) gym.Level = 2;
        club.Campus.Clear();
        Campus.PlaceAll(shell.World, club);
        var page = shell.Training;
        shell.NavigateTo("Training centre");
        page.Refresh(shell.World);
        Assert.True(page.ShowCampus);
        Assert.False(shell.Facilities.ShowCampus);
        Assert.NotNull(page.CampusDrawing);
        Assert.Equal("The training ground, beside the stadium", page.CampusTitle);

        // clicking the gym's plot opens the gym, and says where it stands
        string gymPlot = Campus.PlacementOf(club, "gym")!.Plot;
        page.PickPlot(gymPlot);
        Assert.Equal("gym", page.Selected!.Key);
        Assert.Equal(gymPlot, page.SelectedPlot);
        Assert.Contains($"Stands on plot {gymPlot}", page.PlotText);
        Assert.False(page.ChoosesPlot);
        Assert.NotEmpty(page.LookText);

        // clicking a pitch opens the pitches
        string pitch = page.CampusDrawing!.Pieces.First(p => p.Kind == PlotKind.Pitch && p.Facility == "training-pitches").Id;
        page.PickPlot(pitch);
        Assert.Equal("training-pitches", page.Selected!.Key);

        // a new building: the free plots that fit, closest first; picking one on the picture previews it there
        page.Selected = page.Groups.SelectMany(g => g.Rows).First(r => r.Key == "sports-science");
        Assert.True(page.ChoosesPlot);
        Assert.Equal(Campus.FreePlots(club, "sports-science").Select(p => p.Id), page.PlotChoices.Select(c => c.Id));
        Assert.Equal(page.PlotChoices[0], page.ChosenPlot);
        string other = page.PlotChoices[^1].Id;
        page.PickPlot(other);
        Assert.Equal(other, page.ChosenPlot!.Id);
        Assert.Equal(other, page.SelectedPlot);
        var ghost = page.CampusDrawing!.Piece(other)!;
        Assert.True(ghost.Preview);
        Assert.Equal("sports-science", ghost.Facility);

        // a free plot that is too small for the chosen building only says what would fit it
        var tooSmall = Campus.Small.Plots.FirstOrDefault(p => p.Kind == PlotKind.Building && Campus.FacilityOn(club, p.Id) is null && !Campus.Fits(p, "sports-science"));
        if (tooSmall is not null)
        {
            page.PickPlot(tooSmall.Id);
            Assert.Equal(other, page.ChosenPlot!.Id);
            Assert.StartsWith($"Plot {tooSmall.Id} is free", page.PlotText);
        }

        // building it puts it on the plot chosen
        await page.BuildCommand.ExecuteAsync(null);
        Assert.Equal(other, Campus.PlacementOf(club, "sports-science")!.Plot);
        page.Refresh(shell.World);
        Assert.False(page.ChoosesPlot);
        Assert.False(page.CampusDrawing!.Piece(other)!.Preview);
        Assert.Contains("being built", page.CampusDrawing!.Piece(other)!.Tip);
    }

    // ---------------------------------------------------------------- G4c: pitches by level, the all-weather pitch and the indoor hall

    /// <summary>A career club with its own training ground and its training pitches at a level.</summary>
    static (World World, Club Club) WithPitches(int level)
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.TrainingGround = TrainingGround.Founded;
        var pitches = club.Facilities.FirstOrDefault(f => f.Key == "training-pitches");
        if (pitches is null) club.Facilities.Add(pitches = new Facility { Key = "training-pitches" });
        pitches.Level = level;
        club.Campus.Clear();
        Campus.PlaceAll(w, club);
        return (w, club);
    }

    [Fact(DisplayName = "G4c AC-125 Given a pitch facility at level 10, eight full-size pitches are drawn; at level 1, one")]
    public void Pitches_by_level()
    {
        var art = ArtCatalogue.Current.PitchesOf("training-pitches")!;
        for (int level = 1; level <= 10; level++)
        {
            var (w, club) = WithPitches(level);
            var scene = CampusScene.Of(w, club.Id, CampusKind.Senior);
            var pitches = scene.Pieces.Where(p => p.Kind == PlotKind.Pitch && p.InUse).ToList();
            Assert.Equal(art.PitchesAt(level), pitches.Count);
            Assert.All(pitches, p => Assert.Equal(PlotSize.Large, p.Plot.Size));
            Assert.Equal(art.FloodlitAt(level), pitches.Count(p => p.Floodlit));
            Assert.Equal(art.AllWeatherAt(level) ? 1 : 0, pitches.Count(p => p.Surface == "3g"));
            Assert.Equal(art.KeepersAt(level), scene.Pieces.Single(p => p.Kind == PlotKind.Keepers).InUse);
            var hall = scene.Pieces.Single(p => p.Kind == PlotKind.Hall);
            Assert.Equal(art.IndoorAt(level) || art.HallAt(level), hall.InUse);
            Assert.Equal(art.HallAt(level), hall.Full);
        }
        Assert.Equal(8, art.PitchesAt(10));
        Assert.Equal(1, art.PitchesAt(1));
    }

    [Fact(DisplayName = "G4c The all-weather pitch and the indoor pitch and hall are levels of the catalogue, with effects on the existing channels")]
    public void All_weather_and_indoor_are_levels()
    {
        var channels = Catalogue.Channels.Select(c => c.Key).ToHashSet();
        foreach (var (facility, words) in new[] { ("training-pitches", new[] { "all-weather", "indoor" }), ("academy-pitches", new[] { "all-weather", "indoor" }) })
        {
            var def = Catalogue.Current.Facility(facility);
            var art = ArtCatalogue.Current.PitchesOf(facility)!;
            Assert.Contains(words[0], def.Level(art.AllWeatherFrom).Name, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(words[1], def.Level(art.IndoorFrom).Name, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(words[1], def.Level(art.HallFrom).Name, StringComparison.OrdinalIgnoreCase);
            foreach (int level in new[] { art.AllWeatherFrom, art.IndoorFrom, art.HallFrom })
            {
                Assert.NotEmpty(def.Level(level).Gives);
                Assert.All(def.Level(level).Gives, g => Assert.Contains(g.Channel, channels));
            }
        }
    }

    [Fact(DisplayName = "G4c The Training centre page says what the pitches have and what the next level adds")]
    public async Task Page_describes_pitches()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        club.TrainingGround = TrainingGround.Founded;
        club.Facilities.First(f => f.Key == "training-pitches").Level = 6;
        club.Campus.Clear();
        Campus.PlaceAll(shell.World, club);
        var page = shell.Training;
        shell.NavigateTo("Training centre");
        page.Refresh(shell.World);
        page.Selected = page.Groups.SelectMany(g => g.Rows).First(r => r.Key == "training-pitches");
        Assert.Equal("The training ground", page.CampusTitle);
        Assert.Contains("4 of the 8 pitch plots", page.PlotText);
        Assert.Contains("Level 7 adds", page.LookText);
        Assert.Contains("an all-weather pitch", page.LookText);
    }
}
