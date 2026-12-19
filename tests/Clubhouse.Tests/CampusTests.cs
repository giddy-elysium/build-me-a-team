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
}
