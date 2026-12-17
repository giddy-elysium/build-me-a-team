using Clubhouse.App;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Estate;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 3b: buying land round the ground.</summary>
public sealed class LandTests
{
    /// <summary>A career club with money, a happy board, and the nearest plot for sale on its estate.</summary>
    static (World World, Club Club, EstateMap Map, Parcel Plot) Career()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        var map = EstateMap.Of(w, club);
        var plot = map.Parcels.Where(p => p.ForSale).OrderBy(map.DistanceToGround).First();
        return (w, club, map, plot);
    }

    [Fact(DisplayName = "3b An offer at the asking price buys the plot: paid at once, recorded, and in the news")]
    public void Buy_at_asking()
    {
        var (w, club, map, plot) = Career();
        long asking = LandValue.Asking(w, club, map, plot);
        long before = club.Balance;
        var r = LandDeals.Offer(w, club.Id, plot.Id, asking);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(before - asking, club.Balance);
        var held = Assert.Single(club.Land);
        Assert.Equal((plot.Id, asking, w.Date), (held.Parcel, held.Price, held.Bought));
        Assert.True(LandDeals.Owns(club, plot.Id));
        Assert.Equal("The club already owns it.", LandDeals.Offer(w, club.Id, plot.Id, asking).Message);
        Assert.Contains(w.News, n => n.Contains($"{club.Name} buy {plot.Area} squares", StringComparison.Ordinal));
        Assert.Equal(LandValue.Of(w, club, map, plot), LandDeals.Value(w, club));
    }

    [Fact(DisplayName = "3b A low offer is turned down and the seller won't talk for 60 days; land not for sale can't be bought")]
    public void Low_offer_refused()
    {
        var (w, club, map, plot) = Career();
        long least = LandValue.Least(w, club, map, plot);
        var r = LandDeals.Offer(w, club.Id, plot.Id, least - 1000);
        Assert.False(r.Ok);
        Assert.StartsWith("The seller turns down", r.Message);
        Assert.Empty(club.Land);
        Assert.StartsWith("The seller turned down our last offer", LandDeals.Offer(w, club.Id, plot.Id, least).Message);
        w.Date = w.Date.AddDays(LandDeals.CoolingOffDays);
        Assert.True(LandDeals.Offer(w, club.Id, plot.Id, LandValue.Least(w, club, map, plot)).Ok);
        Assert.Empty(club.LandTalks);

        var notForSale = map.Parcels.First(p => !p.ForSale);
        Assert.False(LandDeals.Offer(w, club.Id, notForSale.Id, 1_000_000_000).Ok);
    }

    [Fact(DisplayName = "3b Above the manager's authority the board decides, and the club must have the money")]
    public void Board_and_money()
    {
        var (w, club, map, plot) = Career();
        long asking = LandValue.Asking(w, club, map, plot);
        club.Balance = asking - 1;
        Assert.StartsWith("The offer is", LandDeals.Offer(w, club.Id, plot.Id, asking).Message);
        club.Balance = 500_000_000;
        club.Board.Confidence = 0;
        long big = Clubhouse.Core.Clubs.Stadium.Authority(w.Tier(club.Id)) + asking;
        var r = LandDeals.Offer(w, club.Id, plot.Id, big);
        if (!Clubhouse.Core.Clubs.Stadium.BoardDecision(w, club.Id, big).Approved) Assert.False(r.Ok);
    }

    [Fact(DisplayName = "3b Land bought is saved and read back, and the offer replays")]
    public void Saved_and_replayed()
    {
        using var dir = new TempDir();
        var (w, club, map, plot) = Career();
        var session = new GameSession(w);
        Assert.True(session.Execute(new BuyLand(plot.Id, LandValue.Asking(w, club, map, plot))).Ok);
        var other = map.Parcels.Where(p => p.ForSale && p.Id != plot.Id).OrderBy(map.DistanceToGround).First();
        Assert.False(session.Execute(new BuyLand(other.Id, 1000)).Ok);
        var meta = SaveFile.Write(w, dir.File("l.db"), "test", new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc));
        var (back, _) = SaveFile.Read(dir.File("l.db"));
        Assert.Equal(meta.WorldHash, back.ComputeHash());
        Assert.Null(WorldComparer.FirstDifference(w, back));
        Assert.Equal(plot.Id, Assert.Single(back.Club(club.Id).Land).Parcel);
        Assert.Equal(other.Id, Assert.Single(back.Club(club.Id).LandTalks).Parcel);

        string json = System.Text.Json.JsonSerializer.Serialize<GameCommand>(new BuyLand(3, 250_000));
        Assert.Contains("buy-land", json);
        Assert.Equal(new BuyLand(3, 250_000), System.Text.Json.JsonSerializer.Deserialize<GameCommand>(json));
    }

    [Fact(DisplayName = "3b The Estate page lists the plots on the market and buys the chosen one")]
    public async Task Estate_page_buys()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        var page = shell.Estate;
        shell.NavigateTo("Estate");
        page.Refresh(shell.World);
        Assert.NotEmpty(page.Market);
        page.Market[0].Pick.Execute(null);
        Assert.True(page.ForSaleNow);
        Assert.Equal(4, page.Offers.Count);
        Assert.Equal(100, page.Offer?.Value);
        await page.BuyCommand.ExecuteAsync(null);
        Assert.Equal("good", page.FeedbackKind);
        Assert.Single(club.Land);
        Assert.False(page.ForSaleNow);
        Assert.Contains(club.Land[0].Parcel, page.Drawing!.Owned);
        Assert.DoesNotContain(club.Land[0].Parcel, page.Drawing!.ForSale);
    }
}
