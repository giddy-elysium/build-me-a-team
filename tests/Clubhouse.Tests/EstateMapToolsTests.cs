using Clubhouse.App;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Estate;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Grounds 2.0 slice G6b: choosing several plots, search and filters, the grid and full screen on the Estate page.</summary>
public sealed class EstateMapToolsTests : IDisposable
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

    /// <summary>Two plots that share an edge.</summary>
    static (Parcel A, Parcel B) Neighbours(EstateMap map)
    {
        foreach (var a in map.Parcels)
            if (map.ParcelAt(a.X + a.W, a.Y) is { } b && b.Id != a.Id) return (a, b);
        throw new InvalidOperationException("No neighbouring plots.");
    }

    [Fact(DisplayName = "G6b Shift-click and shift-drag choose several plots, and the panel describes them together")]
    public async Task Several_plots()
    {
        var (shell, page, _, _, map) = await Page();
        using var _shell = shell;
        var (a, b) = Neighbours(map);
        page.Drawing!.Pick!(a.Id);
        Assert.True(page.HasPlot);
        page.Drawing!.Choose!([b.Id], PickMode.Toggle);
        Assert.False(page.HasPlot);
        Assert.True(page.HasPlots);
        Assert.Equal([a.Id, b.Id], page.Chosen);
        Assert.Equal(new HashSet<int> { a.Id, b.Id }, page.Drawing!.Chosen);
        Assert.Equal($"2 plots, {a.Area + b.Area} squares", page.PlotTitle);
        Assert.Contains(page.Facts, f => f.Label == "Joined up" && f.Value.StartsWith("Yes", StringComparison.Ordinal));

        page.Drawing!.Choose!([b.Id], PickMode.Toggle);
        Assert.True(page.HasPlot);
        Assert.Equal(a.Id, page.Drawing!.Selected);
        page.ClearChoiceCommand.Execute(null);
        Assert.Empty(page.Chosen);
        Assert.False(page.HasPlot || page.HasPlots);

        var far = map.Parcels.First(p => Math.Abs(p.X - a.X) > 10 && Math.Abs(p.Y - a.Y) > 10);
        Assert.False(EstateViewModel.JoinedUp([a, far]));
        Assert.True(EstateViewModel.JoinedUp([a, b]));
    }

    [Fact(DisplayName = "G6b Several plots for sale can be bought together at their asking prices")]
    public async Task Buy_several()
    {
        var (shell, page, w, club, map) = await Page();
        using var _shell = shell;
        var sale = map.Parcels.Where(p => LandDeals.CantBuy(w, club, p) is null).OrderBy(p => LandValue.Asking(w, club, map, p)).Take(2).ToList();
        Assert.Equal(2, sale.Count);
        page.Choose([sale[0].Id, sale[1].Id], PickMode.Replace);
        Assert.True(page.CanBuyAll);
        Assert.Contains("for the 2 for sale", page.BuyAllLabel);
        await page.BuyAllCommand.ExecuteAsync(null);
        Assert.True(LandDeals.Owns(club, sale[0].Id) && LandDeals.Owns(club, sale[1].Id), page.Feedback);
        Assert.False(page.CanBuyAll);
    }

    [Fact(DisplayName = "G6b Search and filters find plots, fade the rest on the map and list what they find")]
    public async Task Search_and_filter()
    {
        var (shell, page, w, club, map) = await Page();
        using var _shell = shell;
        Assert.False(page.Searching);
        Assert.Null(page.Drawing!.Highlight);

        page.Filter = page.Filters.Single(f => f.Name == "For sale");
        Assert.True(page.Searching);
        var forSale = map.Parcels.Where(p => p.ForSale && !LandDeals.Owns(club, p.Id)).Select(p => p.Id).ToHashSet();
        Assert.Equal(forSale, page.Drawing!.Highlight);
        Assert.Equal($"{forSale.Count} plots match.", page.SearchNote);
        Assert.Equal(Math.Min(12, forSale.Count), page.Results.Count);

        page.SearchText = "shops";
        Assert.All(page.Drawing!.Highlight!, id => Assert.True(map.Parcels[id].Use == LandUse.Shops && forSale.Contains(id)));
        page.Results.FirstOrDefault()?.Pick.Execute(null);
        if (page.Results.Count > 0) Assert.True(page.HasPlot);

        page.ClearSearchCommand.Execute(null);
        Assert.False(page.Searching);
        Assert.Null(page.Drawing!.Highlight);

        page.SearchText = "park";
        Assert.All(page.Drawing!.Highlight!, id => Assert.Equal(LandUse.Park, map.Parcels[id].Use));
        page.SearchText = "no such thing";
        Assert.Empty(page.Drawing!.Highlight!);
        Assert.Equal("No plots match.", page.SearchNote);
    }

    [Fact(DisplayName = "G6b The grid and full screen are switched from the page")]
    public async Task Grid_and_full_screen()
    {
        var (shell, page, _, _, _) = await Page();
        using var _shell = shell;
        Assert.False(page.ShowGrid);
        page.ShowGrid = true;
        Assert.True(page.ShowGrid);
        Assert.Equal("Full screen", page.FullScreenLabel);
        page.ToggleFullScreenCommand.Execute(null);
        Assert.True(page.FullScreen);
        Assert.Equal("Exit full screen", page.FullScreenLabel);
        page.ToggleFullScreenCommand.Execute(null);
        Assert.False(page.FullScreen);
    }
}
