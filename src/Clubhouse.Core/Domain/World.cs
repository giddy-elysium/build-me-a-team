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

    public readonly List<Club> Clubs = [];
    public readonly List<Player?> Players = [];      // index = PersonId.Value (managers share the ID space, slot is null here)
    public readonly List<Manager?> Managers = [];    // index = PersonId.Value
    public readonly List<Contract> Contracts = [];   // index = ContractId.Value
    public readonly List<LeagueCompetition> Competitions = [];
    public readonly List<MovementRule> Movements = [];
    public readonly List<Fixture> Fixtures = [];     // current + next season only (older are archived)
    public readonly List<FinanceTxn> Finance = [];
    public readonly List<Honour> Honours = [];
    public readonly List<SeasonRecord> SeasonRecords = [];
    public readonly OperationLedger Ledger = new();
    public readonly List<string> News = [];

    private int _nextFixtureId;

    public int NextPersonId() { Players.Add(null); Managers.Add(null); return Players.Count - 1; }
    public FixtureId NextFixtureId() => new(_nextFixtureId++);
    public int FixtureIdCounter { get => _nextFixtureId; set => _nextFixtureId = value; }

    public Club Club(ClubId id) => Clubs[id.Value];
    public Player Player(PersonId id) => Players[id.Value] ?? throw new KeyNotFoundException(id.ToString());
    public LeagueCompetition Competition(CompetitionId id) => Competitions[id.Value];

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

    /// <summary>Sign a player to a club with a new contract (ends any active one).</summary>
    public Contract Sign(Player p, ClubId club, DateOnly end, long weeklyWage)
    {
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

    public string PersonName(PersonId id) => Players[id.Value]?.Name ?? Managers[id.Value]?.Name ?? id.ToString();

    /// <summary>
    /// Canonical hash of the hot state. Used for determinism checks, save verification and replay bisection.
    /// </summary>
    public ulong ComputeHash()
    {
        var h = new WorldHasher();
        h.Add(Seed); h.Add(Date.DayNumber); h.Add(SeasonYear);
        foreach (var k in Ledger.Keys) h.Add(k);
        foreach (var c in Clubs)
        {
            h.Add(c.Id.Value); h.Add(c.Competition.Value); h.Add(c.Reputation); h.Add(c.Balance);
            h.Add(c.WageBudget); h.Add(c.TransferBudget); h.Add(c.Manager?.Value ?? -1);
            foreach (var s in c.Stands) { h.Add(s.Capacity); h.Add((int)s.Status); h.Add(s.ClosedSeats); h.Add(s.Condition); }
        }
        foreach (var p in Players)
        {
            if (p is null) { h.Add(-1); continue; }
            h.Add(p.Id.Value); h.Add(p.Club?.Value ?? -1); h.Add(p.Retired);
            h.Add(p.Finishing); h.Add(p.Passing); h.Add(p.Tackling); h.Add(p.Pace);
            h.Add(p.Stamina); h.Add(p.Positioning); h.Add(p.Goalkeeping); h.Add(p.Aggression);
            h.Add(p.Fitness); h.Add(p.Morale); h.Add(p.InjuredUntil?.DayNumber ?? -1); h.Add(p.BanMatches);
            h.Add(p.SeasonYellows); h.Add(p.Apps); h.Add(p.Goals);
        }
        foreach (var m in Managers) if (m is not null) { h.Add(m.Id.Value); h.Add(m.Club?.Value ?? -1); h.Add(m.Reputation); }
        foreach (var c in Contracts) { h.Add(c.Id.Value); h.Add(c.Person.Value); h.Add(c.Club.Value); h.Add(c.End.DayNumber); h.Add(c.WeeklyWage); h.Add((int)c.Status); }
        foreach (var comp in Competitions) { h.Add(comp.Id.Value); foreach (var c in comp.Clubs) h.Add(c.Value); }
        foreach (var f in Fixtures) { h.Add(f.Id.Value); h.Add(f.Date.DayNumber); h.Add(f.Home.Value); h.Add(f.Away.Value); h.Add(f.Played); h.Add(f.HomeGoals); h.Add(f.AwayGoals); h.Add(f.Attendance); }
        h.Add(Finance.Count);
        foreach (var t in Finance) { h.Add(t.Club.Value); h.Add((int)t.Category); h.Add(t.Amount); }
        foreach (var x in Honours) { h.Add(x.SeasonYear); h.Add(x.Club.Value); h.Add((int)x.Kind); }
        return h.Value;
    }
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
