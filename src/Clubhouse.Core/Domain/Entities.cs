namespace Clubhouse.Core.Domain;

// Typed, stable IDs. Never reused within a world (expensive-to-reverse decision; see wiki).
public readonly record struct ClubId(int Value) { public override string ToString() => $"club-{Value}"; }
public readonly record struct PersonId(int Value) { public override string ToString() => $"person-{Value}"; }
public readonly record struct CompetitionId(int Value) { public override string ToString() => $"comp-{Value}"; }
public readonly record struct FixtureId(int Value) { public override string ToString() => $"fixture-{Value}"; }
public readonly record struct ContractId(int Value) { public override string ToString() => $"contract-{Value}"; }

public enum Position : byte { GK, DF, MF, FW }

public enum PersonKind : byte { Player, Manager, Staff }

public sealed class Player
{
    public required PersonId Id { get; init; }
    public required string FirstName { get; init; }
    public required string LastName { get; init; }
    public required DateOnly BirthDate { get; init; }
    public required Position Position { get; init; }

    // Attributes 1..20 stored compactly (scale assumption).
    public byte Finishing, Passing, Tackling, Pace, Stamina, Positioning, Goalkeeping, Aggression;

    /// <summary>Potential ability ceiling on the 1..20 scale.</summary>
    public double Potential;

    public double Fitness = 100;      // 0..100, match sharpness/energy
    public double Morale = 60;        // 0..100
    public DateOnly? InjuredUntil;
    public int BanMatches;
    public int SeasonYellows;
    public bool Retired;
    public ClubId? Club;              // denormalised from active contract for fast lookup
    public DateOnly? FreeAgentSince;
    /// <summary>Active loan (index into World.Loans) while the player is playing for a borrowing club.</summary>
    public int? LoanId;
    /// <summary>Transfer-listed by the club: available, and cheaper.</summary>
    public bool Listed;

    // Season stats (reset at rollover; history archived to season records)
    public int Apps, Goals;

    public string Name => $"{FirstName[0]}. {LastName}";
    public string FullName => $"{FirstName} {LastName}";

    public int Age(DateOnly on)
    {
        int age = on.Year - BirthDate.Year;
        if (on < BirthDate.AddYears(age)) age--;
        return age;
    }

    /// <summary>Current ability (1..20) as a position-weighted blend of attributes.</summary>
    public double Ability => Position switch
    {
        Position.GK => Goalkeeping * 0.7 + Positioning * 0.2 + Passing * 0.1,
        Position.DF => Tackling * 0.35 + Positioning * 0.3 + Pace * 0.15 + Passing * 0.1 + Stamina * 0.1,
        Position.MF => Passing * 0.35 + Tackling * 0.15 + Stamina * 0.2 + Positioning * 0.1 + Finishing * 0.1 + Pace * 0.1,
        _ => Finishing * 0.4 + Pace * 0.2 + Positioning * 0.25 + Passing * 0.1 + Stamina * 0.05,
    };

    public bool IsAvailable(DateOnly on) => !Retired && BanMatches == 0 && (InjuredUntil is null || InjuredUntil <= on);
}

public sealed class Manager
{
    public required PersonId Id { get; init; }
    public required string FirstName { get; init; }
    public required string LastName { get; init; }
    public required DateOnly BirthDate { get; init; }
    public int Reputation;            // 0..10000
    public ClubId? Club;
    public DateOnly? UnemployedSince;
    public bool Retired;
    /// <summary>True for the human player's manager. AI decisions never act for this person.</summary>
    public bool IsHuman;
    public string Name => $"{FirstName} {LastName}";

    public int Age(DateOnly on)
    {
        int age = on.Year - BirthDate.Year;
        if (on < BirthDate.AddYears(age)) age--;
        return age;
    }
}

public enum ContractStatus : byte { Active, Expired, Terminated }

public enum ContractKind : byte { Player, Staff, Manager }

public sealed class Contract
{
    public required ContractId Id { get; init; }
    public required PersonId Person { get; init; }
    public required ClubId Club { get; init; }
    public required DateOnly Start { get; init; }
    public ContractKind Kind { get; init; } = ContractKind.Player;
    public DateOnly End;
    public long WeeklyWage;
    public ContractStatus Status = ContractStatus.Active;
}

/// <summary>The four sides of the ground, then the four corners between them.</summary>
public enum StandSide : byte { North, East, South, West, NorthEast, SouthEast, SouthWest, NorthWest }
/// <summary>Empty is a corner with nothing built in it yet.</summary>
public enum StandStatus : byte { Open, UnderConstruction, Closed, Empty }

/// <summary>
/// A block of one kind of seating (a catalogue key: terrace, seated, premium, boxes...) on one tier of a stand.
/// </summary>
public sealed class StandSection
{
    public required string Kind { get; init; }
    public int Tier { get; init; } = 1;
    public int Seats;
}

/// <summary>
/// The ground's fittings: floodlights (0 none, 1 standard, 2 broadcast standard), video screens (one bit per side's
/// stand, North = bit 0), and the exterior (0 plain to 3 landmark).
/// </summary>
public sealed class GroundFeatures
{
    public int Floodlights;
    public int Screens;
    public int Exterior;
    public int ScreenCount => System.Numerics.BitOperations.PopCount((uint)Screens);
    public bool HasScreen(StandSide side) => (Screens & (1 << (int)side)) != 0;
}

/// <summary>
/// A stadium facility the club has (a catalogue key), at a level from 1 up. Facilities the club doesn't have aren't listed.
/// </summary>
public sealed class Facility
{
    public required string Key { get; init; }
    public int Level;
    /// <summary>0..1, new is 1.</summary>
    public double Condition = 0.9;
    /// <summary>When its current level was finished, if since the save began.</summary>
    public DateOnly? Built;
}

/// <summary>A campus facility's plot: the site, the plot's id in that site's layout, and the facility on it.</summary>
public sealed class CampusPlacement
{
    public required Clubs.CampusSite Site { get; init; }
    public required string Plot { get; init; }
    public required string Facility { get; init; }
}

/// <summary>A plot of the estate the club has bought: which, for how much, when.</summary>
public sealed class LandHolding
{
    public required int Parcel { get; init; }
    public long Price;
    public DateOnly Bought;
}

/// <summary>A building on the club's land: what, where (its top-left square), which way round, when built.</summary>
public sealed class EstateBuilding
{
    public required string Key { get; init; }
    public int X, Y;
    /// <summary>Turned a quarter, so its width and depth swap.</summary>
    public bool Turned;
    public DateOnly Built;
    public double Condition = 1;
}

/// <summary>A seller who turned down an offer and won't talk again until a date.</summary>
public sealed class LandTalk
{
    public required int Parcel { get; init; }
    public DateOnly Until;
}

/// <summary>A ground rule the club's ground doesn't meet: since when, by when it must, and whether the league now enforces it.</summary>
public sealed class GroundIssue
{
    /// <summary>The catalogue's ground rule key.</summary>
    public required string Rule { get; init; }
    public DateOnly Since;
    public DateOnly Deadline;
    /// <summary>Past the deadline with no work under way to fix it: the consequence applies.</summary>
    public bool Enforced;
}

public sealed class Stand
{
    public required StandSide Side { get; init; }
    /// <summary>The stand's seating, tier by tier; its capacity is their sum.</summary>
    public List<StandSection> Sections = [];
    public double Condition = 0.9;
    public StandStatus Status = StandStatus.Open;
    public int ClosedSeats;
    public bool Roof;
    public int Capacity => Sections.Sum(s => s.Seats);
    /// <summary>Levels of seating; a second tier adds many seats.</summary>
    public int Tiers => Sections.Count == 0 ? 1 : Sections.Max(s => s.Tier);
    /// <summary>Seats of one kind, on every tier.</summary>
    public int SeatsOf(string kind) => Sections.Where(s => s.Kind == kind).Sum(s => s.Seats);

    /// <summary>Add seats of a kind on a tier: to the section already there, or a new one.</summary>
    public void Add(string kind, int tier, int seats)
    {
        if (seats <= 0) return;
        if (Sections.FirstOrDefault(s => s.Kind == kind && s.Tier == tier) is { } s) s.Seats += seats;
        else Sections.Add(new StandSection { Kind = kind, Tier = tier, Seats = seats });
    }
    public bool IsCorner => Side >= StandSide.NorthEast;
    public bool IsBuilt => Status != StandStatus.Empty && !(IsCorner && Capacity == 0);
    public int OpenCapacity => Status is StandStatus.Closed or StandStatus.Empty ? 0 : Math.Max(0, Capacity - ClosedSeats);
    public string Name => Names.Stand(Side);
}

public static class Names
{
    /// <summary>"North Stand", "North-East corner".</summary>
    public static string Stand(StandSide side) => side switch
    {
        StandSide.NorthEast => "North-East corner",
        StandSide.SouthEast => "South-East corner",
        StandSide.SouthWest => "South-West corner",
        StandSide.NorthWest => "North-West corner",
        _ => $"{side} Stand",
    };
}

public enum Formation : byte { F442, F433, F4231, F352, F532 }
public enum Pressing : byte { Low, Medium, High }
public enum Tempo : byte { Slow, Normal, Fast }
public enum DefensiveLine : byte { Deep, Normal, High }

public sealed record Tactic(Formation Formation, Pressing Pressing, Tempo Tempo, DefensiveLine Line)
{
    public static readonly Tactic Default = new(Formation.F442, Pressing.Medium, Tempo.Normal, DefensiveLine.Normal);

    public (int Df, int Mf, int Fw) Shape => Formation switch
    {
        Formation.F442 => (4, 4, 2),
        Formation.F433 => (4, 3, 3),
        Formation.F4231 => (4, 5, 1),
        Formation.F352 => (3, 5, 2),
        _ => (5, 3, 2),
    };
}

public sealed class Club
{
    public required ClubId Id { get; init; }
    public required string Name { get; init; }
    public required string ShortName { get; init; }
    public CompetitionId Competition;
    public int Reputation;             // 0..10000
    public long Balance;
    public long WageBudget;            // weekly
    public long TransferBudget;
    public PersonId? Manager;
    /// <summary>Kit colours as 0xRRGGBB: the shirt, and the trim (shorts, sleeves, badge).</summary>
    public uint KitPrimary = 0xFFFFFF, KitSecondary = 0x15201A;
    public Tactic Tactic = Tactic.Default;
    public Stand[] Stands = [];
    public GroundFeatures Ground = new();
    /// <summary>The stadium's facilities above level 0, in catalogue order.</summary>
    public List<Facility> Facilities = [];
    /// <summary>How well the facilities are looked after: what upkeep costs and how fast they wear.</summary>
    public MaintenanceLevel Maintenance = MaintenanceLevel.Standard;
    /// <summary>The operations team repairs and refurbishes the facilities as they need it (clubs the computer runs always do).</summary>
    public bool MaintenanceDelegated = true;
    /// <summary>The kind of place the ground is in, which sets how built up the land round it is (see <see cref="Estate.EstateMap"/>).</summary>
    public Estate.Setting Setting = Estate.Setting.Town;
    /// <summary>Plots of the estate the club has bought (the ground itself is always the club's).</summary>
    public List<LandHolding> Land = [];
    /// <summary>Sellers who turned the club down, and until when.</summary>
    public List<LandTalk> LandTalks = [];
    /// <summary>Buildings on the club's land.</summary>
    public List<EstateBuilding> Buildings = [];
    /// <summary>When the club's own training ground opened, or null if it trains at the stadium.</summary>
    public DateOnly? TrainingGround;
    /// <summary>Which campus facility stands on which plot (see <see cref="Clubs.Campus"/>).</summary>
    public List<CampusPlacement> Campus = [];
    /// <summary>The ground rules of its division the ground doesn't meet, in catalogue order.</summary>
    public List<GroundIssue> GroundIssues = [];
    /// <summary>Key staff by role (index = (int)StaffRole); null is a vacancy.</summary>
    public PersonId?[] StaffByRole = new PersonId?[Domain.Staff.Roles.Length];
    public BoardState Board = new();
    /// <summary>Stand-in while the manager's job is vacant (the assistant, or the best coach).</summary>
    public PersonId? Caretaker;
    public DateOnly? VacantSince;
    /// <summary>The day the board picks a new manager for a vacancy.</summary>
    public DateOnly? HireDecisionDate;
    /// <summary>Index into World.Stints of the current manager's spell.</summary>
    public int? CurrentStint;
    public PersonId? StaffIn(StaffRole role) => StaffByRole[(int)role];
    public int TotalOpenCapacity => Stands.Sum(s => s.OpenCapacity);
}

/// <summary>How well a club looks after its facilities.</summary>
public enum MaintenanceLevel : byte
{
    /// <summary>Less upkeep, faster wear.</summary>
    Minimal,
    /// <summary>The catalogue's upkeep; a facility lasts its lifespan.</summary>
    Standard,
    /// <summary>More upkeep, slower wear.</summary>
    Thorough,
}

public enum FinanceCategory : byte
{
    GateReceipts, CentralDistribution, MeritPayment, Commercial, PlayerWages, StaffWages,
    TransferFee, Construction, Maintenance, Severance, SigningOn,
    /// <summary>Non-key staff, utilities, travel and other overheads (a share of revenue).</summary>
    RunningCosts,
    /// <summary>What a home crowd spends in the ground on top of its tickets: food, drink, programmes.</summary>
    MatchdaySpending,
    /// <summary>Running and maintaining the stadium's facilities.</summary>
    FacilityUpkeep,
    /// <summary>Fines from the league for a ground that breaks its rules.</summary>
    Fines,
    /// <summary>Land bought round the ground.</summary>
    LandPurchase,
    /// <summary>What the club's businesses on its land take: shops, hotels, offices, car parks.</summary>
    EstateIncome,
    /// <summary>What those businesses cost to run: stock, energy and their staff.</summary>
    EstateCosts,
}

public readonly record struct FinanceTxn(DateOnly Date, ClubId Club, FinanceCategory Category, long Amount, string? OpKey);

public enum HonourKind : byte { Champion, Promoted, Relegated }

public sealed record Honour(int SeasonYear, CompetitionId Competition, ClubId Club, HonourKind Kind);

public sealed record SeasonTableRow(ClubId Club, int Position, int Played, int Won, int Drawn, int Lost, int GoalsFor, int GoalsAgainst, int Points);

public sealed record SeasonRecord(int SeasonYear, CompetitionId Competition, IReadOnlyList<SeasonTableRow> Table, PersonId? TopScorer, int TopScorerGoals);
