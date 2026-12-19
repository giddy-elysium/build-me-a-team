using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Estate;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Grounds 2.0 slice G7a: the estate catalogue's commercial, supporter and sustainability buildings, and upgrade chains.</summary>
public sealed class EstateCatalogueTests
{
    static BuildingDef Def(string key) => Catalogue.Current.FindBuilding(key)!;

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

    static (int X, int Y) Spot(World w, Club club, EstateMap map, BuildingDef def)
    {
        var (gx, gy, _, _) = map.Ground;
        return (from y in Enumerable.Range(0, EstateMap.Size)
                from x in Enumerable.Range(0, EstateMap.Size)
                orderby Math.Abs(x - gx) + Math.Abs(y - gy)
                select (x, y)).First(s => EstateBuildings.CantPlace(w, club, def, s.x, s.y, false) is null);
    }

    /// <summary>Build a building and finish it.</summary>
    static EstateBuilding Built(World w, Club club, EstateMap map, string key)
    {
        var (x, y) = Spot(w, club, map, Def(key));
        Assert.True(EstateBuildings.Build(w, club.Id, key, x, y, false).Ok);
        w.Date = w.Projects[^1].End;
        Stadium.Daily(w);
        return club.Buildings.Single(b => b.X == x && b.Y == y);
    }

    [Fact(DisplayName = "G7a The catalogue has commercial, supporter and sustainability buildings, and the four upgrade chains")]
    public void Catalogue_and_chains()
    {
        var cat = Catalogue.Current;
        Assert.Empty(cat.Check());
        foreach (var kind in new[] { "commercial", "supporters", "sustainability" })
            Assert.True(cat.Buildings.Count(b => b.Category == kind) >= 3, kind);
        Assert.Equal("megastore", cat.UpgradeTo("club-shop")!.Key);
        Assert.Equal("multi-storey", cat.UpgradeTo("car-park")!.Key);
        Assert.Equal("fan-village", cat.UpgradeTo("fan-zone")!.Key);
        Assert.Equal("hotel-four-star", cat.UpgradeTo("hotel")!.Key);
        Assert.Equal("hotel-five-star", cat.UpgradeTo("hotel-four-star")!.Key);
        Assert.Null(cat.UpgradeTo("hotel-five-star"));
        foreach (var up in cat.Buildings.Where(b => b.UpgradeOf is not null))
        {
            var from = cat.FindBuilding(up.UpgradeOf!)!;
            Assert.Equal((from.W, from.H), (up.W, up.H));
            // an upgrade is worth having: it trades more, or gives more
            Assert.True((up.Revenue?.Capacity ?? 0) > (from.Revenue?.Capacity ?? 0) || up.Gives.Sum(e => Math.Abs(e.Amount)) > from.Gives.Sum(e => Math.Abs(e.Amount)), up.Key);
        }
        // every effect a new building gives goes through a channel the game has
        Assert.All(cat.Buildings.SelectMany(b => b.Gives), e => Assert.Contains(e.Channel, Catalogue.Channels.Select(c => c.Key)));

        // the checks catch a broken chain
        var broken = new Catalogue
        {
            Version = 1, Aliases = new Dictionary<string, string>(), StandSections = cat.StandSections, Facilities = cat.Facilities,
            Buildings = [Def("club-shop"), Def("megastore") with { W = 3 }, Def("hotel") with { UpgradeOf = "nothing" }, Def("offices") with { Category = "moon" }],
        }.Check();
        Assert.Contains(broken, p => p.Contains("same squares", StringComparison.Ordinal));
        Assert.Contains(broken, p => p.Contains("'nothing', which isn't a building", StringComparison.Ordinal));
        Assert.Contains(broken, p => p.Contains("isn't a building category", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "G7a An upgrade is never built from scratch, only by upgrading the building before it")]
    public void Upgrades_not_placed()
    {
        var (w, club, map) = Career();
        var (x, y) = Spot(w, club, map, Def("club-shop"));
        var r = EstateBuildings.Build(w, club.Id, "megastore", x, y, false);
        Assert.False(r.Ok);
        Assert.Equal("A megastore is made by upgrading a club shop.", r.Message);
        Assert.Equal("There is no building there to upgrade.", EstateBuildings.Upgrade(w, club.Id, 0, 0).Message);
    }

    [Fact(DisplayName = "G7a Upgrading a shop to a megastore is a project in the usual lifecycle, and the megastore takes the shop's place")]
    public void Upgrade_lifecycle()
    {
        var (w, club, map) = Career();
        var shop = Built(w, club, map, "club-shop");
        var opened = shop.Built;
        var mega = Def("megastore");
        long income = EstateRevenue.Of(w, club, shop)!.Income;
        long balance = club.Balance;

        // planned for later, paid in stages
        var r = EstateBuildings.Upgrade(w, club.Id, shop.X + 1, shop.Y + 1, new ProjectTerms(w.Date.AddDays(10), Staged: true));
        Assert.True(r.Ok, r.Message);
        var p = w.Projects[^1];
        Assert.Equal(ProjectStatus.Scheduled, p.Status);
        Assert.Equal((StadiumWork.Building, "megastore", EstateBuildings.Place(shop.X, shop.Y, shop.Turned)), (p.Work, p.Facility, p.Section));
        Assert.Equal(mega.Cost, p.Cost);
        Assert.Equal(balance, club.Balance);
        Assert.Equal("megastore in place of the club shop", EstateBuildings.Describe(p));
        Assert.Same(p, EstateBuildings.Upgrading(w, club.Id, shop));
        Assert.StartsWith("Its upgrade is planned", EstateBuildings.Upgrade(w, club.Id, shop.X, shop.Y).Message);
        Assert.False(EstateBuildings.Demolish(w, club.Id, shop.X, shop.Y).Ok);

        // it starts, pays its deposit, and the shop keeps trading meanwhile
        w.Date = p.Start;
        Stadium.Daily(w);
        Assert.Equal(ProjectStatus.InProgress, p.Status);
        Assert.Equal(balance - Projects.Stages(p)[0].Amount, club.Balance);
        Assert.Equal("club-shop", Assert.Single(club.Buildings).Key);
        Assert.Equal(income, EstateRevenue.Of(w, club, club.Buildings[0])!.Income);

        // done: the megastore stands where the shop was, never paying more than its cost
        for (var d = w.Date.AddDays(1); d <= p.End; d = d.AddDays(1))
        {
            w.Date = d;
            Stadium.Daily(w);
        }
        Assert.Equal(ProjectStatus.Complete, p.Status);
        Assert.Equal(mega.Cost, p.Paid);
        var b = Assert.Single(club.Buildings);
        Assert.Equal(("megastore", shop.X, shop.Y, opened), (b.Key, b.X, b.Y, b.Built));
        Assert.True(EstateRevenue.Of(w, club, b)!.Income > income);
        Assert.Equal("The megastore is as big as it gets.", EstateBuildings.Upgrade(w, club.Id, b.X, b.Y).Message);
        Assert.Equal(mega.Upkeep, EstateBuildings.UpkeepPerYear(club));
    }

    [Fact(DisplayName = "G7a A called-off upgrade leaves the building as it was, and the hotel climbs its tiers one at a time")]
    public void Cancel_and_tiers()
    {
        var (w, club, map) = Career();
        double bare = FacilityEffects.Of(club, "commercial.hospitality");
        var hotel = Built(w, club, map, "hotel");
        Assert.True(EstateBuildings.Upgrade(w, club.Id, hotel.X, hotel.Y).Ok);
        var p = w.Projects[^1];
        Assert.True(Projects.Cancel(w, club.Id, p.Id).Ok);
        w.Date = p.End.AddDays(1);
        Stadium.Daily(w);
        Assert.Equal("hotel", Assert.Single(club.Buildings).Key);
        Assert.Null(EstateBuildings.Upgrading(w, club.Id, hotel));

        foreach (var tier in new[] { "hotel-four-star", "hotel-five-star" })
        {
            Assert.True(EstateBuildings.Upgrade(w, club.Id, hotel.X, hotel.Y).Ok);
            w.Date = w.Projects[^1].End;
            Stadium.Daily(w);
            hotel = club.Buildings.Single(b => b.X == hotel.X && b.Y == hotel.Y);
            Assert.Equal(tier, hotel.Key);
        }
        Assert.Equal(0.1, FacilityEffects.Of(club, "commercial.hospitality") - bare, 6);
    }

    [Fact(DisplayName = "G7a The upgrade command is saved and replayed, and the Estate page offers upgrades on the club's buildings")]
    public async Task Command_and_page()
    {
        string json = System.Text.Json.JsonSerializer.Serialize<GameCommand>(new UpgradeOnEstate(3, 4));
        Assert.Contains("upgrade-on-estate", json);
        Assert.DoesNotContain("StartOn", json);
        Assert.Equal(new UpgradeOnEstate(3, 4), System.Text.Json.JsonSerializer.Deserialize<GameCommand>(json));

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
        var shop = Built(w, club, map, "club-shop");
        var page = shell.Estate;
        shell.NavigateTo("Estate");
        page.Refresh(w);
        Assert.DoesNotContain(page.BuildingOptions, o => o.Key == "megastore");
        Assert.Contains(page.BuildingOptions, o => o.Key == "club-shop" && o.Chain == "Upgrades to: megastore");
        Assert.Contains(page.BuildingOptions, o => o.Category == "sustainability");
        var row = Assert.Single(page.Buildings);
        Assert.True(row.CanUpgrade);
        Assert.Contains("megastore", row.UpgradeNote);
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)row.Upgrade!).ExecuteAsync(null);
        Assert.NotNull(EstateBuildings.Upgrading(w, club.Id, shop));
        page.Refresh(w);
        row = Assert.Single(page.Buildings);
        Assert.False(row.CanUpgrade);
        Assert.False(row.CanDemolish);
        Assert.Contains("megastore", row.Status);
        Assert.Contains(page.Drawing!.Buildings, m => m.X == shop.X && m.Y == shop.Y && m.Label.EndsWith('…'));

        var meta = SaveFile.Write(w, dir.File("u.db"), "test", new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc));
        var (back, _) = SaveFile.Read(dir.File("u.db"));
        Assert.Equal(meta.WorldHash, back.ComputeHash());
        Assert.NotNull(EstateBuildings.Upgrading(back, club.Id, back.Club(club.Id).Buildings.Single()));
    }
}
