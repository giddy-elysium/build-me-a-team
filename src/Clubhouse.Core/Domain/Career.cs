namespace Clubhouse.Core.Domain;

public enum StintEnd : byte { Current, Dismissed, Resigned, Retired }

/// <summary>One manager's spell at one club. History is kept when the manager moves on.</summary>
public sealed class ManagerStint
{
    public required PersonId Manager { get; init; }
    public required ClubId Club { get; init; }
    public required DateOnly Start { get; init; }
    public required int Tier { get; init; }
    public DateOnly? End;
    public StintEnd EndReason = StintEnd.Current;
    public string? EndDetail;
    public int Played, Won, Drawn, Lost;
    /// <summary>Sum of the board's expected points per game over the matches played (for record-vs-expectation).</summary>
    public double ExpectedPoints;

    public int Points => Won * 3 + Drawn;
    public double Ppg => Played == 0 ? 0 : Points / (double)Played;
    public double PpgVsExpected => Played == 0 ? 0 : (Points - ExpectedPoints) / Played;
}

/// <summary>Departments the player can run personally or hand to a delegate.</summary>
public enum Department : byte { FirstTeam, Recruitment, Contracts }

public enum DelegationMode : byte
{
    /// <summary>The player does everything; nothing happens without them.</summary>
    Manual,
    /// <summary>The delegate proposes; the player approves or rejects.</summary>
    AskMe,
    /// <summary>The delegate acts and tells the player.</summary>
    Automatic,
    /// <summary>The delegate acts; the action appears only in the department log.</summary>
    AutomaticSilent,
}

public sealed class Delegation
{
    public DelegationMode Mode = DelegationMode.Automatic;
    /// <summary>Money threshold (first-year cost). Above it the delegate asks even in Automatic mode.</summary>
    public long ApprovalLimit = 1_000_000;
}

public enum InboxCategory : byte { Welcome, Board, Staff, Medical, FirstTeam, Recruitment, Contracts, Jobs, Finance }

public enum DecisionKind : byte { None, SignPlayer, RenewContract, ApproveSelection, PickTeam, JobOffer, MakeBid, SellPlayer, LoanOut }

public enum DecisionOutcome : byte { Pending, Approved, Rejected, Expired, Superseded }

public sealed class InboxItem
{
    public required int Id { get; init; }
    public required DateOnly Date { get; init; }
    public required InboxCategory Category { get; init; }
    public required string Title { get; init; }
    public required string Body { get; init; }
    /// <summary>Continue stops when this item arrives.</summary>
    public bool StopsTime;
    public DecisionKind Decision;
    public DecisionOutcome Outcome;
    public bool Read;
    /// <summary>Decision subject: a player, staff member or club, depending on the decision.</summary>
    public int Subject = -1;
    public long Wage;
    public int Years;
    public long Amount;
    /// <summary>The other club in a market decision (the buyer or the borrower).</summary>
    public int Other = -1;
    /// <summary>Loan wage share paid by the borrower.</summary>
    public double Share;
    public DateOnly? Expires;

    public bool NeedsAction => Decision != DecisionKind.None && Outcome == DecisionOutcome.Pending;
}

public sealed record DepartmentLogEntry(DateOnly Date, Department Department, string Delegate, string Action, string Reason);

/// <summary>A job offer the player has received and not yet answered.</summary>
public sealed record JobOffer(ClubId Club, DateOnly Expires, int InboxId);

/// <summary>
/// The human player's career: who they are, where they work, their delegation settings, inbox and applications.
/// It lives in the world, so dismissal and re-employment never restart anything.
/// </summary>
public sealed class PlayerCareer
{
    public required PersonId Manager { get; init; }
    public ClubId? Club;
    public readonly Dictionary<Department, Delegation> Delegations = new()
    {
        [Department.FirstTeam] = new(), [Department.Recruitment] = new(), [Department.Contracts] = new(),
    };
    public readonly List<InboxItem> Inbox = [];
    public readonly List<DepartmentLogEntry> DepartmentLog = [];
    public readonly SortedSet<int> Applications = [];
    public readonly List<JobOffer> Offers = [];

    /// <summary>The player's chosen line-up for Manual selection (starters first 11, then bench).</summary>
    public List<PersonId>? SelectedStarters, SelectedBench;

    public int NextInboxId;

    public Delegation this[Department d] => Delegations[d];

    public InboxItem? FindItem(int id) => Inbox.FirstOrDefault(i => i.Id == id);
    public IEnumerable<InboxItem> PendingDecisions => Inbox.Where(i => i.NeedsAction);
}
