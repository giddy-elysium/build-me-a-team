using Clubhouse.App;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Estate;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 3d: what land round a ground is worth.</summary>
public sealed class LandValueTests
{
    [Fact(DisplayName = "3d Land is dearer in higher divisions, in cities, for houses and shops, near the ground and on a road")]
    public void Value_factors()
    {
        Assert.True(LandValue.BasePerSquare(1) > LandValue.BasePerSquare(2) && LandValue.BasePerSquare(2) > LandValue.BasePerSquare(3));
        Assert.True(LandValue.SettingFactor(Setting.City) > LandValue.SettingFactor(Setting.Town));
        Assert.True(LandValue.SettingFactor(Setting.Town) > LandValue.SettingFactor(Setting.Rural));
        Assert.True(LandValue.UseFactor(LandUse.Shops) > LandValue.UseFactor(LandUse.Houses));
        Assert.True(LandValue.UseFactor(LandUse.Houses) > LandValue.UseFactor(LandUse.Open));
        Assert.True(LandValue.UseFactor(LandUse.Open) > LandValue.UseFactor(LandUse.Park));
        Assert.Equal(1.6, LandValue.NearFactor(0), 9);
        Assert.Equal(1.0, LandValue.NearFactor(20), 9);
        Assert.Equal(1.0, LandValue.NearFactor(30), 9);

        var (w, _) = TestWorlds.New();
        var club = w.Clubs[0];
        var map = EstateMap.Of(w, club);
        Assert.All(map.Parcels, p =>
        {
            long value = LandValue.Of(w, club, map, p);
            Assert.True(value > 0);
            Assert.Equal(0, value % 1000);
            Assert.True(LandValue.Least(w, club, map, p) <= LandValue.Asking(w, club, map, p));
            Assert.InRange(LandValue.NeighbourFactor(map, p), 0.92, 1.08);
        });
    }

    [Fact(DisplayName = "3d The land market rises and falls over about seven seasons, the same in every replay")]
    public void Market_cycle()
    {
        var (w, _) = TestWorlds.New();
        var seen = new List<double>();
        for (int season = 0; season < 8; season++)
        {
            double m = LandValue.Market(w);
            Assert.InRange(m, 0.85, 1.15);
            Assert.Equal(m, LandValue.Market(w));
            Assert.Matches("^(Rising|Falling|Steady), (high|low|average)$", LandValue.Trend(w));
            seen.Add(m);
            w.Date = w.Date.AddDays(365);
        }
        Assert.True(seen.Max() - seen.Min() > 0.1);
    }

    [Fact(DisplayName = "3d The Estate page shows each plot's value, a value overlay and the land market")]
    public async Task Estate_page_values()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var page = shell.Estate;
        page.Refresh(shell.World);
        Assert.Contains(page.Tiles, t => t.Caption == "Land market");
        page.Overlay = page.Overlays.Single(o => o.Name == "Value");
        var d = page.Drawing!;
        Assert.Equal(EstateOverlay.Value, d.Overlay);
        Assert.Equal(d.Map.Parcels.Count, d.Values.Count);
        d.Pick!(0);
        Assert.Contains(page.Facts, f => f.Label == "Value");
    }
}
