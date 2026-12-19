using Clubhouse.Core.Competition;
using Clubhouse.Core.Random;

namespace Clubhouse.Core.Domain;

/// <summary>
/// The hot game state. Entities are kept in lists indexed by ID (Id.Value == index) for fast, ordered,
/// deterministic access. Nothing in here touches I/O or the clock.
/// </summary>
public sealed class World
{
    public required ulong Seed { get; init; }
    public DateOnly Date;
    public int SeasonYear;  // 2026 = season 2026/27
    /// <summary>
    /// Today has begun but its matches are not played yet: Continue stopped before the player's match so it can be
    /// watched live. The next day-advancing command plays them first (see <c>GameSimulator.FinishDay</c>).
    /// </summary>
    public bool MatchesPending;

    public readonly List<Club> Clubs = [];
    public readonly List<Player?> Players = [];      // index = PersonId.Value (managers share the ID space, slot is null here)
    public readonly List<Manager?> Managers = [];    // index = PersonId.Value
    public readonly List<Staff?> Staff = [];         // index = PersonId.Value
    public readonly List<ManagerStint> Stints = [];  // every manager's spell at every club
    /// <summary>The human player's career; null in a pure AI world.</summary>
    public PlayerCareer? Career;
    /// <summary>Club-days without a permanent manager, and all club-days simulated (for the 95% plausibility rule).</summary>
    public long ManagerlessClubDays, ClubDays;
    public readonly List<Contract> Contracts = [];   // index = ContractId.Value
    public readonly List<LeagueCompetition> Competitions = [];
    public readonly List<MovementRule> Movements = [];
    public readonly List<Fixture> Fixtures = [];     // current + next season only (older are archived)
    public readonly List<FinanceTxn> Finance = [];
    public readonly List<Honour> Honours = [];
    public readonly List<SeasonRecord> SeasonRecords = [];
    public readonly OperationLedger Ledger = new();
    public readonly List<string> News = [];
    public readonly List<Transfer> Transfers = [];
    public readonly List<Loan> Loans = [];
    public readonly List<FacilityProject> Projects = [];
    /// <summary>Every change to every ground, in date order.</summary>
    public readonly List<InfraChange> InfraChanges = [];
    /// <summary>Every player's record at every club, season by season, in the order they first played.</summary>
    public readonly List<PlayerClubSeason> PlayerRecords = [];
    /// <summary>Each club's history: before the save began (generated), oldest first, club by club.</summary>
    public readonly List<HeritageItem> Heritage = [];
    /// <summary>Every club at the end of every season played since the save began (or since saves kept them), in season then club order.</summary>
    public readonly List<SeasonSnapshot> SeasonSnapshots = [];
    readonly Dictionary<(int Player, int Club, int Season), PlayerClubSeason> _records = [];

    /// <summary>A player's record at a club in a season, started (empty) the first time it is asked for.</summary>
    public PlayerClubSeason Record(PersonId player, ClubId club, int season)
    {
        if (_records.Count != PlayerRecords.Count)   // rows added directly (a save being read): index them
        {
            _records.Clear();
            foreach (var r in PlayerRecords) _records[(r.Player.Value, r.Club.Value, r.Season)] = r;
        }
        if (_records.TryGetValue((player.Value, club.Value, season), out var row)) return row;
        row = new PlayerClubSeason { Player = player, Club = club, Season = season };
        PlayerRecords.Add(row);
        _records[(player.Value, club.Value, season)] = row;
        return row;
    }

    private int _nextFixtureId;

    public int NextPersonId() { Players.Add(null); Managers.Add(null); Staff.Add(null); return Players.Count - 1; }
    public FixtureId NextFixtureId() => new(_nextFixtureId++);
    public int FixtureIdCounter { get => _nextFixtureId; set => _nextFixtureId = value; }

    public Club Club(ClubId id) => Clubs[id.Value];
    /// <summary>The player with this id, or null when the id is unknown or belongs to someone else.</summary>
    public Player? FindPlayer(PersonId id) => id.Value >= 0 && id.Value < Players.Count ? Players[id.Value] : null;
    public Player Player(PersonId id) => Players[id.Value] ?? throw new KeyNotFoundException(id.ToString());
    public LeagueCompetition Competition(CompetitionId id) => Competitions[id.Value];
    public Manager Manager(PersonId id) => Managers[id.Value] ?? throw new KeyNotFoundException(id.ToString());
    public Staff StaffMember(PersonId id) => Staff[id.Value] ?? throw new KeyNotFoundException(id.ToString());
    public int Tier(ClubId club) => Competition(Club(club).Competition).Tier;

    public IEnumerable<Player> ActivePlayers => Players.Where(p => p is { Retired: false })!;

    private List<Player>[]? _rosters;

    /// <summary>Current squad, from a cached per-club index (rebuilt after any change of club membership).</summary>
    public IReadOnlyList<Player> Squad(ClubId club)
    {
        if (_rosters is null)
        {
            _rosters = new List<Player>[Clubs.Count];
            for (int i = 0; i < _rosters.Length; i++) _rosters[i] = [];
            foreach (var p in Players)
                if (p is { Retired: false, Club: { } c }) _rosters[c.Value].Add(p);
        }
        return _rosters[club.Value];
    }

    public void InvalidateRosters() { _rosters = null; _activeContracts = null; }

    /// <summary>The club currently holding the player's contract (the parent club while on loan).</summary>
    public ClubId? ContractClub(Player p) => p.LoanId is { } l ? Loans[l].Parent : p.Club;

    /// <summary>Players under contract to the club: its squad except loanees, plus its players out on loan.</summary>
    public IEnumerable<Player> ContractedPlayers(ClubId club)
    {
        foreach (var p in Squad(club)) if (p.LoanId is null) yield return p;
        foreach (var l in Loans) if (l.Active && l.Parent == club) yield return Player(l.Player);
    }

    /// <summary>End a player's loan: back to the parent club.</summary>
    public void EndLoan(Player p)
    {
        if (p.LoanId is not { } id) return;
        var loan = Loans[id];
        loan.Active = false;
        p.LoanId = null;
        p.Club = loan.Parent;
        InvalidateRosters();
    }

    /// <summary>Sign a player to a club with a new contract (ends any active one).</summary>
    public Contract Sign(Player p, ClubId club, DateOnly end, long weeklyWage)
    {
        EndLoan(p);
        var old = ActiveContract(p.Id);
        if (old is not null) old.Status = ContractStatus.Terminated;
        var c = new Contract { Id = new ContractId(Contracts.Count), Person = p.Id, Club = club, Start = Date, End = end, WeeklyWage = weeklyWage };
        Contracts.Add(c);
        p.Club = club; p.FreeAgentSince = null;
        InvalidateRosters();
        return c;
    }

    public void Release(Player p, ContractStatus why)
    {
        EndLoan(p);
        var c = ActiveContract(p.Id);
        if (c is not null) c.Status = why;
        p.Club = null; p.FreeAgentSince = Date;
        InvalidateRosters();
    }

    private Dictionary<PersonId, Contract>? _activeContracts;

    public Contract? ActiveContract(PersonId person)
    {
        if (_activeContracts is null)
        {
            _activeContracts = [];
            foreach (var c in Contracts) if (c.Status == ContractStatus.Active) _activeContracts[c.Person] = c;
        }
        return _activeContracts.TryGetValue(person, out var k) && k.Status == ContractStatus.Active ? k : null;
    }

    public void Post(ClubId club, FinanceCategory cat, long amount, string? opKey)
    {
        Club(club).Balance += amount;
        Finance.Add(new FinanceTxn(Date, club, cat, amount, opKey));
    }

    public string PersonName(PersonId id) => Players[id.Value]?.Name ?? Managers[id.Value]?.Name ?? Staff[id.Value]?.Name ?? id.ToString();

    /// <summary>
    /// Canonical hash of everything a save holds. Used for determinism checks, save verification and replay bisection.
    /// </summary>
    public ulong ComputeHash() => WorldHash.Compute(this);
}

/// <summary>
/// Idempotency guard for batch operations (wage runs, rollover steps, fixture generation, transfers).
/// A key is recorded when its operation completes; running an operation whose key exists is a no-op.
/// Saved with the world, so retry/resume after a crash cannot double-apply.
/// </summary>
public sealed class OperationLedger
{
    private readonly SortedSet<string> _keys = new(StringComparer.Ordinal);

    public IEnumerable<string> Keys => _keys;
    public int Count => _keys.Count;
    public bool Contains(string key) => _keys.Contains(key);

    /// <returns>true if the action ran; false if it had already been applied.</returns>
    public bool Run(string key, Action action)
    {
        if (_keys.Contains(key)) return false;
        action();
        _keys.Add(key);
        return true;
    }

    public void Restore(IEnumerable<string> keys) { foreach (var k in keys) _keys.Add(k); }
}
