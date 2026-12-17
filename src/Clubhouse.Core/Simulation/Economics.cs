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

    /// <summary>
    /// Weekly wage a player of this ability expects at a club in this tier. Ability is priced against the division's
    /// current level (<paramref name="level"/>; the tier's typical level when 0), so a player who is average for the
    /// division earns the division's typical wage however abilities drift over the years.
    /// </summary>
    public static long MarketWage(double ability, int tier, double level = 0)
    {
        double w = TierWageBase(tier) * Math.Pow(Math.Max(1, ability) / (level > 0 ? level : TierLevel(tier)), 3);
        return Math.Max(250, (long)Math.Round(w / 50) * 50);
    }

    /// <summary>Market wage for a player at this club, priced against its division's current level.</summary>
    public static long MarketWage(World world, double ability, ClubId club)
    {
        var comp = world.Competition(world.Club(club).Competition);
        return MarketWage(ability, comp.Tier, comp.Level);
    }

    /// <summary>Average best-XI ability across a division's clubs.</summary>
    public static double DivisionLevel(World world, LeagueCompetition comp)
        => comp.Clubs.Select(c => world.Squad(c).Select(p => p.Ability).OrderByDescending(a => a).Take(11).DefaultIfEmpty(0).Average()).Average();

    /// <summary>Pre-season: measure every division's level (used to price wages).</summary>
    public static void UpdateDivisionLevels(World world)
    {
        foreach (var comp in world.Competitions) comp.Level = DivisionLevel(world, comp);
    }

    public static int Attendance(Club club, LeagueCompetition comp, double noise) => Gate(club, comp, noise).Attendance;

    /// <summary>
    /// A home gate: the crowd, what it paid for its tickets, how many of them were in premium seats and boxes, and what
    /// they spent in the ground on top (food, drink, programmes), which follows the facilities.
    /// </summary>
    public readonly record struct GateTake(int Attendance, long Receipts, int Corporate, long Spending = 0);

    /// <summary>The share of a crowd's demand that is corporate: buyers of premium seats and boxes.</summary>
    public const double CorporateShare = 0.05;

    /// <summary>
    /// Fill the ground for a home match. Demand follows reputation and the ground's atmosphere. A small corporate share
    /// of it fills premium seats and boxes first; the rest fills the other seating. Each kind of seat pays its own price
    /// (terraces less, boxes far more), so boxes earn only while there are buyers for them. Closed seats sell nothing.
    /// </summary>
    public static GateTake Gate(Club club, LeagueCompetition comp, double noise)
    {
        var e = comp.Economics;
        double repFactor = Math.Pow(Math.Max(200, club.Reputation) / (double)(e.ReputationFloor + 1000), 0.8);
        double demand = Math.Max(0, (int)(e.BaseDemand * repFactor * noise * Clubs.Stadium.AttendanceFactor(club)));
        var cat = Infrastructure.Catalogue.Current;
        // The league's ground rules: a cut safety certificate holds fewer; a shared ground pays rent out of the gate.
        double licensed = Clubs.GroundRules.CapacityShare(club);
        bool sharing = Clubs.GroundRules.SharingGround(club);
        double corpSeats = 0, genSeats = 0;
        foreach (var s in club.Stands)
        {
            int capacity = s.Capacity;
            if (capacity == 0) continue;
            double open = s.OpenCapacity / (double)capacity * licensed;
            foreach (var x in s.Sections)
                if (cat.Section(x.Kind).Market == "corporate") corpSeats += x.Seats * open; else genSeats += x.Seats * open;
        }
        int corp = (int)Math.Min(demand * CorporateShare, corpSeats);
        int gen = (int)Math.Min(demand - corp, genSeats);
        double corpFill = corpSeats == 0 ? 0 : corp / corpSeats, genFill = genSeats == 0 ? 0 : gen / genSeats;
        double receipts = 0;
        foreach (var s in club.Stands)
        {
            int capacity = s.Capacity;
            if (capacity == 0) continue;
            double open = s.OpenCapacity / (double)capacity * licensed;
            foreach (var x in s.Sections)
            {
                var kind = cat.Section(x.Kind);
                receipts += x.Seats * open * (kind.Market == "corporate" ? corpFill : genFill) * kind.PriceFactor;
            }
        }
        long tickets = (long)Math.Round(receipts * e.TicketPrice * (sharing ? 1 - Clubs.GroundRules.GroundShareRent : 1));
        return new GateTake(corp + gen, tickets, corp, sharing ? 0 : Clubs.FacilityEffects.MatchdaySpending(club, tickets));
    }

    public static long ProjectedSeasonRevenue(Club club, LeagueCompetition comp)
    {
        int homeGames = comp.Rules.Rounds / 2;
        var take = Gate(club, comp, 1.0);
        long gate = (take.Receipts + take.Spending) * homeGames;
        return gate + SeasonCentral(club, comp) + SeasonCommercial(club, comp);
    }

    /// <summary>A season's TV and central money: the division's share, and a little more for broadcast facilities.</summary>
    public static long SeasonCentral(Club club, LeagueCompetition comp)
        => (long)Math.Round(comp.Economics.CentralIncomePerSeason * Clubs.FacilityEffects.MediaFactor(club));

    /// <summary>A month's running costs: a share of the season's revenue, less what energy and efficiency facilities save.</summary>
    public static long MonthlyRunningCosts(Club club, LeagueCompetition comp)
    {
        double share = ProjectedSeasonRevenue(club, comp) * RunningCostShare / 12;
        return (long)(share * Clubs.FacilityEffects.RunningCostFactor(club));
    }

    /// <summary>A season's commercial income: by reputation, and a little more for the ground's fittings.</summary>
    public static long SeasonCommercial(Club club, LeagueCompetition comp)
        => (long)Math.Round(club.Reputation * comp.Economics.CommercialPerRepPoint * Clubs.Stadium.CommercialFactor(club));

    /// <summary>Board-set budgets for the coming season, based on the club's (new) division.</summary>
    public static void SetBudgets(World world, Club club, bool initial = false)
    {
        var comp = world.Competition(club.Competition);
        long revenue = ProjectedSeasonRevenue(club, comp);
        long weekly = (long)(revenue * comp.Economics.WageToRevenueRatio / 52);
        // Indebted clubs are held tighter, the more so the deeper the debt (10% to 30% off), so they run a surplus.
        if (club.Balance < 0) weekly = (long)(weekly * (1 - Math.Min(0.3, 0.1 + -club.Balance / (double)Math.Max(1, revenue) * 0.5)));

        if (initial)
        {
            long currentWages = WeeklyWageBill(world, club.Id);
            weekly = Math.Max(weekly, (long)(currentWages * 1.05));
            club.Balance = revenue / 5;
        }
        club.WageBudget = weekly;
        club.TransferBudget = Math.Max(0, club.Balance * 2 / 5);
    }

    /// <summary>Everything the wage budget covers: players, key staff and the manager.</summary>
    public static long WeeklyWageBill(World world, ClubId club) => PlayerWageBill(world, club) + StaffWageBill(world, club);

    /// <summary>Player wages this club pays: its own players in full, loanees at the borrower's share, loaned-out players at the rest.</summary>
    public static long PlayerWageBill(World world, ClubId club)
    {
        long total = 0;
        foreach (var p in world.Squad(club))
        {
            long wage = world.ActiveContract(p.Id)?.WeeklyWage ?? 0;
            total += p.LoanId is { } l ? (long)(wage * world.Loans[l].WageShare) : wage;
        }
        foreach (var loan in world.Loans)
            if (loan.Active && loan.Parent == club)
                total += (long)((world.ActiveContract(loan.Player)?.WeeklyWage ?? 0) * (1 - loan.WageShare));
        return total;
    }

    /// <summary>Key staff plus the permanent manager.</summary>
    public static long StaffWageBill(World world, ClubId clubId)
    {
        var club = world.Club(clubId);
        long total = 0;
        foreach (var s in club.StaffByRole)
            if (s is { } id) total += world.ActiveContract(id)?.WeeklyWage ?? 0;
        if (club.Manager is { } m) total += world.ActiveContract(m)?.WeeklyWage ?? 0;
        return total;
    }

    private static long StaffTierBase(int tier) => tier switch { 1 => 6_000, 2 => 1_500, 3 => 600, _ => 300 };

    /// <summary>Weekly wage a staff member of this quality (1..20) expects in this tier.</summary>
    public static long StaffMarketWage(double quality, int tier)
    {
        double w = StaffTierBase(tier) * Math.Pow(Math.Max(1, quality) / TierLevel(tier), 2);
        return Math.Max(200, (long)Math.Round(w / 50) * 50);
    }

    /// <summary>Weekly wage for a manager of this reputation in this tier.</summary>
    public static long ManagerWage(int reputation, int tier)
    {
        long b = tier switch { 1 => 25_000, 2 => 4_000, 3 => 1_200, _ => 600 };
        return Math.Max(300, (long)Math.Round(b * (0.5 + reputation / 8000.0) / 50) * 50);
    }

    /// <summary>Share of projected revenue spent on overheads (non-key staff, travel, utilities).</summary>
    public const double RunningCostShare = 0.18;
}
