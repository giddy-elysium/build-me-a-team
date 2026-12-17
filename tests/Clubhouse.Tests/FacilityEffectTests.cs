using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Simulation;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 2b: what facilities do to crowds, atmosphere, home advantage, income and running costs, and their upkeep.</summary>
public sealed class FacilityEffectTests
{
    /// <summary>A career club (second division) with no facilities at all.</summary>
    static (World World, GameSimulator Sim, Club Club) Without()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        club.Facilities.Clear();
        club.TrainingGround = null;
        return (w, sim, club);
    }

    static void Set(Club club, string key, int level)
    {
        club.Facilities.RemoveAll(f => f.Key == key);
        if (level > 0) club.Facilities.Add(new Facility { Key = key, Level = level, Condition = 1 });
    }

    static double Amount(string key, int level, string channel) => Catalogue.Current.Facility(key).Level(level).Gives.Single(e => e.Channel == channel).Amount;

    [Fact(DisplayName = "2b A club's facilities add up by channel, at their current levels; none, and nothing changes")]
    public void Sums()
    {
        var (_, _, club) = Without();
        Assert.Empty(FacilityEffects.All(club));
        Assert.Equal(1, FacilityEffects.DemandFactor(club));
        Assert.Equal(1, FacilityEffects.CommercialFactor(club));
        Assert.Equal(1, FacilityEffects.MediaFactor(club));
        Assert.Equal(1, FacilityEffects.RunningCostFactor(club));
        Assert.Equal(0, FacilityEffects.MatchdaySpending(club, 1_000_000));
        Assert.Equal(0, FacilityEffects.MonthlyUpkeep(club));

        Set(club, "catering", 10);
        Set(club, "toilets", 4);
        double demand = Amount("catering", 10, "attendance.demand") + Amount("toilets", 4, "attendance.demand");
        Assert.Equal(demand, FacilityEffects.Of(club, "attendance.demand"), 9);
        Assert.Equal(1 + demand, FacilityEffects.DemandFactor(club), 9);
        Assert.Equal((long)Math.Round(1_000_000 * FacilityEffects.MatchdayShare * Amount("catering", 10, "commercial.matchday")), FacilityEffects.MatchdaySpending(club, 1_000_000));
        Assert.Equal((StadiumFacilities.UpkeepPerYear(club) + TrainingGround.Upkeep(club) + Clubhouse.Core.Estate.EstateBuildings.UpkeepPerYear(club)) / 12, FacilityEffects.MonthlyUpkeep(club));
    }

    [Fact(DisplayName = "2b The supporters' bar and public address lift the atmosphere; the home dressing room lifts the home edge")]
    public void Atmosphere_and_home_edge()
    {
        var (_, _, club) = Without();
        double atmosphere = Stadium.Atmosphere(club), edge = Stadium.HomeEdge(club), crowds = Stadium.AttendanceFactor(club);
        Set(club, "home-dressing-room", 10);
        Assert.Equal(atmosphere, Stadium.Atmosphere(club), 9);
        Assert.Equal(edge + Amount("home-dressing-room", 10, "home.edge"), Stadium.HomeEdge(club), 9);

        Set(club, "pa-scoreboard", 5);
        double added = Amount("pa-scoreboard", 5, "attendance.atmosphere");
        Assert.Equal(Math.Min(1, atmosphere + added), Stadium.Atmosphere(club), 9);
        Assert.True(Stadium.AttendanceFactor(club) > crowds);
    }

    [Fact(DisplayName = "2b A home crowd spends in the ground as well as at the gate; it is posted after each home match")]
    public void Matchday_spending()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        Set(club, "catering", 6);
        var comp = w.Competition(club.Competition);
        var take = Economics.Gate(club, comp, 1.0);
        Assert.True(take.Spending > 0);
        Assert.Equal(FacilityEffects.MatchdaySpending(club, take.Receipts), take.Spending);

        var home = w.Fixtures.Where(f => f.Home == club.Id && !f.Played).OrderBy(f => f.Date).First();
        sim.AdvanceTo(home.Date);
        var spend = Assert.Single(w.Finance, t => t.OpKey == $"spend:{home.Id}");
        Assert.Equal(FinanceCategory.MatchdaySpending, spend.Category);
        Assert.True(spend.Amount > 0);
        Assert.Single(w.Finance, t => t.OpKey == $"gate:{home.Id}");
    }

    [Fact(DisplayName = "2b Hospitality and the conference centre add commercial income, broadcast facilities TV money, and solar panels save running costs")]
    public void Income_and_costs()
    {
        var (w, _, club) = Without();
        var comp = w.Competition(club.Competition);
        long commercial = Economics.SeasonCommercial(club, comp), central = Economics.SeasonCentral(club, comp);
        Assert.Equal(comp.Economics.CentralIncomePerSeason, central);
        long running = Economics.MonthlyRunningCosts(club, comp);

        Set(club, "vip-lounge", 5);
        Set(club, "conference", 5);
        double factor = 1 + FacilityEffects.HospitalityShare * Amount("vip-lounge", 5, "commercial.hospitality")
                          + FacilityEffects.OtherDaysShare * Amount("conference", 5, "commercial.nonmatchday");
        Assert.Equal(factor, FacilityEffects.CommercialFactor(club), 9);
        Assert.True(Economics.SeasonCommercial(club, comp) > commercial);

        Set(club, "broadcast", 5);
        Assert.True(Economics.SeasonCentral(club, comp) > central);

        Set(club, "vip-lounge", 0);
        Set(club, "conference", 0);
        Set(club, "broadcast", 0);
        Set(club, "solar", 10);
        Assert.Equal(1 + Amount("solar", 10, "costs.operating"), FacilityEffects.RunningCostFactor(club), 9);
        Assert.True(Economics.MonthlyRunningCosts(club, comp) < running);
    }

    [Fact(DisplayName = "2b Facility upkeep is paid on the first of each month, as its own line in the accounts")]
    public void Monthly_upkeep()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        long upkeep = FacilityEffects.MonthlyUpkeep(club);
        Assert.True(upkeep > 0);
        var first = new DateOnly(w.Date.Year, w.Date.Month, 1).AddMonths(1);
        sim.AdvanceTo(first);
        var txn = Assert.Single(w.Finance, t => t.Club == club.Id && t.OpKey == $"facilities:{first.Year}-{first.Month:00}");
        Assert.Equal(FinanceCategory.FacilityUpkeep, txn.Category);
        Assert.Equal(-upkeep, txn.Amount);
        Assert.Equal("Facility upkeep", FinancesViewModel.CategoryName(FinanceCategory.FacilityUpkeep));
        Assert.Equal("Match-day spending", FinancesViewModel.CategoryName(FinanceCategory.MatchdaySpending));
    }

    [Fact(DisplayName = "2b A season's worth of the facilities: what they add and save, less upkeep; a ground without any is worth nothing")]
    public void Season_worth()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        var comp = w.Competition(club.Competition);
        int count = club.Facilities.Count;
        var worth = FacilityEffects.Season(club, comp);
        Assert.True(worth.Income > 0);
        Assert.True(worth.Savings > 0);
        Assert.Equal(FacilityEffects.UpkeepPerYear(club), worth.Upkeep);
        Assert.Equal(worth.Income + worth.Savings - worth.Upkeep, worth.Net);
        Assert.Equal(count, club.Facilities.Count);   // the club's own facilities are untouched

        club.Facilities.Clear();
        club.TrainingGround = null;
        Assert.Equal(default, FacilityEffects.Season(club, comp));
    }

    [Fact(DisplayName = "2b The Facilities page shows what the facilities do and what they are worth; effects for later say so")]
    public async Task Page()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var page = shell.Facilities;
        page.SelectedSubTab = 0;
        page.Refresh(shell.World);

        Assert.Contains(page.Tiles, t => t.Caption == "Worth a season");
        Assert.Contains(page.Effects, e => e.Label == "Crowds" && e.Value.EndsWith("more people want tickets", StringComparison.Ordinal));
        Assert.All(page.Effects, e => Assert.Contains(Catalogue.Channels, c => c.Name == e.Label && FacilityEffects.Live.Contains(c.Key)));
        Assert.StartsWith("Also built up for later updates: ", page.Later);
        Assert.Contains("Pitch quality", page.Later);

        page.Groups[0].Rows.Single(r => r.Key == "groundskeeping").Pick!.Execute(null);
        Assert.Contains("Pitch quality", page.NextGives);
        Assert.Contains("(later)", page.NextGives);
    }
}
