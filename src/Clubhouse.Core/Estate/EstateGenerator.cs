using Clubhouse.Core.Domain;
using Clubhouse.Core.Random;

namespace Clubhouse.Core.Estate;

/// <summary>
/// Makes a club's estate map from the world's seed, the club and its setting. The same inputs always give the same map,
/// so the map is never saved. <see cref="Version"/> must change, with a migration that moves plot ids, if the map a
/// seed gives ever changes, because saves refer to plots by id.
/// </summary>
/// <remarks>
/// The ground (10×8 squares) sits in the middle with a road round it. Streets run in a grid, closer together in a city
/// than in the country; some places have a railway along one side or a river down one side. The land between is cut
/// into plots of 2 to 4 squares a side, each with one use, more built-up near the ground and in bigger places. Some
/// plots are for sale: open land and industrial units most often, houses and shops less, parks, woodland and water never.
/// </remarks>
public static class EstateGenerator
{
    public const int Version = 1;
    static readonly LandUse[] Kinds = [LandUse.Open, LandUse.Woodland, LandUse.Houses, LandUse.Shops, LandUse.Industry, LandUse.Park];
    public const int GroundW = 10, GroundH = 8;

    /// <summary>The setting a club's ground is in, from its division (and the seed): bigger clubs are in cities.</summary>
    public static Setting SettingFor(ulong seed, ClubId club, int tier)
    {
        var rng = Rng.For(seed, "estate-setting", club.Value);
        ReadOnlySpan<double> weights = tier switch
        {
            1 => [0.6, 0.4, 0.0, 0.0],
            2 => [0.25, 0.5, 0.25, 0.0],
            _ => [0.0, 0.4, 0.3, 0.3],
        };
        return (Setting)rng.PickWeighted(weights);
    }

    public static EstateMap Generate(ulong seed, ClubId club, Setting setting)
    {
        const int N = EstateMap.Size;
        var rng = Rng.For(seed, "estate", club.Value, Version);
        var use = new LandUse[N * N];
        var parcel = new int[N * N];
        Array.Fill(parcel, -1);
        Array.Fill(use, (LandUse)255);   // not yet decided

        int gx = (N - GroundW) / 2, gy = (N - GroundH) / 2;
        for (int y = gy; y < gy + GroundH; y++)
            for (int x = gx; x < gx + GroundW; x++) use[y * N + x] = LandUse.Ground;
        // the ring road
        for (int x = gx - 1; x <= gx + GroundW; x++) { use[(gy - 1) * N + x] = LandUse.Road; use[(gy + GroundH) * N + x] = LandUse.Road; }
        for (int y = gy - 1; y <= gy + GroundH; y++) { use[y * N + gx - 1] = LandUse.Road; use[y * N + gx + GroundW] = LandUse.Road; }

        bool Free(int x, int y) => EstateMap.InBounds(x, y) && use[y * N + x] == (LandUse)255;

        // a river down one side, a square or two wide and wandering, in some places
        if (rng.Chance(setting == Setting.Rural ? 0.5 : 0.3))
        {
            bool west = rng.Chance(0.5);
            int x = west ? rng.Next(2, 10) : rng.Next(40, 48);
            int width = rng.Next(1, 3);
            for (int y = 0; y < N; y++)
            {
                for (int k = 0; k < width; k++)
                    if (Free(x + k, y)) use[y * N + x + k] = LandUse.Water;
                if (rng.Chance(0.3)) x = Math.Clamp(x + (rng.Chance(0.5) ? 1 : -1), west ? 1 : 38, west ? 11 : 47);
            }
        }

        // streets in a grid, the arterials full length; they cross the river on bridges
        int spacing = setting switch { Setting.City => 6, Setting.Town => 7, Setting.NewTown => 9, _ => 13 };
        int ox = rng.Next(1, spacing), oy = rng.Next(1, spacing);
        for (int x = ox; x < N; x += spacing)
            if (x < gx - 2 || x > gx + GroundW + 1)
                for (int y = 0; y < N; y++)
                    if (use[y * N + x] is (LandUse)255 or LandUse.Water) use[y * N + x] = LandUse.Road;
        for (int y = oy; y < N; y += spacing)
            if (y < gy - 2 || y > gy + GroundH + 1)
                for (int x = 0; x < N; x++)
                    if (use[y * N + x] is (LandUse)255 or LandUse.Water) use[y * N + x] = LandUse.Road;
        // roads from the ring to the edges, so the ground is always reached
        int mx = gx + GroundW / 2, my = gy + GroundH / 2;
        for (int y = 0; y < gy - 1; y++) if (Free(mx, y) || use[y * N + mx] == LandUse.Water) use[y * N + mx] = LandUse.Road;
        for (int y = gy + GroundH + 1; y < N; y++) if (Free(mx, y) || use[y * N + mx] == LandUse.Water) use[y * N + mx] = LandUse.Road;
        for (int x = 0; x < gx - 1; x++) if (Free(x, my) || use[my * N + x] == LandUse.Water) use[my * N + x] = LandUse.Road;
        for (int x = gx + GroundW + 1; x < N; x++) if (Free(x, my) || use[my * N + x] == LandUse.Water) use[my * N + x] = LandUse.Road;

        // a railway along one edge, in bigger places; roads cross it at level crossings
        if (rng.Chance(setting switch { Setting.City => 0.8, Setting.Town => 0.55, Setting.NewTown => 0.4, _ => 0.2 }))
        {
            int at = rng.Next(1, 4);
            bool horizontal = rng.Chance(0.5), far = rng.Chance(0.5);
            int line = far ? N - 1 - at : at;
            for (int i = 0; i < N; i++)
            {
                int x = horizontal ? i : line, y = horizontal ? line : i;
                if (use[y * N + x] != LandUse.Road) use[y * N + x] = LandUse.Rail;
            }
        }

        // the plots, and what each is
        var parcels = new List<Parcel>();
        double built = setting switch { Setting.City => 1.0, Setting.Town => 0.75, Setting.NewTown => 0.5, _ => 0.2 };
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                if (!Free(x, y)) continue;
                int wantW = rng.Next(2, 5), wantH = rng.Next(2, 5);
                int w = 1;
                while (w < wantW && Free(x + w, y)) w++;
                int h = 1;
                while (h < wantH && Enumerable.Range(x, w).All(xx => Free(xx, y + h))) h++;
                int id = parcels.Count;
                int dist = Math.Max(Math.Max(0, Math.Max(gx - (x + w - 1), x - (gx + GroundW - 1))), Math.Max(0, Math.Max(gy - (y + h - 1), y - (gy + GroundH - 1))));
                double near = Math.Max(0, 1 - dist / 25.0);   // 1 next to the ground, 0 at the far edge
                var kind = Kinds[rng.PickWeighted(
                [
                    (1 - built) * 3 + 0.4,                       // open
                    setting == Setting.City ? 0.05 : (1 - built) * 1.2 + 0.1, // woodland
                    built * 3.5 + near,                          // houses
                    built * (0.6 + 1.6 * near),                  // shops
                    built * 1.3 * (1 - near) + 0.15,             // industry
                    0.35,                                        // park
                ])];
                bool isProtected = kind == LandUse.Park || kind == LandUse.Woodland && rng.Chance(0.5);
                double sale = kind switch { LandUse.Open => 0.45, LandUse.Industry => 0.4, LandUse.Shops => 0.15, LandUse.Houses => 0.1, LandUse.Woodland => 0.1, _ => 0.0 };
                bool forSale = !isProtected && rng.Chance(sale);
                double reserve = 0.85 + 0.15 * rng.NextDouble();
                parcels.Add(new Parcel(id, kind, x, y, w, h, forSale, isProtected, Math.Round(reserve, 3)));
                for (int yy = y; yy < y + h; yy++)
                    for (int xx = x; xx < x + w; xx++)
                    {
                        use[yy * N + xx] = kind;
                        parcel[yy * N + xx] = id;
                    }
            }

        var tiles = new Tile[N * N];
        for (int i = 0; i < tiles.Length; i++) tiles[i] = new Tile(use[i], parcel[i]);
        return new EstateMap(setting, tiles, parcels, (gx, gy, GroundW, GroundH));
    }
}
