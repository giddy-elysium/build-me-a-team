using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Core.Estate;

/// <summary>
/// What the club could do with a plot: which buildings fit on it, and how well a business would trade there. These
/// feed the estate map's suitability and commercial-potential overlays and the plot panel; nothing here is saved.
/// </summary>
public static class EstatePlanning
{
    /// <summary>How a building suits a plot.</summary>
    public enum Fit : byte
    {
        /// <summary>It can't go there: protected land, too small, no road where one is needed, too far from the ground, or in the way of a building.</summary>
        No,
        /// <summary>It would fit, but the plot isn't the club's and isn't for sale.</summary>
        NotForSale,
        /// <summary>It would fit once the club buys the plot, which is for sale.</summary>
        IfBought,
        /// <summary>It fits on the club's own land now.</summary>
        Now,
    }

    /// <summary>Where a building fits wholly on a plot (top-left square and turn), or null if nowhere.</summary>
    public static (int X, int Y, bool Turned)? Spot(World world, Club club, BuildingDef def, Parcel p)
    {
        foreach (bool turned in new[] { false, true })
        {
            var (w, h) = EstateBuildings.Size(def, turned);
            for (int y = p.Y; y + h <= p.Y + p.H; y++)
                for (int x = p.X; x + w <= p.X + p.W; x++)
                    if (EstateBuildings.CantPlace(world, club, def, x, y, turned, anyOwner: true) is null) return (x, y, turned);
        }
        return null;
    }

    /// <summary>How a building suits a plot: not at all, or it fits and the plot is the club's, for sale, or neither.</summary>
    public static Fit Suits(World world, Club club, BuildingDef def, Parcel p)
    {
        if (p.Protected || Spot(world, club, def, p) is null) return Fit.No;
        if (LandDeals.Owns(club, p.Id)) return Fit.Now;
        return LandDeals.CantBuy(world, club, p) is null ? Fit.IfBought : Fit.NotForSale;
    }

    /// <summary>The buildings that would fit on a plot (ignoring who owns it), upgrades left out.</summary>
    public static IEnumerable<BuildingDef> Fitting(World world, Club club, Parcel p)
        => p.Protected ? [] : Catalogue.Current.Buildings.Where(b => b.UpgradeOf is null && Spot(world, club, b, p) is not null);

    /// <summary>
    /// How well a business would trade on a plot, against the best on the map (0..1): demand for shops, food and
    /// drink there (a road, how near the ground, the club's car parks and a railway) and what is next door (shops
    /// and parks bring people; industry and railways put them off).
    /// </summary>
    public static IReadOnlyDictionary<int, double> CommercialPotential(World world, Club club, EstateMap map)
    {
        var market = EstateRevenue.Markets["retail"];
        var shop = Catalogue.Current.FindBuilding("club-shop") ?? Catalogue.Current.Buildings.First(b => b.Revenue is not null);
        int crowd = EstateRevenue.Crowd(world, club);
        var raw = new Dictionary<int, double>();
        foreach (var p in map.Parcels)
        {
            if (p.Protected) { raw[p.Id] = 0; continue; }
            var d = EstateRevenue.DemandAt(world, club, map, market, shop, p.X, p.Y, false, crowd);
            raw[p.Id] = d.Access * LandValue.NeighbourFactor(map, p) * (p.Use == LandUse.Shops ? 1.1 : 1.0);
        }
        double top = raw.Values.DefaultIfEmpty(1).Max();
        return raw.ToDictionary(kv => kv.Key, kv => top <= 0 ? 0 : kv.Value / top);
    }

    /// <summary>Potential in words: "High", "Fair" or "Low".</summary>
    public static string Rating(double potential) => potential >= 0.8 ? "High" : potential >= 0.6 ? "Fair" : "Low";
}
