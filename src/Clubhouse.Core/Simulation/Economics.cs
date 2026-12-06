using Clubhouse.Core.Competition;
using Clubhouse.Core.Domain;

namespace Clubhouse.Core.Simulation;

/// <summary>Division economics and club budgets. Promotion/relegation change a club's numbers through these.</summary>
public static class Economics
{
    public static DivisionEconomics ForTier(int tier) => tier switch
    {
        1 => new(CentralIncomePerSeason: 60_000_000, MeritPerPlace: 1_200_000, BaseDemand: 32_000, TicketPrice: 45,
                 CommercialPerRepPoint: 4_000, WageToRevenueRatio: 0.70, ReputationFloor: 6_000),
        2 => new(8_000_000, 150_000, 15_000, 28, 800, 0.75, 3_500),
        3 => new(2_000_000, 40_000, 6_000, 20, 250, 0.80, 1_500),
        _ => new(500_000, 10_000, 2_500, 12, 80, 0.85, 500),
    };

    /// <summary>Typical first-team ability (1..20) of a club in this tier.</summary>
    public static double TierLevel(int tier) => tier switch { 1 => 13.0, 2 => 10.5, 3 => 8.5, _ => 7.0 };

    private static long TierWageBase(int tier) => tier switch { 1 => 50_000, 2 => 9_000, 3 => 2_200, _ => 600 };

    /// <summary>Weekly wage a player of this ability expects at a club in this tier.</summary>
    public static long MarketWage(double ability, int tier)
    {
        double w = TierWageBase(tier) * Math.Pow(Math.Max(1, ability) / TierLevel(tier), 3);
        return Math.Max(250, (long)Math.Round(w / 50) * 50);
    }

    public static int Attendance(Club club, LeagueCompetition comp, double noise)
    {
        var e = comp.Economics;
        double repFactor = Math.Pow(Math.Max(200, club.Reputation) / (double)(e.ReputationFloor + 1000), 0.8);
        int demand = (int)(e.BaseDemand * repFactor * noise);
        return Math.Clamp(demand, 0, club.TotalOpenCapacity);
    }

    public static long ProjectedSeasonRevenue(Club club, LeagueCompetition comp)
    {
        var e = comp.Economics;
        int homeGames = comp.Rules.Rounds / 2;
        long gate = (long)Attendance(club, comp, 1.0) * e.TicketPrice * homeGames;
        return gate + e.CentralIncomePerSeason + SeasonCommercial(club, comp);
    }

    public static long SeasonCommercial(Club club, LeagueCompetition comp) => (long)club.Reputation * comp.Economics.CommercialPerRepPoint;

    /// <summary>Board-set budgets for the coming season, based on the club's (new) division.</summary>
    public static void SetBudgets(World world, Club club, bool initial = false)
    {
        var comp = world.Competition(club.Competition);
        long revenue = ProjectedSeasonRevenue(club, comp);
        long weekly = (long)(revenue * comp.Economics.WageToRevenueRatio / 52);
        if (club.Balance < 0) weekly = (long)(weekly * 0.9); // indebted clubs are held tighter

        if (initial)
        {
            long currentWages = world.Squad(club.Id).Sum(p => world.ActiveContract(p.Id)?.WeeklyWage ?? 0);
            weekly = Math.Max(weekly, (long)(currentWages * 1.05));
            club.Balance = revenue / 5;
        }
        club.WageBudget = weekly;
        club.TransferBudget = Math.Max(0, club.Balance * 2 / 5);
    }

    public static long WeeklyWageBill(World world, ClubId club)
        => world.Squad(club).Sum(p => world.ActiveContract(p.Id)?.WeeklyWage ?? 0);
}
