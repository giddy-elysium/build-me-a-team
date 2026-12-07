namespace Clubhouse.Core.Domain;

/// <summary>Key staff roles. Each club has at most one person per role; an empty role is a vacancy.</summary>
public enum StaffRole : byte { AssistantManager, FirstTeamCoach, ChiefScout, HeadPhysio, HeadOfYouth }

public sealed class Staff
{
    public static readonly StaffRole[] Roles = Enum.GetValues<StaffRole>();

    public required PersonId Id { get; init; }
    public required string FirstName { get; init; }
    public required string LastName { get; init; }
    public required DateOnly BirthDate { get; init; }
    public required StaffRole Role { get; init; }

    // Attributes 1..20.
    public byte Coaching, Tactical, Judging, Medical, Youth;

    public ClubId? Club;
    public DateOnly? UnemployedSince;
    public bool Retired;

    public string Name => $"{FirstName} {LastName}";

    /// <summary>How good this person is at their own role (1..20).</summary>
    public double Quality => Role switch
    {
        StaffRole.AssistantManager => Tactical * 0.6 + Coaching * 0.4,
        StaffRole.FirstTeamCoach => Coaching * 0.8 + Tactical * 0.2,
        StaffRole.ChiefScout => Judging,
        StaffRole.HeadPhysio => Medical,
        _ => Youth * 0.7 + Coaching * 0.3,
    };

    public static string RoleName(StaffRole role) => role switch
    {
        StaffRole.AssistantManager => "Assistant Manager",
        StaffRole.FirstTeamCoach => "First-Team Coach",
        StaffRole.ChiefScout => "Chief Scout",
        StaffRole.HeadPhysio => "Head Physio",
        _ => "Head of Youth Development",
    };
}
