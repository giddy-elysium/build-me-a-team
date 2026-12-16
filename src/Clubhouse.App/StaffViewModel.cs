using System.Collections.ObjectModel;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Sessions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Clubhouse.App;

/// <summary>A role at the club, or a candidate for one.</summary>
public sealed record StaffRow(int? Id, StaffRole RoleKey, string Role, string Name, double Quality, long WeeklyWage, string Wage, string Until, int Age)
{
    public bool Vacant => Id is null;
    public string QualityText => Vacant ? "-" : Quality.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
    public string StatusKind => Vacant ? "bad" : Quality >= 13 ? "good" : Quality >= 9 ? "info" : "warn";
    public string StatusText => Vacant ? "Vacant" : Quality >= 13 ? "Excellent" : Quality >= 9 ? "Competent" : "Weak";
}

/// <summary>The detail panel for a member of staff or a candidate.</summary>
public sealed record StaffCard(int? Id, string Name, string Role, string Job, string Effect, string Contract, string Severance, IReadOnlyList<Rating> Attributes)
{
    public bool Vacant => Id is null;
    public bool Employed => Id is not null;
}

/// <summary>One department you can run yourself or hand to a delegate.</summary>
public sealed partial class DelegationRow(Department department, string name, string description, string delegateName, IReadOnlyList<Choice> modes,
                                          Func<DelegationRow, Task> apply) : ObservableObject
{
    public Department Department => department;
    public string Name => name;
    public string Description => description;
    public string Delegate => delegateName;
    public IReadOnlyList<Choice> Modes => modes;
    [ObservableProperty] public partial Choice? Mode { get; set; }
    /// <summary>First-year cost above which the delegate asks, even in Automatic.</summary>
    [ObservableProperty] public partial decimal Limit { get; set; }
    public bool HasLimit => department != Department.FirstTeam;

    [RelayCommand]
    Task Apply() => apply(this);
}

/// <summary>One line of the department log: what a delegate (or you) did and why.</summary>
public sealed record LogRow(string Date, string Department, string Who, string Action, string Reason);

/// <summary>Staff: your five key staff, candidates for each role, and who runs which department.</summary>
public sealed partial class StaffViewModel(ShellViewModel shell) : ActionPage(shell)
{
    World? _world;

    public override string Title => "Staff";
    public override IReadOnlyList<string> SubTabs { get; } = ["Your staff", "Candidates", "Delegation"];
    public bool ShowStaff => SelectedSubTab == 0;
    public bool ShowCandidates => SelectedSubTab == 1;
    public bool ShowDelegation => SelectedSubTab == 2;

    public ObservableCollection<StaffRow> Members { get; } = [];
    public ObservableCollection<StaffRow> Candidates { get; } = [];
    public ObservableCollection<DelegationRow> Departments { get; } = [];
    public ObservableCollection<LogRow> Log { get; } = [];
    public IReadOnlyList<Choice> Roles { get; } = [.. Staff.Roles.Select(r => new Choice((int)r, Staff.RoleName(r)))];

    [ObservableProperty] public partial string? Empty { get; set; }
    [ObservableProperty] public partial string Summary { get; set; } = "";
    [ObservableProperty] public partial StaffRow? SelectedMember { get; set; }
    [ObservableProperty] public partial StaffRow? SelectedCandidate { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanDismiss), nameof(Severance))]
    public partial StaffCard? Card { get; set; }
    /// <summary>The panel shows someone you employ, so it offers Dismiss.</summary>
    public bool CanDismiss => ShowStaff && Card is { Employed: true };
    public string Severance => Card?.Severance ?? "";
    [ObservableProperty] public partial Choice? CandidateRole { get; set; }
    [ObservableProperty] public partial decimal HireWage { get; set; }
    [ObservableProperty] public partial decimal HireYears { get; set; } = 2;
    /// <summary>Why the picked candidate can't be hired yet (the role is filled), or null.</summary>
    [ObservableProperty] public partial string? HireBlocked { get; set; }

    protected override void SubTabChanged(int value)
    {
        base.SubTabChanged(value);
        OnPropertyChanged(nameof(ShowStaff));
        OnPropertyChanged(nameof(ShowCandidates));
        OnPropertyChanged(nameof(ShowDelegation));
        UpdateCard();
        OnPropertyChanged(nameof(CanDismiss));
    }

    public override void Refresh(World world)
    {
        _world = world;
        Members.Clear();
        Candidates.Clear();
        Departments.Clear();
        Log.Clear();
        var career = world.Career;
        if (career is not null)
        {
            var modes = new Choice[]
            {
                new((int)DelegationMode.Manual, "Manual: you do it", "Nothing happens unless you do it."),
                new((int)DelegationMode.AskMe, "Ask me first", "The delegate proposes; you approve or reject in the inbox."),
                new((int)DelegationMode.Automatic, "Automatic, and tell me", "The delegate acts and the inbox tells you."),
                new((int)DelegationMode.AutomaticSilent, "Automatic, quietly", "The delegate acts; only the log below records it."),
            };
            foreach (var (d, name, what, role) in new[]
            {
                (Department.FirstTeam, "First-team selection", "Who plays in each match.", StaffRole.AssistantManager),
                (Department.Recruitment, "Recruitment", "Signings, bids, sales and loans.", StaffRole.ChiefScout),
                (Department.Contracts, "Contracts", "Renewals each May.", StaffRole.AssistantManager),
            })
            {
                string who = career.Club is { } c && world.Club(c).StaffIn(role) is { } sid ? $"{Staff.RoleName(role)} {world.PersonName(sid)}" : $"{Staff.RoleName(role)} (vacant)";
                var row = new DelegationRow(d, name, what, who, modes, ApplyDelegation)
                {
                    Mode = modes.First(m => m.Value == (int)career[d].Mode),
                    Limit = career[d].ApprovalLimit,
                };
                Departments.Add(row);
            }
            foreach (var e in career.DepartmentLog.AsEnumerable().Reverse().Take(60))
                Log.Add(new LogRow(Format.ShortDate(e.Date), DepartmentName(e.Department), e.Delegate, e.Action, e.Reason));
        }

        if (career?.Club is not { } id)
        {
            Empty = "You are not managing a club.";
            Summary = "";
            Card = null;
            return;
        }
        Empty = null;
        var club = world.Club(id);
        foreach (var role in Staff.Roles)
        {
            if (club.StaffIn(role) is { } sid)
            {
                var s = world.StaffMember(sid);
                var c = world.ActiveContract(sid);
                Members.Add(new StaffRow(sid.Value, role, Staff.RoleName(role), s.Name, Math.Round(s.Quality, 1), c?.WeeklyWage ?? 0,
                    c is null ? "-" : Format.Money(c.WeeklyWage), c is null ? "-" : Format.ShortDate(c.End), Age(s.BirthDate, world.Date)));
            }
            else Members.Add(new StaffRow(null, role, Staff.RoleName(role), "Vacant", 0, 0, "-", "-", 0));
        }
        int vacant = Members.Count(m => m.Vacant);
        Summary = $"Staff wages {Format.Money(Members.Sum(m => m.WeeklyWage))} a week." + (vacant > 0 ? $" {vacant} role{(vacant == 1 ? " is" : "s are")} vacant." : "");

        CandidateRole ??= Roles.FirstOrDefault(r => Members.Any(m => m.Vacant && (int)m.RoleKey == r.Value)) ?? Roles[0];
        FillCandidates();
        SelectedMember = SelectedMember is { } m0 ? Members.FirstOrDefault(m => m.RoleKey == m0.RoleKey) : null;
        UpdateCard();
    }

    static int Age(DateOnly born, DateOnly on) => on.Year - born.Year - (on < born.AddYears(on.Year - born.Year) ? 1 : 0);

    static string DepartmentName(Department d) => d switch { Department.FirstTeam => "First team", Department.Recruitment => "Recruitment", _ => "Contracts" };

    partial void OnCandidateRoleChanged(Choice? value) => FillCandidates();
    partial void OnSelectedMemberChanged(StaffRow? value) => UpdateCard();

    partial void OnSelectedCandidateChanged(StaffRow? value)
    {
        if (value is not null) HireWage = value.WeeklyWage;
        Feedback = null;
        UpdateCard();
    }

    void FillCandidates()
    {
        if (_world?.Career?.Club is not { } id || CandidateRole is not { } role) return;
        int? keep = SelectedCandidate?.Id;
        Candidates.Clear();
        foreach (var s in Staffing.Candidates(_world, (StaffRole)role.Value).Take(30))
        {
            long ask = Staffing.AskingWage(_world, id, s);
            Candidates.Add(new StaffRow(s.Id.Value, s.Role, Staff.RoleName(s.Role), s.Name, Math.Round(s.Quality, 1), ask, Format.Money(ask), "-", Age(s.BirthDate, _world.Date)));
        }
        SelectedCandidate = Candidates.FirstOrDefault(c => c.Id == keep);
    }

    void UpdateCard()
    {
        HireBlocked = null;
        var row = ShowCandidates ? SelectedCandidate : ShowStaff ? SelectedMember : null;
        if (_world?.Career?.Club is not { } id || row is null) { Card = null; return; }
        string job = row.RoleKey switch
        {
            StaffRole.AssistantManager => "Picks the team when you delegate it, and runs the contracts department.",
            StaffRole.FirstTeamCoach => "Trains the squad: a better coach develops players faster.",
            StaffRole.ChiefScout => "Judges players at other clubs and runs recruitment.",
            StaffRole.HeadPhysio => "Treats injuries: a better physio gets players back sooner.",
            _ => "Runs the academy: a better head of youth brings a stronger intake each March.",
        };
        string effect = row.RoleKey switch
        {
            StaffRole.AssistantManager => $"Weighs fitness at {Staffing.SelectionFitnessWeight(_world, id):0.00} when picking the team.",
            StaffRole.FirstTeamCoach => $"Training at {Staffing.TrainingMultiplier(_world, id):0.00}× the normal rate.",
            StaffRole.ChiefScout => $"Scouting reports are within about ±{Core.Market.Scouting.ErrorSd(Staffing.Quality(_world, id, StaffRole.ChiefScout)):0.0} of the truth.",
            StaffRole.HeadPhysio => $"Injuries last {Staffing.RecoveryMultiplier(_world, id):0.00}× as long as normal.",
            _ => $"Youth intake {Staffing.YouthBonus(_world, id):+0.00;-0.00;0} ability against an average academy.",
        };
        if (row.Id is not { } sid)
        {
            Card = new StaffCard(null, "Vacant", row.Role, job, "The role is empty, so the department runs well below standard. Hire from Candidates.", "", "", []);
            return;
        }
        var s = _world.StaffMember(new PersonId(sid));
        Rating[] attrs = [new("Coaching", s.Coaching), new("Tactical", s.Tactical), new("Judging", s.Judging), new("Medical", s.Medical), new("Youth", s.Youth)];
        if (s.Club == id)
        {
            var c = _world.ActiveContract(s.Id);
            long severance = c is null ? 0 : Staffing.Severance(c, _world.Date);
            Card = new StaffCard(sid, s.Name, row.Role, job, effect, c is null ? "No contract" : $"{Format.Money(c.WeeklyWage)} a week until {Format.ShortDate(c.End)}",
                $"Dismissing {s.FirstName} costs {Format.Money(severance)} in severance.", attrs);
        }
        else
        {
            Card = new StaffCard(sid, s.Name, row.Role, job, $"Quality {s.Quality:0.0}, age {Age(s.BirthDate, _world.Date)}.",
                $"Asks for {Format.Money(Staffing.AskingWage(_world, id, s))} a week.", "", attrs);
            if (_world.Club(id).StaffIn(s.Role) is { } current)
                HireBlocked = $"You already have a {Staff.RoleName(s.Role)}: dismiss {_world.PersonName(current)} first.";
        }
    }

    [RelayCommand]
    async Task Dismiss()
    {
        if (Card is { Id: { } id } && ShowStaff) await Act(new DismissStaff(id));
    }

    [RelayCommand]
    async Task Hire()
    {
        if (SelectedCandidate is { Id: { } id }) await Act(new HireStaff(id, (long)HireWage, (int)HireYears));
    }

    async Task ApplyDelegation(DelegationRow row)
    {
        if (row.Mode is { } mode) await Act(new SetDelegation(row.Department, (DelegationMode)mode.Value, row.HasLimit ? (long)row.Limit : null));
    }
}
