namespace Clubhouse.Core.Random;

/// <summary>
/// Deterministic PRNG (xoshiro256**). The simulation must never use System.Random or the clock:
/// every random decision comes from a stream derived from the world seed plus a purpose and scope,
/// so results do not depend on evaluation order or threading.
/// </summary>
public sealed class Rng
{
    private ulong _s0, _s1, _s2, _s3;

    public Rng(ulong seed)
    {
        ulong x = seed;
        _s0 = SplitMix(ref x); _s1 = SplitMix(ref x); _s2 = SplitMix(ref x); _s3 = SplitMix(ref x);
    }

    /// <summary>Derive an independent stream for (seed, purpose, a, b).</summary>
    public static Rng For(ulong worldSeed, string purpose, long a = 0, long b = 0)
        => new(Mix(worldSeed, StableHash.Of(purpose), (ulong)a, (ulong)b));

    public static ulong Mix(ulong a, ulong b, ulong c, ulong d)
    {
        ulong h = a ^ 0x9E3779B97F4A7C15UL;
        h = Avalanche(h ^ b); h = Avalanche(h ^ c); h = Avalanche(h ^ d);
        return h;
    }

    public ulong NextULong()
    {
        ulong result = RotL(_s1 * 5, 7) * 9;
        ulong t = _s1 << 17;
        _s2 ^= _s0; _s3 ^= _s1; _s1 ^= _s2; _s0 ^= _s3; _s2 ^= t; _s3 = RotL(_s3, 45);
        return result;
    }

    /// <summary>Uniform double in [0,1).</summary>
    public double NextDouble() => (NextULong() >> 11) * (1.0 / (1UL << 53));

    /// <summary>Uniform int in [min, maxExclusive).</summary>
    public int Next(int min, int maxExclusive)
    {
        if (maxExclusive <= min) return min;
        ulong range = (ulong)(maxExclusive - min);
        return min + (int)(NextULong() % range);
    }

    public bool Chance(double p) => NextDouble() < p;

    /// <summary>Approximately normal (sum of uniforms), mean 0, sd 1.</summary>
    public double NextGaussian()
    {
        double s = 0;
        for (int i = 0; i < 6; i++) s += NextDouble();
        return (s - 3.0) * 1.41421356;
    }

    public T Pick<T>(IReadOnlyList<T> items) => items[Next(0, items.Count)];

    /// <summary>Weighted index; weights must be non-negative with a positive sum.</summary>
    public int PickWeighted(ReadOnlySpan<double> weights)
    {
        double total = 0;
        foreach (var w in weights) total += w;
        double r = NextDouble() * total;
        for (int i = 0; i < weights.Length; i++)
        {
            r -= weights[i];
            if (r < 0) return i;
        }
        return weights.Length - 1;
    }

    public void Shuffle<T>(IList<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Next(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private static ulong RotL(ulong x, int k) => (x << k) | (x >> (64 - k));

    private static ulong SplitMix(ref ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        return Avalanche(x);
    }

    private static ulong Avalanche(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}

/// <summary>Stable (process-independent) hashing. string.GetHashCode is randomised per process, so never use it.</summary>
public static class StableHash
{
    public static ulong Of(string s)
    {
        ulong h = 14695981039346656037UL;
        foreach (char c in s) { h ^= c; h *= 1099511628211UL; }
        return h;
    }
}

/// <summary>Incremental FNV-1a 64 hasher for canonical world hashes.</summary>
public sealed class WorldHasher
{
    private ulong _h = 14695981039346656037UL;

    public void Add(long v)
    {
        for (int i = 0; i < 8; i++) { _h ^= (byte)(v >> (i * 8)); _h *= 1099511628211UL; }
    }

    public void Add(double v) => Add(BitConverter.DoubleToInt64Bits(v));
    public void Add(bool v) => Add(v ? 1L : 0L);
    public void Add(string? s)
    {
        if (s is null) { Add(-1L); return; }
        Add(s.Length);
        foreach (char c in s) { _h ^= c; _h *= 1099511628211UL; }
    }

    public ulong Value => _h;
}
