namespace Clubhouse.Core.Domain;

public enum TransferKind : byte { Permanent, Free, Loan, LoanReturn }

/// <summary>A completed move. Transfer history is never edited.</summary>
public sealed record Transfer(int Id, DateOnly Date, int SeasonYear, PersonId Player, ClubId? From, ClubId To, long Fee, TransferKind Kind);

/// <summary>
/// A season-long loan. The player's contract stays with the parent club; the player plays for the borrower,
/// which pays <see cref="WageShare"/> of the wage. The parent pays the rest.
/// </summary>
public sealed class Loan
{
    public required int Id { get; init; }
    public required PersonId Player { get; init; }
    public required ClubId Parent { get; init; }
    public required ClubId Borrower { get; init; }
    public required DateOnly Start { get; init; }
    public required DateOnly End { get; init; }
    public required double WageShare { get; init; }
    public bool Active = true;
}

public enum ProjectStatus : byte { InProgress, Complete, Rejected }

/// <summary>
/// What a stadium project does: more seats, a second tier, a roof, filling an empty corner, a fitting (floodlights, a
/// screen, the exterior), or the next level of a facility.
/// </summary>
public enum StadiumWork : byte { Expand, Tier, Roof, Corner, Floodlights, Screen, Exterior, Facility, Building, TrainingGround }

/// <summary>What changed in a part of the ground (more kinds come with the estate, renaming and relocation).</summary>
public enum InfraChangeKind : byte { Expanded, SecondTier, Roof, CornerFilled, Floodlights, Screen, Exterior }

/// <summary>
/// One dated change to a club's ground, kept for its history: the ground as it was at any past date is today's ground
/// with later changes undone (see <c>Stadium.AsOf</c>).
/// </summary>
public sealed record InfraChange(DateOnly Date, ClubId Club, StandSide Stand, InfraChangeKind Kind, int SeatsBefore, int SeatsAfter);

/// <summary>A stadium project: paid at the start, part of the stand closed while it runs, finished on the end date.</summary>
public sealed class FacilityProject
{
    public required int Id { get; init; }
    public required ClubId Club { get; init; }
    public required StandSide Stand { get; init; }
    public StadiumWork Work { get; init; }
    /// <summary>The kind of seating the work adds (a catalogue key).</summary>
    public string Section { get; init; } = "seated";
    /// <summary>For facility work: the facility (a catalogue key) and the level it is being built to.</summary>
    public string? Facility { get; init; }
    public int FacilityLevel { get; init; }
    public required long Cost { get; init; }
    public required int AddedSeats { get; init; }
    public required int ClosedSeats { get; init; }
    public required DateOnly Start { get; init; }
    public required DateOnly End { get; init; }
    public ProjectStatus Status = ProjectStatus.InProgress;
}
