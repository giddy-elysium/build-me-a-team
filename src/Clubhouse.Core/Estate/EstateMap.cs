using System.Runtime.CompilerServices;
using Clubhouse.Core.Domain;

namespace Clubhouse.Core.Estate;

/// <summary>What a square of the estate is used for.</summary>
public enum LandUse : byte { Open, Woodland, Water, Houses, Shops, Industry, Park, Road, Rail, Ground }

/// <summary>The kind of place a club's ground is in: it sets how built-up the land round it is.</summary>
public enum Setting : byte { City, Town, NewTown, Rural }

/// <summary>
/// A plot of land: a rectangle of squares with one use, bought and sold whole. Roads, rail, water and the ground itself
/// are not plots.
/// </summary>
/// <param name="ForSale">On the market when the map is made.</param>
/// <param name="Protected">Parks and some woodland: it can be bought but never built on.</param>
/// <param name="Reserve">The least share of its value the seller takes, 0.85..1.</param>
public sealed record Parcel(int Id, LandUse Use, int X, int Y, int W, int H, bool ForSale, bool Protected, double Reserve)
{
    public int Area => W * H;
    public bool Contains(int x, int y) => x >= X && x < X + W && y >= Y && y < Y + H;
}

/// <summary>One square of the map: its use and the plot it belongs to (-1 for roads, rail, water and the ground).</summary>
public readonly record struct Tile(LandUse Use, int Parcel);

/// <summary>
/// The 50×50 squares round a club's ground, generated from the world's seed and the club whenever it is needed and never
/// saved: only what changes (land bought, buildings) is. The ground sits in the middle, ringed by a road.
/// </summary>
public sealed class EstateMap
{
    public const int Size = 50;

    readonly Tile[] _tiles;

    internal EstateMap(Setting setting, Tile[] tiles, IReadOnlyList<Parcel> parcels, (int X, int Y, int W, int H) ground)
    {
        Setting = setting;
        _tiles = tiles;
        Parcels = parcels;
        Ground = ground;
    }

    public Setting Setting { get; }
    public IReadOnlyList<Parcel> Parcels { get; }
    /// <summary>The squares the stadium stands on.</summary>
    public (int X, int Y, int W, int H) Ground { get; }

    /// <summary>Whether a railway runs across the map.</summary>
    public bool HasRail => Array.Exists(_tiles, t => t.Use == LandUse.Rail);

    public static bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Size && y < Size;

    public Tile this[int x, int y] => _tiles[y * Size + x];

    /// <summary>The plot a square belongs to, or null.</summary>
    public Parcel? ParcelAt(int x, int y) => InBounds(x, y) && this[x, y].Parcel is >= 0 and var id ? Parcels[id] : null;

    /// <summary>Whether a square has a road next to it (or is one).</summary>
    public bool NearRoad(int x, int y)
    {
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if ((dx == 0 || dy == 0) && InBounds(x + dx, y + dy) && this[x + dx, y + dy].Use == LandUse.Road) return true;
        return false;
    }

    /// <summary>Whether any square of a plot has a road next to it.</summary>
    public bool HasRoad(Parcel p)
    {
        for (int y = p.Y; y < p.Y + p.H; y++)
            for (int x = p.X; x < p.X + p.W; x++)
                if (NearRoad(x, y)) return true;
        return false;
    }

    /// <summary>Squares from a plot's nearest square to the edge of the ground.</summary>
    public int DistanceToGround(Parcel p)
    {
        var (gx, gy, gw, gh) = Ground;
        int dx = Math.Max(0, Math.Max(gx - (p.X + p.W - 1), p.X - (gx + gw - 1)));
        int dy = Math.Max(0, Math.Max(gy - (p.Y + p.H - 1), p.Y - (gy + gh - 1)));
        return Math.Max(dx, dy);
    }

    static readonly ConditionalWeakTable<World, Dictionary<int, EstateMap>> Cache = new();

    /// <summary>A club's estate map, made once per world and kept while the world is.</summary>
    public static EstateMap Of(World world, Club club)
    {
        var maps = Cache.GetOrCreateValue(world);
        lock (maps)
        {
            if (!maps.TryGetValue(club.Id.Value, out var map))
                maps[club.Id.Value] = map = EstateGenerator.Generate(world.Seed, club.Id, club.Setting);
            return map;
        }
    }

    /// <summary>What a land use is called.</summary>
    public static string Name(LandUse use) => use switch
    {
        LandUse.Open => "Open land",
        LandUse.Woodland => "Woodland",
        LandUse.Water => "Water",
        LandUse.Houses => "Houses",
        LandUse.Shops => "Shops",
        LandUse.Industry => "Industrial units",
        LandUse.Park => "Park",
        LandUse.Road => "Road",
        LandUse.Rail => "Railway",
        _ => "The ground",
    };

    /// <summary>What a setting is called.</summary>
    public static string Name(Setting setting) => setting switch
    {
        Setting.City => "City",
        Setting.Town => "Town",
        Setting.NewTown => "New town",
        _ => "Rural",
    };
}
