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

/// <summary>What a stadium project does: more seats, a second tier, a roof, or filling an empty corner.</summary>
public enum StadiumWork : byte { Expand, Tier, Roof, Corner }

/// <summary>A stadium project: paid at the start, part of the stand closed while it runs, finished on the end date.</summary>
public sealed class FacilityProject
{
    public required int Id { get; init; }
    public required ClubId Club { get; init; }
    public required StandSide Stand { get; init; }
    public StadiumWork Work { get; init; }
    public required long Cost { get; init; }
    public required int AddedSeats { get; init; }
    public required int ClosedSeats { get; init; }
    public required DateOnly Start { get; init; }
    public required DateOnly End { get; init; }
    public ProjectStatus Status = ProjectStatus.InProgress;
}
