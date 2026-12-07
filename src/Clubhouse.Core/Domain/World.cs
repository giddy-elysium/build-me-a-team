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
            foreach (var s in c.StaffByRole) h.Add(s?.Value ?? -1);
            h.Add(c.Caretaker?.Value ?? -1); h.Add(c.VacantSince?.DayNumber ?? -1); h.Add(c.HireDecisionDate?.DayNumber ?? -1); h.Add(c.CurrentStint ?? -1);
            var b = c.Board;
            h.Add(b.Ambition); h.Add(b.Patience); h.Add(b.Prudence); h.Add(b.Wealth); h.Add(b.SquadRank); h.Add(b.ExpectedPpg);
            h.Add(b.Confidence); h.Add(b.Results); h.Add(b.Finances); h.Add(b.ObjectivesScore); h.Add(b.MatchesInCharge);
            h.Add(b.UltimatumMatchesLeft ?? -1); h.Add(b.WarningSent); h.Add(b.WageBillAtAppointment); h.Add(b.WageWarningSent); h.Add(b.WageBreachMonths);
            foreach (var pts in b.RecentPoints) h.Add(pts);
            foreach (var o in b.Objectives) { h.Add((int)o.Kind); h.Add(o.Target); h.Add((int)o.Importance); h.Add((int)o.Status); }
        }
        foreach (var p in Players)
        {
            if (p is null) { h.Add(-1); continue; }
            h.Add(p.Id.Value); h.Add(p.Club?.Value ?? -1); h.Add(p.Retired);
            h.Add(p.Finishing); h.Add(p.Passing); h.Add(p.Tackling); h.Add(p.Pace);
            h.Add(p.Stamina); h.Add(p.Positioning); h.Add(p.Goalkeeping); h.Add(p.Aggression);
            h.Add(p.Fitness); h.Add(p.Morale); h.Add(p.InjuredUntil?.DayNumber ?? -1); h.Add(p.BanMatches);
            h.Add(p.SeasonYellows); h.Add(p.Apps); h.Add(p.Goals); h.Add(p.LoanId ?? -1); h.Add(p.Listed);
        }
        foreach (var m in Managers) if (m is not null) { h.Add(m.Id.Value); h.Add(m.Club?.Value ?? -1); h.Add(m.Reputation); h.Add(m.Retired); h.Add(m.UnemployedSince?.DayNumber ?? -1); }
        foreach (var s in Staff)
            if (s is not null) { h.Add(s.Id.Value); h.Add((int)s.Role); h.Add(s.Club?.Value ?? -1); h.Add(s.Retired); h.Add(s.Coaching); h.Add(s.Tactical); h.Add(s.Judging); h.Add(s.Medical); h.Add(s.Youth); }
        foreach (var st in Stints) { h.Add(st.Manager.Value); h.Add(st.Club.Value); h.Add(st.Start.DayNumber); h.Add(st.End?.DayNumber ?? -1); h.Add((int)st.EndReason); h.Add(st.Played); h.Add(st.Won); h.Add(st.Drawn); h.Add(st.Lost); h.Add(st.ExpectedPoints); }
        h.Add(ManagerlessClubDays); h.Add(ClubDays);
        if (Career is { } career)
        {
            h.Add(career.Manager.Value); h.Add(career.Club?.Value ?? -1); h.Add(career.Inbox.Count); h.Add(career.DepartmentLog.Count);
            foreach (var (d, del) in career.Delegations) { h.Add((int)d); h.Add((int)del.Mode); h.Add(del.ApprovalLimit); }
            foreach (var i in career.Inbox) { h.Add((int)i.Decision); h.Add((int)i.Outcome); h.Add(i.Subject); }
            foreach (var a in career.Applications) h.Add(a);
        }
        foreach (var c in Contracts) { h.Add(c.Id.Value); h.Add((int)c.Kind); h.Add(c.Person.Value); h.Add(c.Club.Value); h.Add(c.End.DayNumber); h.Add(c.WeeklyWage); h.Add((int)c.Status); }
        foreach (var comp in Competitions) { h.Add(comp.Id.Value); h.Add(comp.Level); foreach (var c in comp.Clubs) h.Add(c.Value); }
        foreach (var t in Transfers) { h.Add(t.Id); h.Add(t.Date.DayNumber); h.Add(t.Player.Value); h.Add(t.From?.Value ?? -1); h.Add(t.To.Value); h.Add(t.Fee); h.Add((int)t.Kind); }
        foreach (var l in Loans) { h.Add(l.Player.Value); h.Add(l.Parent.Value); h.Add(l.Borrower.Value); h.Add(l.End.DayNumber); h.Add(l.WageShare); h.Add(l.Active); }
        foreach (var pr in Projects) { h.Add(pr.Club.Value); h.Add((int)pr.Stand); h.Add(pr.Cost); h.Add(pr.AddedSeats); h.Add(pr.End.DayNumber); h.Add((int)pr.Status); }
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
