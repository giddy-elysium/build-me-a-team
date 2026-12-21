using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Estate;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>The Estate page in each of its states: overlays, search and filters, one plot or several, buying, and buildings.</summary>
public sealed class EstatePageTests : IDisposable
{
    readonly TempDir _dir = new();
    readonly GameWorker _worker = new();

    public void Dispose()
    {
        _worker.Dispose();
        _dir.Dispose();
    }

    async Task<(ShellViewModel Shell, EstateViewModel Page, World World, Club Club, EstateMap Map)> Page(bool ownAll = false)
    {
        var (shell, _) = await AppTests.NewCareer(new CareerStore(_dir.Path), _worker);
        var w = shell.World;
        var club = w.Club(w.Career!.Club!.Value);
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        var map = EstateMap.Of(w, club);
        if (ownAll)
            foreach (var p in map.Parcels)
                club.Land.Add(new LandHolding { Parcel = p.Id, Price = 1, Bought = w.Date });
        shell.NavigateTo("Estate");
        shell.Estate.Refresh(w);
        return (shell, shell.Estate, w, club, map);
    }

    static BuildingDef Def(string key) => Catalogue.Current.FindBuilding(key)!;

    /// <summary>The first square where a building can go, nearest the ground first, optionally inside one plot.</summary>
    static (int X, int Y) Spot(World w, Club club, EstateMap map, BuildingDef def, Parcel? inside = null)
    {
        var (gx, gy, _, _) = map.Ground;
        var squares = from y in Enumerable.Range(0, EstateMap.Size)
                      from x in Enumerable.Range(0, EstateMap.Size)
                      where inside is null || inside.Contains(x, y)
                      orderby Math.Abs(x - gx) + Math.Abs(y - gy)
                      select (x, y);
        return squares.First(s => EstateBuildings.CantPlace(w, club, def, s.x, s.y, false) is null);
    }

    static readonly int[] Shares = [100, 95, 90, 85];

    static string Fact(EstateViewModel page, string label) => page.Facts.Single(f => f.Label == label).Value;

    [Fact(DisplayName = "Estate page: out of work, it says so and its buttons do nothing")]
    public async Task Unemployed()
    {
        var (w, _) = TestWorlds.New();
        var page = new EstateViewModel(null!);
        // before the first refresh nothing is drawn, whatever is changed
        page.SearchText = "shops";
        page.Overlay = page.Overlays[1];
        page.Choose([1], PickMode.Replace);
        page.CancelPlacingCommand.Execute(null);
        Assert.Null(page.Drawing);

        page.Refresh(w);
        Assert.Equal("You are not managing a club.", page.Empty);
        Assert.Null(page.Drawing);
        Assert.Empty(page.Tiles);
        page.Suit = page.SuitFor[1];
        page.Offer = new Choice(100, "The asking price");
        await page.BuyCommand.ExecuteAsync(null);
        await page.BuyAllCommand.ExecuteAsync(null);
        page.Offer = null;
        await page.BuyCommand.ExecuteAsync(null);
        Assert.Null(page.Feedback);
    }

    [Theory(DisplayName = "Estate page: each setting is named and described on its tile")]
    [InlineData(Setting.City, "Built up")]
    [InlineData(Setting.Town, "A town")]
    [InlineData(Setting.NewTown, "Room to grow")]
    [InlineData(Setting.Rural, "The country")]
    public void Settings(Setting setting, string note)
    {
        var (w, _, club) = TestWorlds.WithCareer(seed: 77);
        club.Setting = setting;   // read when the map is first made
        var page = new EstateViewModel(null!);
        page.Refresh(w);
        var map = EstateMap.Of(w, club);
        Assert.Equal(setting, map.Setting);
        var tile = page.Tiles[0];
        Assert.Equal(("Setting", EstateMap.Name(setting)), (tile.Caption, tile.Value));
        Assert.StartsWith(note, tile.Note, StringComparison.Ordinal);
        Assert.Equal(map.HasRail, tile.Note!.EndsWith("a railway runs past", StringComparison.Ordinal));
        Assert.Equal("The ground itself", page.Tiles[1].Note);
    }

    [Fact(DisplayName = "Estate page: each overlay colours the map its own way and says what its colours mean")]
    public async Task Overlays()
    {
        var (shell, page, _, _, _) = await Page();
        using var _shell = shell;
        var legends = new HashSet<string>();
        foreach (var choice in page.Overlays.Reverse())
        {
            page.Overlay = choice;
            var overlay = (EstateOverlay)choice.Value;
            var d = page.Drawing!;
            Assert.Equal(overlay, d.Overlay);
            Assert.Equal(overlay == EstateOverlay.Suitability, page.ShowSuitFor);
            Assert.Equal(overlay is EstateOverlay.ForSale or EstateOverlay.Commercial, d.Scores is not null);
            Assert.Equal(overlay == EstateOverlay.Suitability, d.Fits is not null);
            if (overlay == EstateOverlay.ForSale) Assert.All(d.Scores!, kv => Assert.InRange(kv.Value, 0, 1));
            Assert.True(legends.Add(page.Legend), page.Legend);
        }
        Assert.Equal(page.Overlays.Count, legends.Count);

        // under suitability, choosing another building redraws the map for it; under any other overlay it changes nothing
        page.Overlay = page.Overlays.Single(o => o.Value == (int)EstateOverlay.Suitability);
        var before = page.Drawing;
        page.Suit = page.SuitFor.Single(s => s.Hint == "fan-zone");
        Assert.NotSame(before, page.Drawing);
        Assert.Equal(page.Drawing!.Map.Parcels.Count, page.Drawing.Fits!.Count);
        page.Overlay = page.Overlays[0];
        before = page.Drawing;
        page.Suit = page.SuitFor[0];
        Assert.Same(before, page.Drawing);
    }

    [Fact(DisplayName = "Estate page: each filter finds its own plots, and a search finds one, several or none")]
    public async Task Filters_and_search()
    {
        var (shell, page, w, club, map) = await Page(ownAll: true);
        using var _shell = shell;
        Func<Parcel, bool>[] rules =
        [
            _ => true,
            _ => false,   // every plot is the club's, so none is for sale
            _ => true,
            p => !p.Protected,
            p => map.DistanceToGround(p) <= 5,
            p => p.Protected,
        ];
        for (int f = 1; f < page.Filters.Count; f++)
        {
            page.Filter = page.Filters[f];
            var expected = map.Parcels.Where(rules[f]).Select(p => p.Id).ToHashSet();
            Assert.Equal(expected, page.Drawing!.Highlight);
            Assert.Equal(Math.Min(12, expected.Count), page.Results.Count);
            Assert.Equal(expected.Count switch { 0 => "No plots match.", 1 => "1 plot matches.", var n => $"{n} plots match." }, page.SearchNote);
        }

        // the club's land, searched for a building on it: exactly one plot
        var hotel = Def("hotel-five-star");
        var (sx, sy) = Spot(w, club, map, hotel);
        var near = map.ParcelAt(sx, sy)!;
        club.Buildings.Add(new EstateBuilding { Key = hotel.Key, X = sx, Y = sy, Built = w.Date });
        page.Filter = page.Filters[2];
        page.SearchText = hotel.Name;
        Assert.Equal("1 plot matches.", page.SearchNote);
        var row = Assert.Single(page.Results);
        Assert.Equal("The club's", row.Asking);
        row.Pick.Execute(null);
        Assert.Equal(near.Id, page.Drawing!.Selected);
        Assert.Contains(hotel.Name, Fact(page, "Buildings"), StringComparison.Ordinal);

        // words for road access, and a search with words alone
        page.Filter = page.Filters[0];
        page.SearchText = "road";
        Assert.NotEmpty(page.Drawing!.Highlight!);
        page.SearchText = "  ";
        Assert.False(page.Searching);
        Assert.Null(page.Drawing!.Highlight);
        Assert.Equal("", page.SearchNote);
    }

    [Fact(DisplayName = "Estate page: a plot for sale offers four prices and says whether it is within the manager's authority")]
    public async Task Plot_for_sale()
    {
        var (shell, page, w, club, map) = await Page();
        using var _shell = shell;
        var sale = map.Parcels.Where(p => LandDeals.CantBuy(w, club, p) is null).OrderBy(p => LandValue.Asking(w, club, map, p)).ToList();
        var cheap = sale[0];
        long asking = LandValue.Asking(w, club, map, cheap);
        long authority = Stadium.Authority(w.Tier(club.Id));

        page.Market[0].Pick.Execute(null);
        Assert.True(page.HasPlot);
        page.Drawing!.Pick!(cheap.Id);
        Assert.False(page.HasPlots);
        Assert.True(page.ForSaleNow && page.CanOffer);
        Assert.Equal(Shares, page.Offers.Select(o => o.Value));
        Assert.StartsWith("The asking price, ", page.Offers[0].Name, StringComparison.Ordinal);
        Assert.StartsWith("95% of it, ", page.Offers[1].Name, StringComparison.Ordinal);
        Assert.Equal(Format.Money(asking), Fact(page, "Asking"));
        Assert.Equal("For sale", Fact(page, "Status"));
        Assert.Contains("of the best spot on the map", Fact(page, "For business"), StringComparison.Ordinal);
        Assert.All(page.Fits, f => Assert.False(f.CanPlace));
        Assert.All(page.Fits, f => Assert.EndsWith(" · once the plot is bought", f.Note, StringComparison.Ordinal));
        if (asking <= authority)
        {
            Assert.Equal("good", page.SaleKind);
            Assert.Contains("within your authority", page.SaleNote, StringComparison.Ordinal);
        }

        // the offer chosen is kept when the page is read again
        page.Offer = page.Offers[2];
        page.Refresh(w);
        Assert.Equal(90, page.Offer!.Value);

        // a plot above the manager's authority goes to the board, which may say yes or no
        if (sale.FirstOrDefault(p => LandValue.Asking(w, club, map, p) > authority) is { } dear)
        {
            page.Drawing!.Pick!(dear.Id);
            Assert.Contains("so the board decides", page.SaleNote, StringComparison.Ordinal);
            Assert.Equal(Stadium.BoardDecision(w, club.Id, LandValue.Asking(w, club, map, dear)).Approved ? "warn" : "bad", page.SaleKind);
            club.Board.Confidence = 0;
            page.Refresh(w);
            if (!Stadium.BoardDecision(w, club.Id, LandValue.Asking(w, club, map, dear)).Approved) Assert.Equal("bad", page.SaleKind);
            club.Board.Confidence = 80;
        }

        // without the money
        page.Drawing!.Pick!(cheap.Id);
        long balance = club.Balance;
        club.Balance = asking - 1;
        page.Refresh(w);
        Assert.Equal("bad", page.SaleKind);
        Assert.EndsWith("not enough to pay the asking price.", page.SaleNote, StringComparison.Ordinal);
        club.Balance = balance;

        // a seller who turned the club down won't talk for a while
        club.LandTalks.Add(new LandTalk { Parcel = cheap.Id, Until = w.Date.AddDays(10) });
        page.Refresh(w);
        Assert.False(page.ForSaleNow || page.CanOffer);
        Assert.StartsWith("The seller turned down our last offer", page.SaleNote, StringComparison.Ordinal);
        Assert.Equal("neutral", page.SaleKind);
        Assert.Empty(page.Offers);
        Assert.Null(page.Offer);
        club.LandTalks.Clear();

        // buying it at the asking price
        page.Refresh(w);
        page.Offer = page.Offers[0];
        await page.BuyCommand.ExecuteAsync(null);
        Assert.True(LandDeals.Owns(club, cheap.Id), page.Feedback);
        Assert.Equal("good", page.FeedbackKind);
        Assert.Equal("good", page.SaleKind);
        Assert.StartsWith("Bought for ", page.SaleNote, StringComparison.Ordinal);
        Assert.StartsWith(Format.ShortDate(w.Date), Fact(page, "Bought"), StringComparison.Ordinal);
        Assert.Equal("The club's", Fact(page, "Status"));
        Assert.All(page.Fits, f => Assert.True(f.CanPlace));
        Assert.All(page.Fits, f => Assert.Equal(Format.Money(Def(KeyOf(f.Name)).Cost), f.Note));
        Assert.Contains("The ground and 1 plots", page.Tiles[1].Note, StringComparison.Ordinal);
    }

    static string KeyOf(string name) => Catalogue.Current.Buildings.First(b => b.Name == name).Key;

    [Fact(DisplayName = "Estate page: a plot not for sale says why, and protected land can't be built on")]
    public async Task Plots_not_for_sale()
    {
        var (shell, page, w, club, map) = await Page();
        using var _shell = shell;
        var held = map.Parcels.First(p => !p.ForSale && !p.Protected && EstatePlanning.Fitting(w, club, p).Any());
        page.Drawing!.Pick!(held.Id);
        Assert.Equal("The owner isn't selling.", page.SaleNote);
        Assert.Equal("Not for sale", Fact(page, "Status"));
        Assert.Equal("", page.PlotNote);
        Assert.False(page.ForSaleNow);
        Assert.All(page.Fits, f => Assert.EndsWith(" · if the plot came up for sale", f.Note, StringComparison.Ordinal));
        Assert.Contains(page.Facts, f => f.Label == "For business");

        var park = map.Parcels.First(p => p.Protected);
        page.Drawing!.Pick!(park.Id);
        Assert.Equal("Protected land that isn't for sale.", page.SaleNote);
        Assert.Equal("Protected land: it isn't for sale and can't be built on.", page.PlotNote);
        Assert.Equal("Not for sale (protected)", Fact(page, "Status"));
        Assert.DoesNotContain(page.Facts, f => f.Label == "For business");
        Assert.Empty(page.Fits);
        Assert.Equal("None", Fact(page, "Buildings"));

        // road access and distance read both ways
        var roads = map.Parcels.Select(p => map.HasRoad(p)).ToHashSet();
        foreach (var p in map.Parcels.Where(p => map.HasRoad(p)).Take(1).Concat(map.Parcels.Where(p => !map.HasRoad(p)).Take(1)))
        {
            page.Drawing!.Pick!(p.Id);
            Assert.Equal(map.HasRoad(p) ? "On a road" : "No road access", Fact(page, "Road"));
            Assert.False(string.IsNullOrEmpty(Fact(page, "Next door")));
        }
        Assert.Contains(true, roads);
        var next = map.Parcels.MinBy(map.DistanceToGround)!;
        page.Drawing!.Pick!(next.Id);
        int gap = map.DistanceToGround(next);
        Assert.Equal(gap <= 1 ? "Next to the ground" : $"{gap} squares away", Fact(page, "From the ground"));

        // the map's tooltips: a plot, and a road or the ground (no plot)
        var (tx, ty) = (next.X, next.Y);
        Assert.StartsWith(EstateMap.Name(next.Use) + ", ", page.Drawing!.Tip(tx, ty), StringComparison.Ordinal);
        var (gx, gy, _, _) = map.Ground;
        Assert.Equal(EstateMap.Name(map[gx, gy].Use), page.Drawing!.Tip(gx, gy));

        // a pick off the map shows no plot
        page.Choose([map.Parcels.Count + 5], PickMode.Replace);
        Assert.Equal("", page.PlotTitle);
        Assert.Empty(page.Facts);
        Assert.Empty(page.Chosen);
        Assert.False(page.HasPlot);
        // and a negative id is dropped the same way, instead of crashing the page
        page.Choose([-1], PickMode.Replace);
        Assert.Empty(page.Chosen);
        Assert.False(page.HasPlot);
    }

    [Fact(DisplayName = "Estate page: several plots are described together, and buying them all says how many were bought")]
    public async Task Several_plots()
    {
        var (shell, page, w, club, map) = await Page();
        using var _shell = shell;
        var authority = Stadium.Authority(w.Tier(club.Id));
        var sale = map.Parcels.Where(p => LandDeals.CantBuy(w, club, p) is null && LandValue.Asking(w, club, map, p) <= authority)
                              .OrderBy(p => LandValue.Asking(w, club, map, p)).Take(2).OrderBy(map.DistanceToGround).ToList();
        Assert.Equal(2, sale.Count);
        var park = map.Parcels.First(p => p.Protected);
        var held = map.Parcels.First(p => !p.ForSale && !p.Protected);
        var mine = map.Parcels.First(p => !p.ForSale && !p.Protected && p.Id != held.Id);
        club.Land.Add(new LandHolding { Parcel = mine.Id, Price = 1, Bought = w.Date });

        // nothing for sale among them: nothing to buy
        page.Choose([park.Id, held.Id], PickMode.Replace);
        page.Choose([mine.Id], PickMode.Add);
        page.Choose([park.Id], PickMode.Add);   // adding one already chosen keeps it
        Assert.Equal([park.Id, held.Id, mine.Id], page.Chosen);
        Assert.True(page.HasPlots);
        Assert.Equal("1 the club's, 0 for sale, 2 not for sale", Fact(page, "Status"));
        Assert.Equal("1 of them protected: they can't be built on.", page.PlotNote);
        Assert.False(page.CanBuyAll);
        Assert.Equal("", page.SaleNote);

        // two for sale, more than the club has
        page.Choose([sale[0].Id, sale[1].Id], PickMode.Replace);
        Assert.Equal("", page.PlotNote);
        Assert.True(page.CanBuyAll);
        long first = LandValue.Asking(w, club, map, sale[0]);
        club.Balance = first + 1;
        page.Refresh(w);
        Assert.Equal("bad", page.SaleKind);
        Assert.EndsWith("not enough for all of them.", page.SaleNote, StringComparison.Ordinal);

        // enough for the nearer one only
        await page.BuyAllCommand.ExecuteAsync(null);
        Assert.StartsWith("Bought 1 of the 2 plots. ", page.Feedback, StringComparison.Ordinal);
        Assert.Equal("warn", page.FeedbackKind);
        Assert.True(LandDeals.Owns(club, sale[0].Id));
        Assert.False(LandDeals.Owns(club, sale[1].Id));

        // with no money nothing is bought
        club.Balance = 0;
        page.Choose([sale[1].Id, held.Id], PickMode.Replace);
        await page.BuyAllCommand.ExecuteAsync(null);
        Assert.StartsWith("Bought 0 of the 1 plots.", page.Feedback, StringComparison.Ordinal);
        Assert.Equal("bad", page.FeedbackKind);
    }

    [Fact(DisplayName = "Estate page: the club's buildings show their trade, upgrade, the work under way, and can be knocked down")]
    public async Task Owned_buildings()
    {
        var (shell, page, w, club, map) = await Page(ownAll: true);
        using var _shell = shell;
        string[] keys = ["club-shop", "fan-zone", "hotel-five-star", "car-park"];
        foreach (var key in keys)
        {
            var (x, y) = Spot(w, club, map, Def(key));
            club.Buildings.Add(new EstateBuilding { Key = key, X = x, Y = y, Built = w.Date });
        }
        page.Refresh(w);
        OwnedBuildingRow Row(string name) => page.Buildings.Single(b => b.Name == name);

        var shop = Row(Def("club-shop").Name);
        Assert.StartsWith("Open since ", shop.Status, StringComparison.Ordinal);
        Assert.True(shop.CanDemolish && shop.CanUpgrade);
        Assert.Equal($"Upgrade: {Format.Money(Def("megastore").Cost)}", shop.UpgradeLabel);
        Assert.Contains("would take", shop.UpgradeNote, StringComparison.Ordinal);
        Assert.True(shop.HasTrade);
        Assert.True(shop.TradeKind is "good" or "bad", shop.TradeKind);
        Assert.StartsWith("Takes ", shop.Trade, StringComparison.Ordinal);

        var fans = Row(Def("fan-zone").Name);   // its upgrade doesn't trade
        Assert.True(fans.CanUpgrade && fans.HasUpgradeNote);
        Assert.DoesNotContain("would take", fans.UpgradeNote, StringComparison.Ordinal);
        Assert.False(fans.HasTrade);
        Assert.Equal("neutral", fans.TradeKind);

        var top = Row(Def("hotel-five-star").Name);   // as big as it gets
        Assert.False(top.CanUpgrade || top.HasUpgradeNote);
        Assert.Equal("", top.UpgradeLabel);

        // upgrading starts work: the building stays open but can't be knocked down or upgraded again
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)shop.Upgrade!).ExecuteAsync(null);
        Assert.Equal("good", page.FeedbackKind);
        page.Refresh(w);
        shop = Row(Def("club-shop").Name);
        Assert.StartsWith("Open while it becomes a megastore, ready ", shop.Status, StringComparison.Ordinal);
        Assert.False(shop.CanDemolish || shop.CanUpgrade || shop.HasUpgradeNote);
        Assert.Contains(page.Drawing!.Buildings, m => m.Label.EndsWith('…'));
        Assert.DoesNotContain(page.Buildings, b => b.Name == Def("megastore").Name);

        // an upgrade planned for next month
        shell.ProjectTerms.Refresh(w.Date);
        shell.ProjectTerms.Start = shell.ProjectTerms.Starts[ProjectTermsChoice.NextMonth];
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)Row(Def("fan-zone").Name).Upgrade!).ExecuteAsync(null);
        page.Refresh(w);
        Assert.StartsWith("Open; planned to become a fan village from ", Row(Def("fan-zone").Name).Status, StringComparison.Ordinal);

        // a new building planned for next month is listed as planned
        page.BuildingOptions.Single(o => o.Key == "community-pitch").Place.Execute(null);
        var (px, py) = Spot(w, club, map, Def("community-pitch"));
        page.Placing!.Place(px, py);
        await AppTests.Idle(shell);
        page.Refresh(w);
        Assert.StartsWith("Planned, starts ", Row(Def("community-pitch").Name).Status, StringComparison.Ordinal);
        Assert.False(Row(Def("community-pitch").Name).CanDemolish);
        shell.ProjectTerms.Start = shell.ProjectTerms.Starts[ProjectTermsChoice.Now];

        // knocking one down
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)Row(Def("car-park").Name).Demolish!).ExecuteAsync(null);
        Assert.DoesNotContain(club.Buildings, b => b.Key == "car-park");
        page.Refresh(w);
        Assert.DoesNotContain(page.Buildings, b => b.Name == Def("car-park").Name);
    }

    [Fact(DisplayName = "Estate page: the building options say what each costs, gives, needs and trades")]
    public async Task Building_options()
    {
        var (shell, page, _, _, _) = await Page();
        using var _shell = shell;
        foreach (var o in page.BuildingOptions)
        {
            var def = Def(o.Key);
            Assert.Equal(def.Category, o.Category);
            Assert.Equal(def.Revenue is not null, o.HasTrades);
            Assert.Equal(Catalogue.Current.UpgradeTo(def.Key) is not null, o.HasChain);
            Assert.Equal(def.Gives.Count > 0, o.HasGives);
            Assert.Equal(def.NeedsRoad || def.NearGround > 0, o.Needs.StartsWith("Needs ", StringComparison.Ordinal));
        }
        Assert.Equal("Upgrades to: four-star hotel, then five-star hotel", page.BuildingOptions.Single(o => o.Key == "hotel").Chain);
        Assert.Contains(page.BuildingOptions, o => o.Trades.Contains(" staff (", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "Estate page: placing a building shows where it can go, turns, refuses a bad square and can be called off")]
    public async Task Placing()
    {
        var (shell, page, w, club, map) = await Page(ownAll: true);
        using var _shell = shell;
        var offices = Def("offices");
        page.BuildingOptions.Single(o => o.Key == "offices").Place.Execute(null);
        Assert.True(page.IsPlacing);
        Assert.Contains(offices.Name.ToLowerInvariant(), page.PlacingNote, StringComparison.Ordinal);
        var ghost = page.Placing!;
        Assert.Equal(offices.Name, ghost.Name);
        Assert.Equal((offices.W, offices.H), ghost.Size);
        ghost.Rotate();
        Assert.True(ghost.Turned);
        Assert.Equal((offices.H, offices.W), ghost.Size);
        ghost.Rotate();

        // a bad square: the tooltip and a click both say why
        Assert.Equal(ghost.Check(EstateMap.Size - 1, 0), ghost.Tip(EstateMap.Size - 1, 0));
        ghost.Place(EstateMap.Size - 1, 0);
        Assert.Equal("bad", page.FeedbackKind);
        Assert.Equal("It runs off the map.", page.Feedback);
        Assert.True(page.IsPlacing);

        // a good square: what it would earn there
        var (x, y) = Spot(w, club, map, offices);
        Assert.StartsWith($"Place the {offices.Name.ToLowerInvariant()} here: about ", ghost.Tip(x, y), StringComparison.Ordinal);
        ghost.Cancel();
        Assert.False(page.IsPlacing);
        Assert.Null(page.Drawing!.Ghost);

        // a building that doesn't trade has no estimate
        page.BuildingOptions.Single(o => o.Key == "fan-zone").Place.Execute(null);
        var (fx, fy) = Spot(w, club, map, Def("fan-zone"));
        Assert.Equal($"Place the {Def("fan-zone").Name.ToLowerInvariant()} here", page.Placing!.Tip(fx, fy));
        page.CancelPlacingCommand.Execute(null);
        Assert.False(page.IsPlacing);

        // placing from what fits on a chosen plot
        var plot = map.ParcelAt(x, y)!;   // offices fit here, so at least one building does
        page.Drawing!.Pick!(plot.Id);
        var fit = page.Fits.First();
        Assert.True(fit.CanPlace);
        fit.Place.Execute(null);
        Assert.True(page.IsPlacing);
        Assert.Equal(fit.Name, page.Placing!.Name);
        var (ax, ay) = Spot(w, club, map, Def(KeyOf(fit.Name)), plot);
        page.Placing!.Place(ax, ay);
        await AppTests.Idle(shell);
        Assert.False(page.IsPlacing);
        Assert.Single(EstateBuildings.Building(w, club.Id));
        page.Refresh(w);
        Assert.Contains(page.Drawing!.Buildings, m => m.Label.EndsWith('…'));
        Assert.Contains(" (being built)", Fact(page, "Buildings"), StringComparison.Ordinal);
    }
}
