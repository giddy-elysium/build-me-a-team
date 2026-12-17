using Clubhouse.Core.Domain;
using Clubhouse.Core.Random;

namespace Clubhouse.Core.Estate;

/// <summary>
/// What land round a ground is worth, square by square: a base price for the division and the kind of place, times what
/// the land is used for, how close it is to the ground, whether it is on a road, what is next to it, and the land
/// market, which rises and falls over a cycle of about seven years.
/// </summary>
/// <remarks>
/// Houses and shops are dear, open land and woodland cheap, parks cheapest (nobody can build on them). Land next to the
/// ground is worth up to 60% more. A road adds 15% and no road takes 20% off. Shops and parks next door add, and
/// industry or a railway next door takes off, up to 8% each way.
/// </remarks>
public static class LandValue
{
    /// <summary>A square's base price by division (1 = top), before anything else.</summary>
    public static long BasePerSquare(int tier) => tier switch { 1 => 120_000, 2 => 50_000, 3 => 20_000, _ => 10_000 };

    public static double SettingFactor(Setting s) => s switch { Setting.City => 1.6, Setting.Town => 1.0, Setting.NewTown => 0.8, _ => 0.45 };

    public static double UseFactor(LandUse use) => use switch
    {
        LandUse.Houses => 1.4,
        LandUse.Shops => 1.6,
        LandUse.Industry => 0.9,
        LandUse.Open => 0.6,
        LandUse.Woodland => 0.4,
        LandUse.Park => 0.3,
        _ => 0,
    };

    /// <summary>
    /// The land market: 1 on average, between about 0.85 and 1.15 over a cycle of about seven seasons, starting at a
    /// different point in each world.
    /// </summary>
    public static double Market(World world)
    {
        double phase = Rng.For(world.Seed, "land-market").NextDouble() * Math.PI * 2;
        double years = (world.Date.DayNumber - new DateOnly(2026, 7, 1).DayNumber) / 365.25;
        return Math.Round(1 + 0.15 * Math.Sin(phase + years * Math.PI * 2 / 7), 4);
    }

    /// <summary>Whether the market is rising, steady or falling, in words.</summary>
    public static string Trend(World world)
    {
        double now = Market(world);
        double phase = Rng.For(world.Seed, "land-market").NextDouble() * Math.PI * 2;
        double years = (world.Date.DayNumber - new DateOnly(2026, 7, 1).DayNumber) / 365.25;
        double slope = Math.Cos(phase + years * Math.PI * 2 / 7);
        string where = now >= 1.07 ? "high" : now <= 0.93 ? "low" : "average";
        return slope > 0.3 ? $"Rising, {where}" : slope < -0.3 ? $"Falling, {where}" : $"Steady, {where}";
    }

    /// <summary>What next door does to a plot's value: shops and parks add, industry and railways take off.</summary>
    public static double NeighbourFactor(EstateMap map, Parcel p)
    {
        int good = 0, bad = 0, all = 0;
        void Look(int x, int y)
        {
            if (!EstateMap.InBounds(x, y) || p.Contains(x, y)) return;
            all++;
            switch (map[x, y].Use)
            {
                case LandUse.Shops or LandUse.Park or LandUse.Water: good++; break;
                case LandUse.Industry or LandUse.Rail: bad++; break;
            }
        }
        for (int x = p.X - 1; x <= p.X + p.W; x++) { Look(x, p.Y - 1); Look(x, p.Y + p.H); }
        for (int y = p.Y; y < p.Y + p.H; y++) { Look(p.X - 1, y); Look(p.X + p.W, y); }
        return all == 0 ? 1 : 1 + 0.08 * (good - bad) / (double)all;
    }

    /// <summary>How much more land next to the ground is worth: 1.6 next to it, 1 from 20 squares away.</summary>
    public static double NearFactor(int squaresFromGround) => 1 + 0.6 * Math.Max(0, 1 - squaresFromGround / 20.0);

    /// <summary>A plot's value per square today.</summary>
    public static double PerSquare(World world, Club club, EstateMap map, Parcel p)
        => BasePerSquare(world.Tier(club.Id)) * SettingFactor(map.Setting) * UseFactor(p.Use) * NearFactor(map.DistanceToGround(p))
           * (map.HasRoad(p) ? 1.15 : 0.8) * NeighbourFactor(map, p) * Market(world);

    /// <summary>A plot's value today, to the nearest £1,000.</summary>
    public static long Of(World world, Club club, EstateMap map, Parcel p)
        => (long)Math.Round(PerSquare(world, club, map, p) * p.Area / 1000) * 1000;

    /// <summary>What the seller asks: a tenth above the value.</summary>
    public static long Asking(World world, Club club, EstateMap map, Parcel p) => (long)Math.Round(Of(world, club, map, p) * 1.1 / 1000) * 1000;

    /// <summary>The least the seller takes: the plot's reserve share of the asking price.</summary>
    public static long Least(World world, Club club, EstateMap map, Parcel p) => (long)Math.Ceiling(Asking(world, club, map, p) * p.Reserve / 1000) * 1000;
}
