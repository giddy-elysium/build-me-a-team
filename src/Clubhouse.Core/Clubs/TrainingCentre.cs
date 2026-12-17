using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Core.Clubs;

/// <summary>
/// The training centre: the training and medical facilities (and the stadium's own player facilities), and what they do
/// for the players. Better facilities make players develop faster, get injured less often and come back from injury
/// sooner; none of it is guaranteed, because each only shifts the odds the game already rolls.
/// </summary>
/// <remarks>
/// <para>Each effect is measured against a club with the facilities a second-division ground starts with (see
/// <see cref="ChannelCurve"/>), so a club with better facilities than that gains and one with worse loses a little.</para>
/// <para>Facilities need people: development needs a first-team coach and the medical facilities a head physio. Without
/// one, the facilities give <see cref="ChannelCurve.Unstaffed"/> of their effect.</para>
/// <para>The training pitches serve a number of players at once. With more in the squad than that, training is crowded
/// and development gains only that share of its facilities' effect.</para>
/// </remarks>
public static class TrainingCentre
{
    /// <summary>The training facilities' categories, as the Training centre page shows them.</summary>
    public static IReadOnlyList<(string Key, string Name)> Categories => Catalogue.TrainingCategories;

    public static readonly ChannelCurve.Spec Development = new("training.development", 1.0, StaffRole.FirstTeamCoach, "first-team coach");
    public static readonly ChannelCurve.Spec Injuries = new("training.injury", 0.6, StaffRole.HeadPhysio, "head physio");
    public static readonly ChannelCurve.Spec Recovery = new("medical.recovery", 0.6, StaffRole.HeadPhysio, "head physio");

    /// <summary>The facility whose levels set how many players can train at once.</summary>
    public const string Pitches = "training-pitches";

    /// <summary>Players who can train at once with no pitches of the club's own (a borrowed park pitch).</summary>
    public const int BorrowedPitch = 12;

    /// <summary>The fewest of the usual development, injuries or lay-offs the facilities can give: half.</summary>
    const double Least = 0.5;

    /// <summary>How many players the training pitches serve at once.</summary>
    public static int Capacity(Club club)
    {
        int level = StadiumFacilities.LevelOf(club, Pitches);
        return level > 0 && Catalogue.Current.Find(Pitches) is { } def ? def.Level(Math.Min(level, def.MaxLevel)).Capacity : BorrowedPitch;
    }

    /// <summary>Players who train: the club's squad.</summary>
    public static int Players(World world, ClubId club) => world.Squad(club).Count;

    /// <summary>How much of the training facilities' effect on development the squad can use: 1 unless it's crowded.</summary>
    public static double Room(World world, ClubId club)
    {
        int players = Players(world, club);
        return players <= 0 ? 1 : Math.Min(1, Capacity(world.Club(club)) / (double)players);
    }

    /// <summary>Player development times this (1 for the reference club).</summary>
    public static double DevelopmentFactor(World world, ClubId club)
        => Math.Max(Least, 1 + ChannelCurve.Gain(world, club, Development, Room(world, club)));

    /// <summary>The chance of injury in a match times this (1 for the reference club; lower is better).</summary>
    public static double InjuryRisk(World world, ClubId club)
        => Math.Max(Least, 1 + ChannelCurve.Gain(world, club, Injuries));

    /// <summary>Injury lay-offs times this (1 for the reference club; lower is better).</summary>
    public static double RecoveryFactor(World world, ClubId club)
        => Math.Max(Least, 1 - ChannelCurve.Gain(world, club, Recovery));

    /// <summary>
    /// The training centre's rating, 0..100: how far its development, injury and recovery effects are along the way to
    /// the most the catalogue can give.
    /// </summary>
    public static int Rating(World world, ClubId club)
        => (int)Math.Round(100 * (ChannelCurve.Share(world, club, Development, Room(world, club))
                                  + ChannelCurve.Share(world, club, Injuries) + ChannelCurve.Share(world, club, Recovery)) / 3);

    /// <summary>A number as a change from the usual: 1.06 is "+6%", 0.97 is "−3%".</summary>
    public static string Change(double factor)
        => ((factor - 1) * 100).ToString("+0;−0;0", System.Globalization.CultureInfo.InvariantCulture) + "%";
}
