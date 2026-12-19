using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Estate;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 3c: buildings on the club's land.</summary>
public sealed class EstateBuildingsTests
{
    /// <summary>A career club with money, a happy board, and every plot on its estate in its hands.</summary>
    static (World World, Club Club, EstateMap Map) Career()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        var map = EstateMap.Of(w, club);
        foreach (var p in map.Parcels)
            club.Land.Add(new LandHolding { Parcel = p.Id, Price = 1, Bought = w.Date });
        return (w, club, map);
    }

    static BuildingDef Def(string key) => Catalogue.Current.FindBuilding(key)!;

    /// <summary>The first square where a building can go, nearest the ground first.</summary>
    static (int X, int Y) Spot(World w, Club club, EstateMap map, BuildingDef def, bool turned = false)
    {
        var (gx, gy, _, _) = map.Ground;
        var squares = from y in Enumerable.Range(0, EstateMap.Size)
                      from x in Enumerable.Range(0, EstateMap.Size)
                      orderby Math.Abs(x - gx) + Math.Abs(y - gy)
                      select (x, y);
        return squares.First(s => EstateBuildings.CantPlace(w, club, def, s.x, s.y, turned) is null);
    }

    [Fact(DisplayName = "3c The catalogue has the eight first buildings among the rest, each with a size, cost, time and upkeep")]
    public void Catalogue_buildings()
    {
        var cat = Catalogue.Current;
        Assert.Subset(cat.Buildings.Select(b => b.Key).ToHashSet(), new HashSet<string> { "club-shop", "car-park", "fan-zone", "hotel", "offices", "training-pitch", "academy-centre", "community-pitch" });
        Assert.All(cat.Buildings, b =>
        {
            Assert.True(b.W > 0 && b.H > 0 && b.Cost > 0 && b.Days > 0 && b.Upkeep > 0, b.Key);
            Assert.True(b.Gives.Count > 0 || b.Revenue is not null, $"{b.Key} neither gives nor earns anything");
        });
        Assert.Equal((3, 2), EstateBuildings.Size(Def("car-park"), false));
        Assert.Equal((2, 3), EstateBuildings.Size(Def("car-park"), true));
    }

    [Fact(DisplayName = "3c A building goes only on the club's own unprotected land, clear of roads, other buildings and the map edge")]
    public void Place_rules()
    {
        var (w, club, map) = Career();
        var shop = Def("club-shop");
        Assert.Equal("It runs off the map.", EstateBuildings.CantPlace(w, club, shop, EstateMap.Size - 1, 0, false));

        // A road square.
        var (rx, ry) = (from y in Enumerable.Range(0, EstateMap.Size)
                        from x in Enumerable.Range(0, EstateMap.Size - 1)
                        where map.ParcelAt(x, y) is null && map[x, y].Use == LandUse.Road
                        select (x, y)).First();
        Assert.NotNull(EstateBuildings.CantPlace(w, club, shop, rx, ry, false));

        // Not the club's land.
        var (sx, sy) = Spot(w, club, map, shop);
        var under = map.ParcelAt(sx, sy)!;
        club.Land.RemoveAll(h => h.Parcel == under.Id);
        Assert.Contains("the club's land", EstateBuildings.CantPlace(w, club, shop, sx, sy, false));
        club.Land.Add(new LandHolding { Parcel = under.Id, Price = 1, Bought = w.Date });

        // Protected land.
        if (map.Parcels.FirstOrDefault(p => p.Protected && p.W >= 2 && p.H >= 2) is { } park)
            Assert.Equal("Protected land can't be built on.", EstateBuildings.CantPlace(w, club, shop, park.X, park.Y, false));

        // Another building in the way, once one is being built.
        Assert.True(EstateBuildings.Build(w, club.Id, shop.Key, sx, sy, false).Ok);
        Assert.True(EstateBuildings.Covered(w, club, sx, sy));
        Assert.Equal("Another building is in the way.", EstateBuildings.CantPlace(w, club, shop, sx, sy, false));
    }

    [Fact(DisplayName = "3c Some buildings must be near the ground")]
    public void Near_ground()
    {
        var (w, club, map) = Career();
        var fans = Def("fan-zone");
        Assert.True(fans.NearGround > 0);
        var far = (from y in Enumerable.Range(0, EstateMap.Size - 1)
                   from x in Enumerable.Range(0, EstateMap.Size - 1)
                   where x < 5 && y < 5
                   select (x, y))
                  .Select(s => EstateBuildings.CantPlace(w, club, fans, s.x, s.y, false)).ToList();
        Assert.DoesNotContain(null, far);
        Assert.Contains($"It must be within {fans.NearGround} squares of the ground.", far);
        Spot(w, club, map, fans);
    }

    [Fact(DisplayName = "3c Building is paid at once and finishes into a building that gives its effects and costs its upkeep")]
    public void Build_and_finish()
    {
        var (w, club, map) = Career();
        var hotel = Def("hotel");
        var (x, y) = Spot(w, club, map, hotel, turned: true);
        double before = FacilityEffects.Of(club, "commercial.hospitality");
        long upkeep = FacilityEffects.MonthlyUpkeep(club);
        long balance = club.Balance;
        var r = EstateBuildings.Build(w, club.Id, hotel.Key, x, y, true);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(balance - hotel.Cost, club.Balance);
        var (p, def, bx, by, turned) = Assert.Single(EstateBuildings.Building(w, club.Id));
        Assert.Equal((hotel.Key, x, y, true), (def.Key, bx, by, turned));
        Assert.False(Stadium.IsGroundProject(p));
        Assert.Contains("hotel on the estate", EstateBuildings.Describe(p));
        Assert.Empty(club.Buildings);

        w.Date = p.End;
        Stadium.Daily(w);
        Assert.Equal(ProjectStatus.Complete, p.Status);
        var b = Assert.Single(club.Buildings);
        Assert.Equal((hotel.Key, x, y, true, w.Date), (b.Key, b.X, b.Y, b.Turned, b.Built));
        Assert.Equal(before + 0.05, FacilityEffects.Of(club, "commercial.hospitality"), 6);
        // G7b: the hotel's rooms now earn through the revenue model rather than a flat effect.
        var trade = Assert.Single(EstateRevenue.All(w, club)).Trade;
        Assert.Equal(hotel.Key, trade.Def.Key);
        Assert.True(trade.Income > 0);
        Assert.InRange(FacilityEffects.MonthlyUpkeep(club) - upkeep, hotel.Upkeep / 12 - 1, hotel.Upkeep / 12 + 1);
        Assert.Equal(hotel.Upkeep, EstateBuildings.UpkeepPerYear(club));
    }

    [Fact(DisplayName = "3c Above the manager's authority the board decides, and the club must have the money")]
    public void Board_and_money()
    {
        var (w, club, map) = Career();
        var hotel = Def("hotel");
        var (x, y) = Spot(w, club, map, hotel);
        club.Balance = hotel.Cost - 1;
        Assert.StartsWith("It costs", EstateBuildings.Build(w, club.Id, hotel.Key, x, y, false).Message);
        Assert.False(EstateBuildings.Build(w, club.Id, "no-such-thing", x, y, false).Ok);
        club.Balance = 500_000_000;
        club.Board.Confidence = 0;
        var r = EstateBuildings.Build(w, club.Id, hotel.Key, x, y, false);
        if (hotel.Cost > Stadium.Authority(w.Tier(club.Id)) && !Stadium.BoardDecision(w, club.Id, hotel.Cost).Approved) Assert.False(r.Ok);
    }

    [Fact(DisplayName = "3c Knocking a building down costs a tenth of its cost and frees the land")]
    public void Demolish()
    {
        var (w, club, map) = Career();
        var park = Def("car-park");
        var (x, y) = Spot(w, club, map, park);
        Assert.True(EstateBuildings.Build(w, club.Id, park.Key, x, y, false).Ok);
        w.Date = w.Projects[^1].End;
        Stadium.Daily(w);
        Assert.Single(club.Buildings);
        Assert.Equal(15_000, EstateBuildings.DemolitionCost(park));
        Assert.Equal(1_000, EstateBuildings.DemolitionCost(park with { Cost = 5_000 }));

        Assert.False(EstateBuildings.Demolish(w, club.Id, 0, 0).Ok);
        long balance = club.Balance;
        Assert.True(EstateBuildings.Demolish(w, club.Id, x + 1, y + 1).Ok);
        Assert.Equal(balance - 15_000, club.Balance);
        Assert.Empty(club.Buildings);
        Assert.Null(EstateBuildings.CantPlace(w, club, park, x, y, false));
    }

    [Fact(DisplayName = "3c Buildings and building work are saved and read back, and the commands replay")]
    public void Saved_and_replayed()
    {
        using var dir = new TempDir();
        var (w, club, map) = Career();
        var session = new GameSession(w);
        var shop = Def("club-shop");
        var (x, y) = Spot(w, club, map, shop);
        Assert.True(session.Execute(new BuildOnEstate(shop.Key, x, y, false)).Ok);
        w.Date = w.Projects[^1].End;
        Stadium.Daily(w);
        var pitch = Def("community-pitch");
        var (px, py) = Spot(w, club, map, pitch);
        Assert.True(session.Execute(new BuildOnEstate(pitch.Key, px, py, true)).Ok);

        var meta = SaveFile.Write(w, dir.File("b.db"), "test", new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc));
        var (back, _) = SaveFile.Read(dir.File("b.db"));
        Assert.Equal(meta.WorldHash, back.ComputeHash());
        Assert.Null(WorldComparer.FirstDifference(w, back));
        var b = Assert.Single(back.Club(club.Id).Buildings);
        Assert.Equal((shop.Key, x, y), (b.Key, b.X, b.Y));
        Assert.Single(EstateBuildings.Building(back, club.Id));

        string json = System.Text.Json.JsonSerializer.Serialize<GameCommand>(new BuildOnEstate("hotel", 3, 4, true));
        Assert.Contains("build-on-estate", json);
        Assert.Equal(new BuildOnEstate("hotel", 3, 4, true), System.Text.Json.JsonSerializer.Deserialize<GameCommand>(json));
        json = System.Text.Json.JsonSerializer.Serialize<GameCommand>(new Clubhouse.Core.Sessions.Demolish(3, 4));
        Assert.Contains("demolish", json);
        Assert.Equal(new Clubhouse.Core.Sessions.Demolish(3, 4), System.Text.Json.JsonSerializer.Deserialize<GameCommand>(json));
    }

    [Fact(DisplayName = "3c The Estate page lists buildings, places one with a ghost, and shows it being built")]
    public async Task Estate_page_places()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var w = shell.World;
        var club = w.Club(w.Career!.Club!.Value);
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        var map = EstateMap.Of(w, club);
        foreach (var p in map.Parcels)
            club.Land.Add(new LandHolding { Parcel = p.Id, Price = 1, Bought = w.Date });
        var page = shell.Estate;
        shell.NavigateTo("Estate");
        page.Refresh(w);
        Assert.Equal(Catalogue.Current.Buildings.Count(b => b.UpgradeOf is null), page.BuildingOptions.Count);   // upgrades are offered on the building they upgrade
        Assert.Empty(page.Buildings);

        var option = page.BuildingOptions.First(o => o.Key == "club-shop");
        option.Place.Execute(null);
        Assert.True(page.IsPlacing);
        Assert.NotNull(page.Drawing!.Ghost);
        var ghost = page.Placing!;
        Assert.NotNull(ghost.Check(EstateMap.Size - 1, 0));
        var (x, y) = Spot(w, club, map, Def("club-shop"));
        Assert.Null(ghost.Check(x, y));
        ghost.Place(x, y);
        for (int i = 0; i < 50 && !EstateBuildings.Building(w, club.Id).Any(); i++) await Task.Delay(20);
        Assert.False(page.IsPlacing);
        Assert.Single(EstateBuildings.Building(w, club.Id));
        page.Refresh(w);
        Assert.Contains(page.Buildings, b => b.Name == "Club shop" && !b.CanDemolish);
        Assert.Contains(page.Drawing!.Buildings, m => m.X == x && m.Y == y);

        page.BuildingOptions[0].Place.Execute(null);
        page.CancelPlacingCommand.Execute(null);
        Assert.False(page.IsPlacing);
    }
}
