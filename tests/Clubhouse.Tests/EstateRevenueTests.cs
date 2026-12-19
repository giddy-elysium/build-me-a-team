using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Estate;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Grounds 2.0 slice G7b: the estate's revenue model (Infrastructure 6a).</summary>
public sealed class EstateRevenueTests
{
    static BuildingDef Def(string key) => Catalogue.Current.FindBuilding(key)!;

    /// <summary>A fresh world's first club in a division, set in a kind of place before its map is first made.</summary>
    static (World World, Club Club, EstateMap Map) ClubIn(int tier, Setting setting)
    {
        var (w, _) = TestWorlds.New();
        var club = w.Club(w.Competitions.First(c => c.Tier == tier).Clubs[0]);
        club.Setting = setting;
        return (w, club, EstateMap.Of(w, club));
    }

    /// <summary>A finished building next to the ground, opened on a day.</summary>
    static EstateBuilding Put(Club club, EstateMap map, string key, int nth, DateOnly built)
    {
        var (gx, gy, _, _) = map.Ground;
        var b = new EstateBuilding { Key = key, X = gx + nth % 5 * 2, Y = gy - 3 - nth / 5 * 2, Built = built, Condition = 1 };
        club.Buildings.Add(b);
        return b;
    }

    [Fact(DisplayName = "G7b Income is capacity × occupancy × price × the commercial factor, and costs are running costs, staff and upkeep")]
    public void Formula()
    {
        var (w, club, map) = ClubIn(2, Setting.Town);
        Put(club, map, "hotel", 0, w.Date);
        var t = Assert.Single(EstateRevenue.All(w, club)).Trade;
        var r = Def("hotel").Revenue!;
        Assert.Equal(EstateRevenue.CommercialFactor(2, Setting.Town), t.CommercialFactor, 9);
        Assert.Equal((long)Math.Round(r.Capacity * t.Occupancy * r.Price * t.CommercialFactor), t.Income);
        Assert.Equal((long)Math.Round(t.Income * r.Operating), t.Operating);
        Assert.Equal(r.Staff * EstateRevenue.StaffWage(2), t.Staff);
        Assert.Equal(Def("hotel").Upkeep, t.Upkeep);
        Assert.Equal(t.Income - t.Operating - t.Staff - t.Upkeep, t.Net);
        Assert.InRange(t.Occupancy, 0.01, EstateRevenue.MaxOccupancy);
        Assert.Equal(t.Market.BaseOccupancy * t.Demand.Total, t.Occupancy, 9);   // the first in its market: no saturation
    }

    [Fact(DisplayName = "G7b Occupancy follows demand: reputation, crowds, the kind of place and access")]
    public void Demand()
    {
        var (w, club, map) = ClubIn(2, Setting.Town);
        var hotel = Def("hotel");
        var m = EstateRevenue.Markets["hotel"];
        var (gx, gy, _, _) = map.Ground;
        int crowd = EstateRevenue.Crowd(w, club);
        var at = EstateRevenue.DemandAt(w, club, map, m, hotel, gx, gy - 4, false, crowd);
        club.Reputation += 2000;
        Assert.True(EstateRevenue.DemandAt(w, club, map, m, hotel, gx, gy - 4, false, crowd).Reputation > at.Reputation);
        Assert.True(EstateRevenue.DemandAt(w, club, map, m, hotel, gx, gy - 4, false, crowd * 2).Crowds > at.Crowds);
        Assert.True(m.SettingFactor(Setting.City) > m.SettingFactor(Setting.Rural));
        // offices don't care about crowds
        Assert.Equal(1, EstateRevenue.DemandAt(w, club, map, EstateRevenue.Markets["offices"], Def("offices"), gx, gy - 4, false, crowd * 3).Crowds, 9);
        // a club car park helps the hotel's guests get there
        Put(club, map, "car-park", 3, w.Date);
        Assert.True(EstateRevenue.DemandAt(w, club, map, m, hotel, gx, gy - 4, false, crowd).Access > at.Access);
    }

    [Fact(DisplayName = "G7b AC-130 Given ten club shops in one town, the tenth earns less than the first")]
    public void Ac130_saturation()
    {
        var (w, club, map) = ClubIn(1, Setting.City);
        for (int i = 0; i < 10; i++) Put(club, map, "club-shop", i, w.Date.AddDays(i));
        var shops = EstateRevenue.All(w, club).Select(t => t.Trade).ToList();
        Assert.Equal(10, shops.Count);
        Assert.Equal(Enumerable.Range(0, 10), shops.Select(s => s.Rank));
        Assert.True(shops[9].Income < shops[0].Income, $"first {shops[0].Income}, tenth {shops[9].Income}");
        for (int i = 1; i < 10; i++) Assert.True(shops[i].Saturation < shops[i - 1].Saturation);

        // the tenth shop on its own would have earned more: the town's customers are shared
        var tenth = club.Buildings[9];
        club.Buildings.RemoveRange(0, 9);
        Assert.True(Assert.Single(EstateRevenue.All(w, club)).Trade.Income > shops[9].Income);
        Assert.Same(tenth, club.Buildings[0]);
    }

    [Fact(DisplayName = "G7b AC-131 Given a hotel at a third-division club in a rural setting, it can run at a loss")]
    public void Ac131_hotel_at_a_loss()
    {
        var (w, club, map) = ClubIn(3, Setting.Rural);
        Put(club, map, "hotel", 0, w.Date);
        var t = EstateRevenue.Of(w, club, club.Buildings[0])!;
        Assert.True(t.AtALoss, $"takes {t.Income}, costs {t.Costs + t.Upkeep}");

        // the month's trade is posted: takings in, running costs and staff out, and with upkeep it is money lost
        long before = club.Balance;
        w.Ledger.Run("estate:test", () => EstateRevenue.Monthly(w, "test"));
        var posted = w.Finance.Where(x => x.Club == club.Id && x.OpKey == "estate:test").ToList();
        Assert.Equal(t.Income / 12, posted.Single(x => x.Category == FinanceCategory.EstateIncome).Amount);
        Assert.Equal(-(t.Costs / 12), posted.Single(x => x.Category == FinanceCategory.EstateCosts).Amount);
        Assert.True(club.Balance - before - t.Upkeep / 12 < 0);
        w.Ledger.Run("estate:test", () => EstateRevenue.Monthly(w, "test"));
        Assert.Equal(2, w.Finance.Count(x => x.OpKey == "estate:test"));

        // the same hotel at a top-division club in a city makes money: it's demand and prices, not the building
        var (w1, top, map1) = ClubIn(1, Setting.City);
        Put(top, map1, "hotel", 0, w1.Date);
        Assert.False(EstateRevenue.Of(w1, top, top.Buildings[0])!.AtALoss);
    }

    [Fact(DisplayName = "G7b Every trading building names a market, and a new one's estimate counts the buildings before it")]
    public void Catalogue_and_estimate()
    {
        Assert.All(Catalogue.Current.Buildings.Where(b => b.Revenue is not null), b => Assert.True(EstateRevenue.Markets.ContainsKey(b.Revenue!.Market), b.Key));
        Assert.Contains(Catalogue.Current.Buildings, b => b.Revenue is not null);
        Assert.DoesNotContain(Catalogue.Current.Buildings, b => b.Gives.Any(e => e.Channel == "commercial.nonmatchday"));
        Assert.Contains("isn't a market", string.Join(" ", new Catalogue
        {
            Version = 1, Aliases = new Dictionary<string, string>(), StandSections = Catalogue.Current.StandSections, Facilities = Catalogue.Current.Facilities,
            Buildings = [Def("hotel") with { Revenue = Def("hotel").Revenue! with { Market = "moon" } }],
        }.Check()));

        var (w, club, map) = ClubIn(2, Setting.Town);
        var (gx, gy, _, _) = map.Ground;
        var first = EstateRevenue.Estimate(w, club, Def("club-shop"), gx, gy - 4, false)!;
        Put(club, map, "club-shop", 0, w.Date);
        var second = EstateRevenue.Estimate(w, club, Def("club-shop"), gx, gy - 4, false)!;
        Assert.Equal(0, first.Rank);
        Assert.Equal(1, second.Rank);
        Assert.True(second.Income < first.Income);
        Assert.Null(EstateRevenue.Estimate(w, club, Def("community-pitch"), gx, gy - 4, false));
    }

    [Fact(DisplayName = "G7b The Overview says which of the estate's businesses run at a loss, and the Estate page shows each one's trade")]
    public async Task Overview_says_so()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var w = shell.World;
        var club = w.Club(w.Career!.Club!.Value);
        var map = EstateMap.Of(w, club);
        Put(club, map, "hotel", 0, w.Date);
        club.Reputation = 100;   // nobody wants to stay
        Assert.True(EstateRevenue.Of(w, club, club.Buildings[0])!.AtALoss);

        var o = shell.Infrastructure;
        o.Refresh(w);
        var r = Assert.Single(o.Recommendations, r => r.Title == "The hotel runs at a loss");
        Assert.Equal("Estate", r.Where);
        r.Go.Execute(null);
        Assert.Same(shell.Estate, shell.SelectedPage);

        shell.Estate.Refresh(w);
        var row = Assert.Single(shell.Estate.Buildings);
        Assert.True(row.HasTrade);
        Assert.Equal("bad", row.TradeKind);
        Assert.Contains("loss", row.Trade);
        Assert.Contains(shell.Estate.BuildingOptions, b => b.Key == "hotel" && b.HasTrades);
        Assert.Equal("Estate businesses", FinancesViewModel.CategoryName(FinanceCategory.EstateIncome));
    }
}
