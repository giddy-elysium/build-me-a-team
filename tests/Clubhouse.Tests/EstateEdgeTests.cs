using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Estate;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Tests;

/// <summary>Estate buildings refused for each reason they can be: unknown, off the map, unaffordable, too far ahead, turned down, busy.</summary>
public sealed class EstateEdgeTests
{
    static BuildingDef Def(string key) => Catalogue.Current.FindBuilding(key)!;

    static (World World, Club Club, EstateMap Map) Career()
    {
        var (w, _, club) = TestWorlds.WithCareer(9753);
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        var map = EstateMap.Of(w, club);
        foreach (var p in map.Parcels)
            club.Land.Add(new LandHolding { Parcel = p.Id, Price = 1, Bought = w.Date });
        return (w, club, map);
    }

    static (int X, int Y) Spot(World w, Club club, EstateMap map, BuildingDef def)
    {
        var (gx, gy, _, _) = map.Ground;
        return (from y in Enumerable.Range(0, EstateMap.Size)
                from x in Enumerable.Range(0, EstateMap.Size)
                orderby Math.Abs(x - gx) + Math.Abs(y - gy)
                select (x, y)).First(s => EstateBuildings.CantPlace(w, club, def, s.x, s.y, false) is null);
    }

    static EstateBuilding Built(World w, Club club, EstateMap map, string key)
    {
        var (x, y) = Spot(w, club, map, Def(key));
        Assert.True(EstateBuildings.Build(w, club.Id, key, x, y, false).Ok);
        w.Date = w.Projects[^1].End;
        Stadium.Daily(w);
        return club.Buildings.Single(b => b.X == x && b.Y == y);
    }

    [Fact(DisplayName = "Estate: building is refused for an unknown key, off the map, more than two years ahead, or beyond the club's money")]
    public void Build_refusals()
    {
        var (w, club, map) = Career();
        Assert.Equal("There is no building called 'castle'.", EstateBuildings.Build(w, club.Id, "castle", 0, 0, false).Message);
        Assert.Equal("It runs off the map.", EstateBuildings.Build(w, club.Id, "club-shop", -1, 0, false).Message);
        Assert.Equal("It runs off the map.", EstateBuildings.Build(w, club.Id, "club-shop", EstateMap.Size - 1, EstateMap.Size - 1, false).Message);
        var (x, y) = Spot(w, club, map, Def("club-shop"));
        Assert.Equal("Work can be scheduled up to two years ahead.",
            EstateBuildings.Build(w, club.Id, "club-shop", x, y, false, new ProjectTerms(StartOn: w.Date.AddYears(3))).Message);
        long balance = club.Balance;
        club.Balance = 10;
        Assert.StartsWith("It costs £", EstateBuildings.Build(w, club.Id, "club-shop", x, y, false).Message, StringComparison.Ordinal);
        // a proposal needs no money
        var proposed = EstateBuildings.Build(w, club.Id, "club-shop", x, y, false, new ProjectTerms(Propose: true));
        Assert.True(proposed.Ok, proposed.Message);
        Assert.Equal(ProjectStatus.Proposed, w.Projects[^1].Status);
        club.Balance = balance;
    }

    [Fact(DisplayName = "Estate: a building above the manager's authority goes to the board, which can turn it down")]
    public void Board_decides()
    {
        var (w, club, map) = Career();
        long authority = Stadium.Authority(w.Tier(club.Id));
        var dear = Catalogue.Current.Buildings.Where(b => b.UpgradeOf is null && b.Cost > authority).MinBy(b => b.Cost)!;
        var (x, y) = Spot(w, club, map, dear);
        club.Board.Confidence = 10;
        var refused = EstateBuildings.Build(w, club.Id, dear.Key, x, y, false);
        Assert.False(refused.Ok);
        Assert.StartsWith("The board rejects it", refused.Message, StringComparison.Ordinal);
        club.Board.Confidence = 80;
        var approved = EstateBuildings.Build(w, club.Id, dear.Key, x, y, false, new ProjectTerms(StartOn: w.Date.AddDays(10)));
        Assert.True(approved.Ok, approved.Message);
        Assert.Contains("is planned to start on", approved.Message, StringComparison.Ordinal);
        Assert.Contains("The board approves", approved.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Estate: an upgrade is refused with nothing there, at the top of a chain, when it is already planned, and beyond the club's money")]
    public void Upgrade_refusals()
    {
        var (w, club, map) = Career();
        Assert.Equal("There is no building there to upgrade.", EstateBuildings.Upgrade(w, club.Id, 0, 0).Message);
        Assert.Equal("There is no building there to knock down.", EstateBuildings.Demolish(w, club.Id, 0, 0).Message);

        var hotel = Built(w, club, map, "hotel");
        var top = new EstateBuilding { Key = "hotel-five-star", X = hotel.X, Y = hotel.Y, Turned = hotel.Turned, Condition = 1 };
        club.Buildings[club.Buildings.IndexOf(hotel)] = top;
        Assert.EndsWith("is as big as it gets.", EstateBuildings.Upgrade(w, club.Id, top.X, top.Y).Message, StringComparison.Ordinal);

        var shop = Built(w, club, map, "club-shop");
        long balance = club.Balance;
        club.Balance = 10;
        Assert.StartsWith("It costs £", EstateBuildings.Upgrade(w, club.Id, shop.X, shop.Y).Message, StringComparison.Ordinal);
        club.Balance = balance;
        Assert.Equal("Work can be scheduled up to two years ahead.",
            EstateBuildings.Upgrade(w, club.Id, shop.X, shop.Y, new ProjectTerms(StartOn: w.Date.AddYears(3))).Message);

        var planned = EstateBuildings.Upgrade(w, club.Id, shop.X, shop.Y, new ProjectTerms(StartOn: w.Date.AddDays(20)));
        Assert.True(planned.Ok, planned.Message);
        Assert.Contains("is planned to become a megastore", planned.Message, StringComparison.Ordinal);
        Assert.StartsWith("Its upgrade is planned to start on", EstateBuildings.Upgrade(w, club.Id, shop.X, shop.Y).Message, StringComparison.Ordinal);
        Assert.Contains("is being upgraded", EstateBuildings.Demolish(w, club.Id, shop.X, shop.Y).Message, StringComparison.Ordinal);

        w.Date = w.Date.AddDays(20);
        Stadium.Daily(w);
        Assert.StartsWith("Its upgrade is under way, ready by", EstateBuildings.Upgrade(w, club.Id, shop.X, shop.Y).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Estate: knocking down is refused when the club can't pay for it, and a building project with no building describes itself plainly")]
    public void Demolish_money_and_describe()
    {
        var (w, club, map) = Career();
        var shop = Built(w, club, map, "club-shop");
        club.Balance = 0;
        Assert.StartsWith("Knocking it down costs £", EstateBuildings.Demolish(w, club.Id, shop.X, shop.Y).Message, StringComparison.Ordinal);
        Assert.Contains(shop, club.Buildings);
        Assert.Equal(1_000, EstateBuildings.DemolitionCost(Def("club-shop") with { Cost = 5_000 }));

        var p = new FacilityProject
        {
            Id = 0, Club = club.Id, Stand = StandSide.West, Work = StadiumWork.Building, Section = EstateBuildings.Place(1, 2, true),
            Cost = 1, AddedSeats = 0, ClosedSeats = 0, Start = w.Date, End = w.Date,
        };
        Assert.Equal("a building on the estate", EstateBuildings.Describe(p));
        Assert.Equal("a building on the estate", EstateBuildings.Describe(new FacilityProject
        {
            Id = 0, Club = club.Id, Stand = StandSide.West, Work = StadiumWork.Building, Section = "1,2,0", Facility = "castle",
            Cost = 1, AddedSeats = 0, ClosedSeats = 0, Start = w.Date, End = w.Date,
        }));
        Assert.Equal((1, 2, true), EstateBuildings.Where(p));
        Assert.Equal((3, 2), EstateBuildings.Size(Def("club-shop") with { W = 2, H = 3 }, true));
    }
}
