using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Core.Clubs;

/// <summary>
/// How a modifier channel's sum turns into an effect on the game, for the channels that change players (training,
/// medical, youth): staffed or not, put through a curve so ten of a thing don't give ten times one, and measured against
/// a reference club, so the game as a whole plays as it did before facilities and only the gap between clubs matters.
/// </summary>
/// <remarks>
/// The curve is <c>cap × (1 − e^(−sum / cap))</c>, keeping the sign. The reference is a ground in the second division
/// with the facilities it starts with, fully staffed: a club with more than that gets more than before, a club with less
/// gets less.
/// </remarks>
public static class ChannelCurve
{
    /// <summary>A channel that changes players: its key, the most its curve can give, and the department that runs it.</summary>
    public sealed record Spec(string Channel, double Cap, StaffRole Staff, string Department);

    /// <summary>The share of their effect facilities give when the department that runs them has nobody in charge.</summary>
    public const double Unstaffed = 0.4;

    /// <summary>The division whose starting facilities are the reference.</summary>
    public const int ReferenceTier = 2;

    /// <summary>The curve: a sum of effects to the effect it has, keeping the sign.</summary>
    public static double Curve(double sum, double cap) => Math.Sign(sum) * cap * (1 - Math.Exp(-Math.Abs(sum) / cap));

    /// <summary>The sum a ground starts with in a division, from the catalogue.</summary>
    public static double StartSum(string channel, int tier)
        => Catalogue.Current.Facilities.Sum(f => f.StartLevel(tier) is > 0 and var l
            ? f.Level(Math.Min(l, f.MaxLevel)).Gives.Where(e => e.Channel == channel).Sum(e => e.Amount) : 0);

    /// <summary>The most the catalogue can give a channel: every facility at its top level and one of every building.</summary>
    public static double TopSum(string channel)
        => Catalogue.Current.Facilities.Sum(f => f.Level(f.MaxLevel).Gives.Where(e => e.Channel == channel).Sum(e => e.Amount))
           + Catalogue.Current.Buildings.Sum(b => b.Gives.Where(e => e.Channel == channel).Sum(e => e.Amount));

    /// <summary>Whether the department that runs a channel's facilities has someone in charge.</summary>
    public static bool Staffed(World world, ClubId club, Spec spec) => world.Club(club).StaffIn(spec.Staff) is not null;

    /// <summary>The channel's effect for a club, after staffing, <paramref name="share"/> (how much of it is usable) and the curve.</summary>
    public static double Value(World world, ClubId club, Spec spec, double share = 1)
    {
        double sum = FacilityEffects.Of(world.Club(club), spec.Channel) * (Staffed(world, club, spec) ? 1 : Unstaffed) * share;
        return Curve(sum, spec.Cap);
    }

    /// <summary>The reference club's effect on the channel.</summary>
    public static double Reference(Spec spec) => Curve(StartSum(spec.Channel, ReferenceTier), spec.Cap);

    /// <summary>The club's effect less the reference club's: above zero means more than before, below less.</summary>
    public static double Gain(World world, ClubId club, Spec spec, double share = 1) => Value(world, club, spec, share) - Reference(spec);

    /// <summary>How far along the channel a club is, 0..1: its effect as a share of the most the catalogue can give.</summary>
    public static double Share(World world, ClubId club, Spec spec, double share = 1)
    {
        double top = Math.Abs(Curve(TopSum(spec.Channel), spec.Cap));
        return top <= 0 ? 0 : Math.Clamp(Math.Abs(Value(world, club, spec, share)) / top, 0, 1);
    }
}
