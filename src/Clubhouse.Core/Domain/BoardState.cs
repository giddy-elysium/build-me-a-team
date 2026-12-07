namespace Clubhouse.Core.Domain;

public enum Importance : byte { Desirable, Important, Critical }

public enum ObjectiveKind : byte
{
    /// <summary>Finish the league at position Target or higher.</summary>
    FinishAtOrAbove,
    /// <summary>Keep the weekly wage bill within the wage budget.</summary>
    WagesWithinBudget,
}

public enum ObjectiveStatus : byte { OnTrack, AtRisk, Failed, Achieved }

public sealed record Objective(ObjectiveKind Kind, int Target, Importance Importance, string Text)
{
    public ObjectiveStatus Status { get; set; } = ObjectiveStatus.OnTrack;
}

/// <summary>
/// A club's board: personality, the season's objectives and its confidence in the manager.
/// Confidence is kept as three visible components (results, finances, objectives) so feedback can be specific.
/// </summary>
public sealed class BoardState
{
    // Personality, 1..20.
    public byte Ambition = 10, Patience = 10, Prudence = 10, Wealth = 10;

    public List<Objective> Objectives = [];
    /// <summary>Pre-season squad-strength rank inside the division (0 = strongest).</summary>
    public int SquadRank;
    public double ExpectedPpg = 1.4;

    public double Confidence = 60, Results = 60, Finances = 70, ObjectivesScore = 60;

    /// <summary>League points of the manager's most recent matches, oldest first (max 10).</summary>
    public List<byte> RecentPoints = [];
    public int MatchesInCharge;
    /// <summary>Remaining matches of an ultimatum; null when no ultimatum is active.</summary>
    public int? UltimatumMatchesLeft;
    public bool WarningSent;

    /// <summary>Weekly wage bill when the current manager was appointed (inherited overspend is not held against them).</summary>
    public long WageBillAtAppointment;
    public bool WageWarningSent;
    public int WageBreachMonths;
}
