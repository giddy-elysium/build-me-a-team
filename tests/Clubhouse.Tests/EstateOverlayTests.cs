using Clubhouse.App;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Estate;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Grounds 2.0 slice G6c: the estate map's overlays and the plot panel.</summary>
public sealed class EstateOverlayTests : IDisposable
{
    readonly TempDir _dir = new();
    readonly GameWorker _worker = new();

    public void Dispose()
    {
        _worker.Dispose();
        _dir.Dispose();
    }

    async Task<(ShellViewModel Shell, EstateViewModel Page, World World, Club Club, EstateMap Map)> Page()
    {
        var (shell, _) = await AppTests.NewCareer(new CareerStore(_dir.Path), _worker);
        var w = shell.World;
        var club = w.Club(w.Career!.Club!.Value);
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        shell.NavigateTo("Estate");
        shell.Estate.Refresh(w);
        return (shell, shell.Estate, w, club, EstateMap.Of(w, club));
    }

    static BuildingDef Def(string key) => Catalogue.Current.FindBuilding(key)!;

    [Fact(DisplayName = "G6c The map has seven overlays, each with a legend of its own")]
    public async Task Overlays()
    {
        var (shell, page, _, _, _) = await Page();
        using var _shell = shell;
        Assert.Equal(["Land use", "Ownership", "For sale", "Value", "Building suitability", "Commercial potential", "Club infrastructure"],
                     page.Overlays.Select(o => o.Name));
        var legends = new HashSet<string>();
        foreach (var o in page.Overlays)
        {
            page.Overlay = o;
            Assert.Equal((EstateOverlay)o.Value, page.Drawing!.Overlay);
            Assert.False(string.IsNullOrWhiteSpace(page.Legend));
            legends.Add(page.Legend);
            Assert.Equal(o.Name == "Building suitability", page.ShowSuitFor);
        }
        Assert.Equal(7, legends.Count);
    }

    [Fact(DisplayName = "G6c The for-sale overlay shades only plots on the market, by asking price for their size")]
    public async Task For_sale()
    {
        var (shell, page, w, club, map) = await Page();
        using var _shell = shell;
        page.Overlay = page.Overlays.Single(o => o.Value == (int)EstateOverlay.ForSale);
        var scores = page.Drawing!.Scores!;
        var forSale = map.Parcels.Where(p => p.ForSale && !LandDeals.Owns(club, p.Id)).ToList();
        Assert.Equal(forSale.Select(p => p.Id).ToHashSet(), scores.Keys.ToHashSet());
        Assert.Equal(1, scores.Values.Max(), 9);
        var dearest = forSale.MaxBy(p => LandValue.Asking(w, club, map, p) / (double)p.Area)!;
        Assert.Equal(1, scores[dearest.Id], 9);
    }

    [Fact(DisplayName = "G6c The suitability overlay shows where the chosen building fits: on the club's land now, once bought, or not at all")]
    public async Task Suitability()
    {
        var (shell, page, w, club, map) = await Page();
        using var _shell = shell;
        var shop = Def("club-shop");
        var mine = map.Parcels.First(p => !p.Protected && EstatePlanning.Spot(w, club, shop, p) is not null && LandDeals.CantBuy(w, club, p) is null);
        club.Land.Add(new LandHolding { Parcel = mine.Id, Price = 1, Bought = w.Date });
        var buyable = map.Parcels.First(p => !p.Protected && EstatePlanning.Spot(w, club, shop, p) is not null && LandDeals.CantBuy(w, club, p) is null);

        page.Overlay = page.Overlays.Single(o => o.Value == (int)EstateOverlay.Suitability);
        page.Suit = page.SuitFor.Single(s => s.Hint == "club-shop");
        var fits = page.Drawing!.Fits!;
        Assert.Equal(EstatePlanning.Fit.Now, fits[mine.Id]);
        Assert.Equal(EstatePlanning.Fit.IfBought, fits[buyable.Id]);
        Assert.All(map.Parcels.Where(p => p.Protected), p => Assert.Equal(EstatePlanning.Fit.No, fits[p.Id]));
        Assert.All(map.Parcels.Where(p => p.W < 2 || p.H < 2), p => Assert.Equal(EstatePlanning.Fit.No, fits[p.Id]));
        // where it fits, it really can be placed once the land is the club's
        var (x, y, turned) = EstatePlanning.Spot(w, club, shop, mine)!.Value;
        Assert.Null(EstateBuildings.CantPlace(w, club, shop, x, y, turned));
        Assert.DoesNotContain(page.SuitFor, s => Def(s.Hint!).UpgradeOf is not null);
    }

    [Fact(DisplayName = "G6c Commercial potential is highest on roads near the ground and nothing on protected land")]
    public async Task Commercial()
    {
        var (shell, page, w, club, map) = await Page();
        using var _shell = shell;
        page.Overlay = page.Overlays.Single(o => o.Value == (int)EstateOverlay.Commercial);
        var scores = page.Drawing!.Scores!;
        Assert.All(scores.Values, v => Assert.InRange(v, 0, 1));
        Assert.Equal(1, scores.Values.Max(), 9);
        Assert.All(map.Parcels.Where(p => p.Protected), p => Assert.Equal(0, scores[p.Id]));
        var best = map.Parcels.MaxBy(p => scores[p.Id])!;
        Assert.True(map.HasRoad(best));
        var nearRoad = map.Parcels.Where(p => !p.Protected && map.HasRoad(p) && map.DistanceToGround(p) <= 2).Average(p => scores[p.Id]);
        var farNoRoad = map.Parcels.Where(p => !p.Protected && !map.HasRoad(p) && map.DistanceToGround(p) >= 12).Select(p => scores[p.Id]).DefaultIfEmpty(0).Average();
        Assert.True(nearRoad > farNoRoad);
    }

    [Fact(DisplayName = "G6c The club infrastructure overlay colours the club's buildings by kind")]
    public async Task Club_infrastructure()
    {
        var (shell, page, w, club, map) = await Page();
        using var _shell = shell;
        club.Buildings.Add(new EstateBuilding { Key = "solar-farm", X = 1, Y = 1, Built = w.Date, Condition = 1 });
        page.Overlay = page.Overlays.Single(o => o.Value == (int)EstateOverlay.Club);
        Assert.Contains(page.Drawing!.Buildings, b => b.Category == "sustainability" && b.X == 1 && b.Y == 1);
    }

    [Fact(DisplayName = "G6c The plot panel says what is next door, what stands on it, its asking price or what was paid, its business potential and what would fit")]
    public async Task Plot_panel()
    {
        var (shell, page, w, club, map) = await Page();
        using var _shell = shell;
        var sale = map.Parcels.First(p => LandDeals.CantBuy(w, club, p) is null && EstatePlanning.Fitting(w, club, p).Any());
        page.Drawing!.Pick!(sale.Id);
        Assert.Contains(page.Facts, f => f.Label == "Next door" && f.Value.Length > 0);
        Assert.Contains(page.Facts, f => f.Label == "Asking" && f.Value == Format.Money(LandValue.Asking(w, club, map, sale)));
        Assert.Contains(page.Facts, f => f.Label == "Buildings" && f.Value == "None");
        Assert.Contains(page.Facts, f => f.Label == "For business");
        Assert.NotEmpty(page.Fits);
        Assert.All(page.Fits, f => Assert.False(f.CanPlace));
        Assert.All(page.Fits, f => Assert.Contains("once the plot is bought", f.Note));

        club.Land.Add(new LandHolding { Parcel = sale.Id, Price = 123_000, Bought = w.Date });
        var def = EstatePlanning.Fitting(w, club, sale).First();
        var (x, y, turned) = EstatePlanning.Spot(w, club, def, sale)!.Value;
        club.Buildings.Add(new EstateBuilding { Key = def.Key, X = x, Y = y, Turned = turned, Built = w.Date, Condition = 1 });
        page.Refresh(w);
        Assert.Contains(page.Facts, f => f.Label == "Bought" && f.Value.Contains(Format.Money(123_000), StringComparison.Ordinal));
        Assert.Contains(page.Facts, f => f.Label == "Buildings" && f.Value.Contains(def.Name, StringComparison.Ordinal));
        if (page.Fits.FirstOrDefault() is { } row)
        {
            Assert.True(row.CanPlace);
            row.Place.Execute(null);
            Assert.True(page.IsPlacing);
        }
    }
}
