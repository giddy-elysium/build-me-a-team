using Clubhouse.Core.Domain;
using Clubhouse.Core.Match;

namespace Clubhouse.Core.Competition;

public enum TieBreaker : byte { Points, GoalDifference, GoalsFor, HeadToHeadPoints, HeadToHeadGoalDifference, AwayGoals, Lots }

public enum DetailLevel : byte { Full, Light, Dormant }

/// <summary>Configurable competition rules (data, not code).</summary>
public sealed record CompetitionRules
{
    public int Size { get; init; } = 24;
    public int Legs { get; init; } = 2;
    public int PointsWin { get; init; } = 3;
    public int PointsDraw { get; init; } = 1;
    public int PointsLoss { get; init; } = 0;
    public IReadOnlyList<TieBreaker> TieBreakers { get; init; } =
        [TieBreaker.Points, TieBreaker.GoalDifference, TieBreaker.GoalsFor, TieBreaker.HeadToHeadPoints,
         TieBreaker.HeadToHeadGoalDifference, TieBreaker.AwayGoals, TieBreaker.Lots];
    public int YellowBanThreshold { get; init; } = 5;
    public int RedCardBan { get; init; } = 1;
    public int ViolentConductBan { get; init; } = 3;
    public int MaxSubstitutions { get; init; } = 5;
    public int SeasonStartMonth { get; init; } = 8;
    public int SeasonStartDay { get; init; } = 8;
    public int SeasonEndMonth { get; init; } = 5;
    public int SeasonEndDay { get; init; } = 9;

    public int Rounds => (Size - 1) * Legs;
}

/// <summary>Per-division economics; promotion/relegation changes these for a club.</summary>
public sealed record DivisionEconomics(
    long CentralIncomePerSeason, long MeritPerPlace, int BaseDemand, long TicketPrice, long CommercialPerRepPoint,
    double WageToRevenueRatio, int ReputationFloor);

public sealed class LeagueCompetition
{
    public required CompetitionId Id { get; init; }
    public required string Name { get; init; }
    public required int Tier { get; init; }
    public required CompetitionRules Rules { get; init; }
    public required DivisionEconomics Economics { get; init; }
    public DetailLevel Detail = DetailLevel.Full;
    /// <summary>The division's current playing level: average best-XI ability of its clubs, measured each pre-season (0 = not yet measured).</summary>
    public double Level;
    /// <summary>Clubs in this division for the current/next season, ordered by ClubId.</summary>
    public List<ClubId> Clubs = [];
}

/// <summary>Movement between two adjacent tiers.</summary>
public sealed record MovementRule(CompetitionId Upper, CompetitionId Lower, int Relegated, int Promoted);

public sealed class Fixture
{
    public required FixtureId Id { get; init; }
    public required CompetitionId Competition { get; init; }
    public required int SeasonYear { get; init; }
    public required int Round { get; init; }
    public required DateOnly Date { get; init; }
    public required ClubId Home { get; init; }
    public required ClubId Away { get; init; }
    public bool Played;
    public int HomeGoals, AwayGoals, Attendance;
    /// <summary>Full event stream for the current season (archived to cold storage later).</summary>
    public MatchResult? Result;
}
