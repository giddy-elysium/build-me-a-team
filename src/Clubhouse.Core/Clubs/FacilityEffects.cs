using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Core.Clubs;

/// <summary>
/// What a club's facilities do: the sum of each facility's current-level effects on each of the game's modifier
/// channels (<see cref="Catalogue.Channels"/>), and how those sums change crowds, atmosphere, home advantage, income and
/// running costs.
/// </summary>
/// <remarks>
/// A channel's amount is a share of its own stream, as the Facilities page shows it ("Hospitality +20" is 20% more
/// hospitality income). Most streams are part of a larger one the game already has, so each has a fixed share of it:
/// match-day spending is a quarter of what a home crowd pays, hospitality 30% and other days 20% of commercial income,
/// and the money that follows broadcast facilities a tenth of the TV money. Crowds, atmosphere, home advantage and
/// running costs apply as they are. A worn facility gives less (<see cref="FacilityMaintenance.EffectShare"/>). Training and medical effects work
/// through <see cref="TrainingCentre"/> and youth effects through <see cref="Academy"/>; pitch and community effects
/// are kept for the slices that bring those systems in.
/// </remarks>
public static class FacilityEffects
{
    /// <summary>Match-day spending (food, drink, programmes) as a share of a home crowd's ticket money.</summary>
    public const double MatchdayShare = 0.25;
    /// <summary>Hospitality's share of commercial income.</summary>
    public const double HospitalityShare = 0.30;
    /// <summary>Income on other days (events, conferences, the restaurant) as a share of commercial income.</summary>
    public const double OtherDaysShare = 0.20;
    /// <summary>Retail's share of commercial income.</summary>
    public const double RetailShare = 0.15;
    /// <summary>The part of the TV money that depends on broadcast facilities.</summary>
    public const double MediaShare = 0.10;

    /// <summary>The sum of the club's facilities' effects on one channel, at their current levels and condition.</summary>
    public static double Of(Club club, string channel)
    {
        var cat = Catalogue.Current;
        double sum = 0;
        foreach (var f in club.Facilities)
        {
            if (f.Level < 1 || cat.Find(f.Key) is not { } def) continue;
            foreach (var e in def.Level(Math.Min(f.Level, def.MaxLevel)).Gives)
                if (e.Channel == channel) sum += e.Amount * FacilityMaintenance.EffectShare(f.Condition);
        }
        foreach (var b in club.Buildings)
            if (cat.FindBuilding(b.Key) is { } def)
                foreach (var e in def.Gives)
                    if (e.Channel == channel) sum += e.Amount * FacilityMaintenance.EffectShare(b.Condition);
        return sum;
    }

    /// <summary>Every channel the club's facilities touch, with its sum.</summary>
    public static IReadOnlyDictionary<string, double> All(Club club)
    {
        var cat = Catalogue.Current;
        var sums = new Dictionary<string, double>();
        foreach (var f in club.Facilities)
        {
            if (f.Level < 1 || cat.Find(f.Key) is not { } def) continue;
            foreach (var e in def.Level(Math.Min(f.Level, def.MaxLevel)).Gives)
                sums[e.Channel] = sums.GetValueOrDefault(e.Channel) + e.Amount * FacilityMaintenance.EffectShare(f.Condition);
        }
        foreach (var b in club.Buildings)
            if (cat.FindBuilding(b.Key) is { } def)
                foreach (var e in def.Gives)
                    sums[e.Channel] = sums.GetValueOrDefault(e.Channel) + e.Amount * FacilityMaintenance.EffectShare(b.Condition);
        return sums;
    }

    /// <summary>More people come: demand times this.</summary>
    public static double DemandFactor(Club club) => 1 + Of(club, "attendance.demand");

    /// <summary>Added to the ground's atmosphere (0..1).</summary>
    public static double Atmosphere(Club club) => Of(club, "attendance.atmosphere");

    /// <summary>Added to the home side's edge in winning possession.</summary>
    public static double HomeEdge(Club club) => Of(club, "home.edge");

    /// <summary>Match-day spending from a home crowd that paid <paramref name="receipts"/> for its tickets.</summary>
    public static long MatchdaySpending(Club club, long receipts)
        => (long)Math.Round(receipts * MatchdayShare * Of(club, "commercial.matchday"));

    /// <summary>Commercial income times this: hospitality, other days and retail, each on its share.</summary>
    public static double CommercialFactor(Club club)
    {
        var all = All(club);
        return 1 + HospitalityShare * all.GetValueOrDefault("commercial.hospitality")
                 + OtherDaysShare * all.GetValueOrDefault("commercial.nonmatchday")
                 + RetailShare * all.GetValueOrDefault("commercial.retail");
    }

    /// <summary>TV money times this.</summary>
    public static double MediaFactor(Club club) => 1 + MediaShare * Of(club, "media.income");

    /// <summary>Running costs times this; savings never take off more than half.</summary>
    public static double RunningCostFactor(Club club) => Math.Max(0.5, 1 + Of(club, "costs.operating"));

    /// <summary>A month's upkeep of the facilities and the buildings on the club's land, in pounds.</summary>
    public static long MonthlyUpkeep(Club club) => UpkeepPerYear(club) / 12;

    /// <summary>The facilities', the estate buildings' and the training ground's upkeep a year, in pounds.</summary>
    public static long UpkeepPerYear(Club club)
        => StadiumFacilities.UpkeepPerYear(club) + Estate.EstateBuildings.UpkeepPerYear(club) + TrainingGround.Upkeep(club);

    /// <summary>The channels that change the game today; the rest wait for the systems they belong to.</summary>
    public static readonly IReadOnlySet<string> Live = new HashSet<string>
    {
        "attendance.demand", "attendance.atmosphere", "home.edge", "commercial.matchday", "commercial.hospitality",
        "commercial.nonmatchday", "commercial.retail", "media.income", "costs.operating",
        "training.development", "training.injury", "medical.recovery",
        "youth.intake.quality", "youth.intake.reach", "youth.retention",
    };

    /// <summary>What the facilities are worth over a season: the revenue they add, the running costs they save, and their upkeep.</summary>
    public readonly record struct SeasonWorth(long Income, long Savings, long Upkeep)
    {
        public long Net => Income + Savings - Upkeep;
    }

    /// <summary>
    /// A season with the club's facilities against the same ground and reputation without any: the revenue they add
    /// (bigger crowds, spending, hospitality, TV), the running costs they save, and what they cost to keep up.
    /// </summary>
    public static SeasonWorth Season(Club club, Competition.LeagueCompetition comp)
    {
        var bare = Stadium.CopyGround(club);
        bare.Reputation = club.Reputation;
        bare.Facilities.Clear();
        bare.Buildings.Clear();
        long revenue = Simulation.Economics.ProjectedSeasonRevenue(club, comp);
        long income = revenue - Simulation.Economics.ProjectedSeasonRevenue(bare, comp);
        long savings = (long)Math.Round(revenue * Simulation.Economics.RunningCostShare * (1 - RunningCostFactor(club)));
        return new SeasonWorth(income, savings, UpkeepPerYear(club));
    }
}
