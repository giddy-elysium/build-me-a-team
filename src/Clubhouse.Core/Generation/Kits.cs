using Clubhouse.Core.Domain;
using Clubhouse.Core.Random;

namespace Clubhouse.Core.Generation;

/// <summary>
/// Club kit colours. Each club's kit comes from its own random stream (seed, club id), so adding kits did not change
/// anything else the generator makes, and a save written before kits existed gets the same kit back when loaded.
/// </summary>
public static class Kits
{
    /// <summary>Shirt colours, as football kits use them.</summary>
    static readonly uint[] Shirts =
    [
        0xC8102E, // red
        0x1D428A, // royal blue
        0x6CABDD, // sky blue
        0x7A263A, // claret
        0x00843D, // green
        0xFDB913, // amber
        0x101820, // black
        0xF5F5F0, // white
        0x0B1F41, // navy
        0xF36C21, // tangerine
        0x512D6D, // purple
        0x8B1E2D, // maroon
    ];

    /// <summary>Trim colours: white, black, navy, amber, sky blue, claret, red.</summary>
    static readonly uint[] Trims = [0xFFFFFF, 0x101820, 0x0B1F41, 0xFDB913, 0x6CABDD, 0x7A263A, 0xC8102E];

    /// <summary>The kit for a club in a world made from this seed. The trim always stands out from the shirt.</summary>
    public static (uint Primary, uint Secondary) For(ulong seed, ClubId club)
    {
        var rng = Rng.For(seed, "kit", club.Value);
        uint shirt = rng.Pick(Shirts);
        var trims = Trims.Where(t => Contrast(t, shirt) >= 2.2).ToArray();
        return (shirt, trims.Length == 0 ? 0xFFFFFF : trims[rng.Next(0, trims.Length)]);
    }

    /// <summary>Give every club in the world its kit.</summary>
    public static void Assign(World world)
    {
        foreach (var c in world.Clubs) (c.KitPrimary, c.KitSecondary) = For(world.Seed, c.Id);
    }

    /// <summary>WCAG relative luminance of a 0xRRGGBB colour (0 black to 1 white).</summary>
    public static double Luminance(uint rgb)
    {
        static double Channel(uint c)
        {
            double s = c / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel((rgb >> 16) & 0xFF) + 0.7152 * Channel((rgb >> 8) & 0xFF) + 0.0722 * Channel(rgb & 0xFF);
    }

    /// <summary>WCAG contrast ratio between two colours (1 to 21).</summary>
    public static double Contrast(uint a, uint b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>White or dark ink (0xRRGGBB), whichever reads better on this colour.</summary>
    public static uint InkOn(uint background, uint dark = 0x15201A)
        => Contrast(0xFFFFFF, background) >= Contrast(dark, background) ? 0xFFFFFFu : dark;
}
