using Clubhouse.App;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Estate;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 3a: the generated estate map round each ground, and the Estate page.</summary>
public sealed class EstateTests
{
    [Fact(DisplayName = "3a The same seed and club always give the same map; other clubs get other maps")]
    public void Maps_are_repeatable()
    {
        var a = EstateGenerator.Generate(42, new ClubId(3), Setting.Town);
        var b = EstateGenerator.Generate(42, new ClubId(3), Setting.Town);
        var other = EstateGenerator.Generate(42, new ClubId(4), Setting.Town);
        bool same = true, differs = false;
        for (int y = 0; y < EstateMap.Size; y++)
            for (int x = 0; x < EstateMap.Size; x++)
            {
                same &= a[x, y] == b[x, y];
                differs |= a[x, y] != other[x, y];
            }
        Assert.True(same);
        Assert.True(differs);
        Assert.Equal(a.Parcels, b.Parcels);
    }

    [Theory(DisplayName = "3a A map has the ground in the middle ringed by a road, roads out to the edges, and every other square in a plot")]
    [InlineData(Setting.City)]
    [InlineData(Setting.Town)]
    [InlineData(Setting.NewTown)]
    [InlineData(Setting.Rural)]
    public void Map_layout(Setting setting)
    {
        for (int club = 0; club < 6; club++)
        {
            var map = EstateGenerator.Generate(7, new ClubId(club), setting);
            var (gx, gy, gw, gh) = map.Ground;
            Assert.Equal((EstateMap.Size / 2, EstateMap.Size / 2), (gx + gw / 2, gy + gh / 2));
            for (int x = gx - 1; x <= gx + gw; x++)
            {
                Assert.Equal(LandUse.Road, map[x, gy - 1].Use);
                Assert.Equal(LandUse.Road, map[x, gy + gh].Use);
            }
            // the ground is reached from every side
            Assert.Equal(LandUse.Road, map[gx + gw / 2, 0].Use);
            Assert.Equal(LandUse.Road, map[0, gy + gh / 2].Use);
            for (int y = 0; y < EstateMap.Size; y++)
                for (int x = 0; x < EstateMap.Size; x++)
                {
                    var t = map[x, y];
                    if (t.Use is LandUse.Road or LandUse.Rail or LandUse.Water or LandUse.Ground) Assert.Equal(-1, t.Parcel);
                    else
                    {
                        var p = map.Parcels[t.Parcel];
                        Assert.True(p.Contains(x, y));
                        Assert.Equal(p.Use, t.Use);
                    }
                }
            Assert.All(map.Parcels, p =>
            {
                Assert.InRange(p.W, 1, 4);
                Assert.InRange(p.H, 1, 4);
                Assert.InRange(p.Reserve, 0.85, 1.0);
                if (p.Use is LandUse.Park) Assert.True(p.Protected);
                if (p.Protected) Assert.False(p.ForSale);
            });
        }
    }

    [Fact(DisplayName = "3a Cities are built up and the country is open; top-division clubs are in cities and towns")]
    public void Settings()
    {
        double Built(Setting s) => Enumerable.Range(0, 10).Average(c =>
        {
            var map = EstateGenerator.Generate(5, new ClubId(c), s);
            return map.Parcels.Where(p => p.Use is LandUse.Houses or LandUse.Shops or LandUse.Industry).Sum(p => p.Area)
                   / (double)map.Parcels.Sum(p => p.Area);
        });
        Assert.True(Built(Setting.City) > Built(Setting.Town));
        Assert.True(Built(Setting.Town) > Built(Setting.Rural));

        var (w, _) = TestWorlds.New();
        Assert.All(w.Clubs.Where(c => w.Tier(c.Id) == 1), c => Assert.True(c.Setting is Setting.City or Setting.Town));
        Assert.All(w.Clubs, c => Assert.Equal(EstateGenerator.SettingFor(w.Seed, c.Id, w.Tier(c.Id)), c.Setting));
        Assert.Same(EstateMap.Of(w, w.Clubs[0]), EstateMap.Of(w, w.Clubs[0]));
    }

    [Fact(DisplayName = "3a The setting is saved; older saves get the setting a new world would give")]
    public void Saved()
    {
        using var dir = new TempDir();
        var (w, _) = TestWorlds.New();
        w.Clubs[0].Setting = Setting.Rural;
        var meta = SaveFile.Write(w, dir.File("e.db"), "test", new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc));
        var (back, _) = SaveFile.Read(dir.File("e.db"));
        Assert.Equal(meta.WorldHash, back.ComputeHash());
        Assert.Equal(Setting.Rural, back.Clubs[0].Setting);

        string old = dir.File("old.db");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "golden", "v2-infra-1a.db"), old);
        var (migrated, _) = SaveFile.Read(old);
        Assert.All(migrated.Clubs, c => Assert.Equal(EstateGenerator.SettingFor(migrated.Seed, c.Id, migrated.Tier(c.Id)), c.Setting));
    }

    [Fact(DisplayName = "3a The Estate page draws the map, and a click on a plot describes it")]
    public async Task Estate_page()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        shell.NavigateTo("Estate");
        Assert.Equal("Grounds › Estate", shell.Breadcrumb);
        var page = shell.Estate;
        page.Refresh(shell.World);
        Assert.Equal(4, page.Tiles.Count);
        var d = Assert.IsType<EstateDrawing>(page.Drawing);
        Assert.False(page.HasPlot);

        var plot = d.Map.Parcels[0];
        d.Pick!(plot.Id);
        Assert.True(page.HasPlot);
        Assert.Equal(plot.Id, page.Drawing!.Selected);
        Assert.Contains(page.Facts, f => f.Label == "Size" && f.Value.StartsWith($"{plot.Area} squares", StringComparison.Ordinal));
        Assert.StartsWith(EstateMap.Name(plot.Use), page.PlotTitle, StringComparison.Ordinal);
        Assert.Contains(EstateMap.Name(plot.Use), d.Tip(plot.X, plot.Y), StringComparison.Ordinal);

        page.Overlay = page.Overlays.Single(o => o.Name == "Ownership");
        Assert.Equal(EstateOverlay.Ownership, page.Drawing!.Overlay);
    }
}
