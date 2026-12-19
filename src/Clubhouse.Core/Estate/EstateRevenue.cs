using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Core.Estate;

/// <summary>
/// What the club's businesses on its land earn and cost (Infrastructure 6a). A building that trades (a shop, a hotel,
/// offices, a car park) takes, in a year:
/// <code>income = capacity × occupancy × price × the commercial factor</code>
/// and pays running costs that grow with trade, its staff, and its upkeep. So a building can run at a loss.
/// </summary>
/// <remarks>
/// <para><b>Occupancy</b> is how full it is, at most 95%. It follows demand: the club's reputation and its crowds (each
/// counting more or less, by market), the kind of place it is in, and access (a road next to it, how near the ground it
/// is, the club's own car parks and a railway). Each market starts from its own base occupancy at a reference club: a
/// reputation of 4,000 and crowds of 10,000 in a town.</para>
/// <para><b>Saturation:</b> buildings in the same market share the same customers. The first in a town gets the full
/// demand; each one after gets less, 1 / (1 + saturation × the number before it), so the tenth shop in a town does far
/// less trade than the first.</para>
/// <para><b>The commercial factor</b> is the price level: dearer in higher divisions and in cities, cheaper in the
/// lower divisions and the country.</para>
/// <para>Nothing here is saved: it is worked out from the buildings, the club and its map each month.</para>
/// </remarks>
public static class EstateRevenue
{
    /// <summary>
    /// A market: who a building sells to, how full it is at the reference club, how much reputation and crowds count,
    /// how each kind of place suits it, how much being next to the ground helps, and how fast it saturates.
    /// </summary>
    public sealed record Market(string Key, string Name, double BaseOccupancy, double Reputation, double Crowds,
                                double City, double Town, double NewTown, double Rural, double NearGround, double Saturation)
    {
        public double SettingFactor(Setting s) => s switch { Setting.City => City, Setting.Town => Town, Setting.NewTown => NewTown, _ => Rural };
    }

    /// <summary>The markets a building can trade in, by key.</summary>
    public static readonly IReadOnlyDictionary<string, Market> Markets = new Dictionary<string, Market>
    {
        ["retail"] = new("retail", "Club merchandise", 0.55, 0.5, 0.5, 1.15, 1.0, 0.95, 0.75, 0.15, 0.35),
        ["hotel"] = new("hotel", "Hotel rooms", 0.6, 0.6, 0.3, 1.2, 1.0, 0.85, 0.6, 0.1, 0.35),
        ["offices"] = new("offices", "Office lettings", 0.75, 0.2, 0.0, 1.3, 1.0, 0.9, 0.5, 0.0, 0.3),
        ["parking"] = new("parking", "Parking", 0.5, 0.0, 1.0, 1.2, 1.0, 0.9, 0.8, 0.3, 0.4),
        ["leisure"] = new("leisure", "Food and drink", 0.55, 0.3, 0.6, 1.15, 1.0, 0.9, 0.7, 0.2, 0.4),
        ["events"] = new("events", "Conferences and events", 0.5, 0.7, 0.2, 1.25, 1.0, 0.85, 0.6, 0.0, 0.45),
        ["visitors"] = new("visitors", "Visitors and tours", 0.5, 1.0, 0.3, 1.1, 1.0, 0.9, 0.8, 0.1, 0.5),
        ["lettings"] = new("lettings", "Homes to let", 0.85, 0.0, 0.0, 1.25, 1.0, 0.95, 0.7, 0.0, 0.2),
        ["charging"] = new("charging", "Car charging", 0.4, 0.0, 0.5, 1.2, 1.0, 1.0, 0.7, 0.1, 0.4),
    };

    /// <summary>The most a building is ever full.</summary>
    public const double MaxOccupancy = 0.95;
    /// <summary>The reputation at which reputation neither helps nor hurts demand.</summary>
    public const double ReferenceReputation = 4_000;
    /// <summary>The crowd at which crowds neither help nor hurt demand.</summary>
    public const double ReferenceCrowd = 10_000;

    /// <summary>The price level of a division: what the club can charge, against the second division.</summary>
    public static double PriceLevel(int tier) => tier switch { 1 => 1.5, 2 => 1.0, 3 => 0.75, _ => 0.6 };

    /// <summary>What the kind of place does to prices.</summary>
    public static double SettingPrice(Setting s) => s switch { Setting.City => 1.2, Setting.Town => 1.0, Setting.NewTown => 0.9, _ => 0.75 };

    /// <summary>The commercial factor: the price level of the division and the place.</summary>
    public static double CommercialFactor(int tier, Setting s) => PriceLevel(tier) * SettingPrice(s);

    /// <summary>What one of a building's staff costs a year, by division.</summary>
    public static long StaffWage(int tier) => tier switch { 1 => 30_000, 2 => 26_000, 3 => 23_000, _ => 21_000 };

    /// <summary>Demand for one building, factor by factor; occupancy is the market's base times all of them, then saturation.</summary>
    public readonly record struct Demand(double Reputation, double Crowds, double Setting, double Access)
    {
        public double Total => Reputation * Crowds * Setting * Access;
    }

    /// <summary>
    /// One building's trade over a year at today's demand: how full it is and why, what it takes, and what it costs.
    /// </summary>
    /// <param name="Rank">How many buildings in the same market were there before it (0: the first).</param>
    public sealed record Trading(BuildingDef Def, BuildingRevenue Revenue, Market Market, Demand Demand, int Rank, double Saturation,
                                 double Occupancy, double CommercialFactor, long Income, long Operating, long Staff, long Upkeep)
    {
        /// <summary>Running costs and staff: what the building costs to trade, before upkeep.</summary>
        public long Costs => Operating + Staff;
        public long Net => Income - Operating - Staff - Upkeep;
        public bool AtALoss => Net < 0;
    }

    /// <summary>How much less trade a building gets for the buildings in its market before it.</summary>
    public static double SaturationFactor(Market m, int before) => 1 / (1 + m.Saturation * Math.Max(0, before));

    /// <summary>The crowd the club draws on a normal match day with its ground as it is.</summary>
    public static int Crowd(World world, Club club)
        => Simulation.Economics.Gate(club, world.Competition(club.Competition), 1.0).Attendance;

    /// <summary>Demand for a building of a market at a place on the club's land.</summary>
    public static Demand DemandAt(World world, Club club, EstateMap map, Market m, BuildingDef def, int x, int y, bool turned, int crowd)
    {
        double rep = Math.Pow(Math.Max(100, club.Reputation) / ReferenceReputation, m.Reputation);
        double crowds = Math.Pow(Math.Max(500, crowd) / ReferenceCrowd, m.Crowds);
        var (w, h) = EstateBuildings.Size(def, turned);
        bool road = false;
        for (int yy = y; yy < y + h && !road; yy++)
            for (int xx = x; xx < x + w && !road; xx++)
                road = EstateMap.InBounds(xx, yy) && map.NearRoad(xx, yy);
        var (gx, gy, gw, gh) = map.Ground;
        int dx = Math.Max(0, Math.Max(gx - (x + w - 1), x - (gx + gw - 1))), dy = Math.Max(0, Math.Max(gy - (y + h - 1), y - (gy + gh - 1)));
        double near = 1 + m.NearGround * Math.Max(0, 1 - Math.Max(dx, dy) / 10.0);
        int parks = m.Key == "parking" ? 0 : club.Buildings.Count(b => Catalogue.Current.FindBuilding(b.Key)?.Revenue?.Market == "parking");
        double access = (road ? 1.0 : 0.8) * near * (1 + Math.Min(0.12, 0.04 * parks)) * (map.HasRail ? 1.05 : 1.0);
        return new Demand(rep, crowds, m.SettingFactor(map.Setting), access);
    }

    /// <summary>A building's trade at a place, given how many in its market come before it.</summary>
    static Trading? Trade(World world, Club club, EstateMap map, BuildingDef def, int x, int y, bool turned, int before, double condition, int crowd)
    {
        if (def.Revenue is not { } r || !Markets.TryGetValue(r.Market, out var m)) return null;
        int tier = world.Tier(club.Id);
        var demand = DemandAt(world, club, map, m, def, x, y, turned, crowd);
        double saturation = SaturationFactor(m, before);
        double occupancy = Math.Clamp(m.BaseOccupancy * demand.Total * saturation, 0, MaxOccupancy) * FacilityMaintenance.EffectShare(condition);
        double factor = CommercialFactor(tier, map.Setting);
        long income = (long)Math.Round(r.Capacity * occupancy * r.Price * factor);
        long operating = (long)Math.Round(income * r.Operating);
        long staff = r.Staff * StaffWage(tier);
        return new Trading(def, r, m, demand, before, saturation, occupancy, factor, income, operating, staff, def.Upkeep);
    }

    /// <summary>
    /// Every trading building the club has, with its trade over a year at today's demand, in the order they opened
    /// (which sets who comes first in each market).
    /// </summary>
    public static IReadOnlyList<(EstateBuilding Building, Trading Trade)> All(World world, Club club)
    {
        var list = new List<(EstateBuilding, Trading)>();
        if (!club.Buildings.Any(b => Catalogue.Current.FindBuilding(b.Key)?.Revenue is not null)) return list;
        var map = EstateMap.Of(world, club);
        int crowd = Crowd(world, club);
        var seen = new Dictionary<string, int>();
        foreach (var (b, _) in club.Buildings.Select((b, i) => (b, i)).OrderBy(t => t.b.Built).ThenBy(t => t.i))
        {
            if (Catalogue.Current.FindBuilding(b.Key) is not { Revenue: { } r } def) continue;
            int before = seen.GetValueOrDefault(r.Market);
            seen[r.Market] = before + 1;
            if (Trade(world, club, map, def, b.X, b.Y, b.Turned, before, b.Condition, crowd) is { } t) list.Add((b, t));
        }
        return list;
    }

    /// <summary>One of the club's buildings' trade over a year, or null if it doesn't trade.</summary>
    public static Trading? Of(World world, Club club, EstateBuilding building)
        => All(world, club).FirstOrDefault(t => ReferenceEquals(t.Building, building)).Trade;

    /// <summary>
    /// What a new building would trade at a place, after the club's buildings in its market (built or being built), or
    /// null if it doesn't trade.
    /// </summary>
    public static Trading? Estimate(World world, Club club, BuildingDef def, int x, int y, bool turned)
    {
        if (def.Revenue is not { } r) return null;
        int before = club.Buildings.Count(b => Catalogue.Current.FindBuilding(b.Key)?.Revenue?.Market == r.Market)
                     + EstateBuildings.Building(world, club.Id).Count(p => p.Def.Revenue?.Market == r.Market && p.Def.UpgradeOf is null);
        return Trade(world, club, EstateMap.Of(world, club), def, x, y, turned, before, 1, Crowd(world, club));
    }

    /// <summary>
    /// What one of the club's buildings would trade once upgraded to <paramref name="to"/>, keeping its place in its
    /// market, or null if the upgrade doesn't trade.
    /// </summary>
    public static Trading? Upgraded(World world, Club club, EstateBuilding building, BuildingDef to)
    {
        if (to.Revenue is not { } r) return null;
        var order = club.Buildings.Select((b, i) => (b, i)).OrderBy(t => t.b.Built).ThenBy(t => t.i).Select(t => t.b).ToList();
        int before = order.TakeWhile(b => !ReferenceEquals(b, building))
                          .Count(b => Catalogue.Current.FindBuilding(b.Key)?.Revenue?.Market == r.Market);
        return Trade(world, club, EstateMap.Of(world, club), to, building.X, building.Y, building.Turned, before, 1, Crowd(world, club));
    }

    /// <summary>A year's takings, running costs and staff of all the club's trading buildings (upkeep is posted with the facilities').</summary>
    public static (long Income, long Costs) Year(World world, Club club)
    {
        long income = 0, costs = 0;
        foreach (var (_, t) in All(world, club))
        {
            income += t.Income;
            costs += t.Costs;
        }
        return (income, costs);
    }

    /// <summary>The month's trade for every club: takings in, running costs and staff out.</summary>
    public static void Monthly(World world, string month)
    {
        foreach (var club in world.Clubs)
        {
            if (club.Buildings.Count == 0) continue;
            var (income, costs) = Year(world, club);
            if (income > 0) world.Post(club.Id, FinanceCategory.EstateIncome, income / 12, $"estate:{month}");
            if (costs > 0) world.Post(club.Id, FinanceCategory.EstateCosts, -(costs / 12), $"estate:{month}");
        }
    }
}
