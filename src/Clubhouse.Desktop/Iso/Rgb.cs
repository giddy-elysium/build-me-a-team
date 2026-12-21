using Avalonia.Media;

namespace Clubhouse.Desktop.Iso;

/// <summary>A colour as three doubles, so shading and mixing don't round until the colour is used.</summary>
internal readonly record struct Rgb(double R, double G, double B)
{
    public static Rgb Of(uint c) => new((c >> 16) & 255, (c >> 8) & 255, c & 255);
    public static Rgb Hex(string s) { var c = Color.Parse(s); return new(c.R, c.G, c.B); }
    public Rgb Mix(Rgb o, double t) => new(R + (o.R - R) * t, G + (o.G - G) * t, B + (o.B - B) * t);
    /// <summary>Below 1 darker, above 1 towards white.</summary>
    public Rgb Shade(double f) => f <= 1 ? Mix(new(0, 0, 0), 1 - f) : Mix(new(255, 255, 255), Math.Min(1, f - 1));
    public Rgb Saturate(double k) { double g = (R + G + B) / 3; return new(Clamp(g + (R - g) * k), Clamp(g + (G - g) * k), Clamp(g + (B - g) * k)); }
    static double Clamp(double v) => Math.Clamp(v, 0, 255);
    public Color C(double a = 1) => Color.FromArgb((byte)Math.Round(Math.Clamp(a, 0, 1) * 255), (byte)Math.Round(Clamp(R)), (byte)Math.Round(Clamp(G)), (byte)Math.Round(Clamp(B)));
    public uint Key => ((uint)Clamp(R) << 16) | ((uint)Clamp(G) << 8) | (uint)Clamp(B);
    /// <summary>How light the colour looks, 0..255.</summary>
    public double Lum => 0.3 * R + 0.59 * G + 0.11 * B;
}

/// <summary>A point in the world: x and y on the ground, z up.</summary>
internal readonly record struct V3(double X, double Y, double Z);
