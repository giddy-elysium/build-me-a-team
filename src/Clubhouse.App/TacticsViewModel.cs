using System.Collections.ObjectModel;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Sessions;
using Clubhouse.Core.Simulation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Clubhouse.App;

/// <summary>One squad player on the line-up sheet: starting, on the bench, or not picked.</summary>
public sealed partial class LineupRow(int id, string name, string position, double ability, int fitness, string status, bool available, Action changed)
    : ObservableObject
{
    public int Id => id;
    public string Name => name;
    public string Position => position;
    public string PositionClass => Format.PositionClass(position);
    public double Ability => ability;
    public int Fitness => fitness;
    public string Status => status;
    public string StatusKind => PlayerRow.KindOf(status);
    public bool Available => available;

    [ObservableProperty] public partial bool Starts { get; set; }
    [ObservableProperty] public partial bool OnBench { get; set; }

    partial void OnStartsChanged(bool value)
    {
        if (value) OnBench = false;
        changed();
    }

    partial void OnOnBenchChanged(bool value)
    {
        if (value) Starts = false;
        changed();
    }
}

/// <summary>
/// Tactics: the team's formation and style, and the line-up you pick yourself. The line-up is used when you run
/// first-team selection (or reject your assistant's team); the tactic is used in every match.
/// </summary>
public sealed partial class TacticsViewModel(ShellViewModel shell) : ActionPage(shell)
{
    World? _world;
    bool _loading;

    public override string Title => "Tactics";
    public override IReadOnlyList<string> SubTabs { get; } = ["Tactic", "Line-up"];
    public bool ShowTactic => SelectedSubTab == 0;
    public bool ShowLineup => SelectedSubTab == 1;

    public IReadOnlyList<Choice> Formations { get; } = AllFormations;
    /// <summary>Shared with the match centre.</summary>
    public static IReadOnlyList<Choice> AllFormations { get; } =
    [
        new((int)Formation.F442, "4-4-2", "Two banks of four and a strike pair: balanced."),
        new((int)Formation.F433, "4-3-3", "Three forwards: more attacking threat, a thinner midfield."),
        new((int)Formation.F4231, "4-2-3-1", "Five in midfield and a lone striker: control the ball."),
        new((int)Formation.F352, "3-5-2", "Three centre-backs and wing-backs: a crowded midfield."),
        new((int)Formation.F532, "5-3-2", "Five at the back: hard to break down, slow to attack."),
    ];
    public IReadOnlyList<Choice> Pressings { get; } = AllPressings;
    /// <summary>Shared with the match centre.</summary>
    public static IReadOnlyList<Choice> AllPressings { get; } =
    [
        new((int)Pressing.Low, "Low", "Sit off and stay fresh."),
        new((int)Pressing.Medium, "Medium", "Press in the middle third."),
        new((int)Pressing.High, "High", "Win the ball high up, at a cost in fitness."),
    ];
    public IReadOnlyList<Choice> Tempos { get; } = AllTempos;
    /// <summary>Shared with the match centre.</summary>
    public static IReadOnlyList<Choice> AllTempos { get; } =
    [
        new((int)Tempo.Slow, "Slow", "Keep the ball and wait for an opening."),
        new((int)Tempo.Normal, "Normal", "Mix it up."),
        new((int)Tempo.Fast, "Fast", "Move the ball forward quickly: more chances both ways."),
    ];
    public IReadOnlyList<Choice> Lines { get; } = AllLines;
    /// <summary>Shared with the match centre.</summary>
    public static IReadOnlyList<Choice> AllLines { get; } =
    [
        new((int)DefensiveLine.Deep, "Deep", "Defend near your own box: little space behind."),
        new((int)DefensiveLine.Normal, "Normal", "A standard line."),
        new((int)DefensiveLine.High, "High", "Squeeze the pitch: risky against pace."),
    ];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Changed), nameof(FormationHint))] public partial Choice? PickedFormation { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Changed), nameof(PressingHint))] public partial Choice? PickedPressing { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Changed), nameof(TempoHint))] public partial Choice? PickedTempo { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Changed), nameof(LineHint))] public partial Choice? PickedLine { get; set; }
    public string FormationHint => PickedFormation?.Hint ?? "";
    public string PressingHint => PickedPressing?.Hint ?? "";
    public string TempoHint => PickedTempo?.Hint ?? "";
    public string LineHint => PickedLine?.Hint ?? "";
    [ObservableProperty] public partial string Current { get; set; } = "";
    [ObservableProperty] public partial string? Empty { get; set; }
    public bool Employed => Empty is null;

    /// <summary>The picks differ from the tactic in use.</summary>
    public bool Changed => _world?.Career?.Club is { } id && Picked() is { } t && t != _world.Club(id).Tactic;

    // ---------------------------------------------------------------- line-up

    public ObservableCollection<LineupRow> Players { get; } = [];
    [ObservableProperty] public partial string LineupSummary { get; set; } = "";
    /// <summary>What is wrong with the line-up, or null when it can be saved.</summary>
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SaveLineupCommand))] public partial string? LineupProblem { get; set; }
    /// <summary>Who picks the team, and when your line-up is used.</summary>
    [ObservableProperty] public partial string SelectionNote { get; set; } = "";
    [ObservableProperty] public partial bool UsesYourLineup { get; set; }

    protected override void SubTabChanged(int value)
    {
        base.SubTabChanged(value);
        OnPropertyChanged(nameof(ShowTactic));
        OnPropertyChanged(nameof(ShowLineup));
    }

    public override void Refresh(World world)
    {
        _world = world;
        Players.Clear();
        if (world.Career?.Club is not { } id)
        {
            Empty = "You are not managing a club.";
            OnPropertyChanged(nameof(Employed));
            Current = "";
            return;
        }
        Empty = null;
        OnPropertyChanged(nameof(Employed));
        var club = world.Club(id);
        var t = club.Tactic;
        PickedFormation = Formations.First(o => o.Value == (int)t.Formation);
        PickedPressing = Pressings.First(o => o.Value == (int)t.Pressing);
        PickedTempo = Tempos.First(o => o.Value == (int)t.Tempo);
        PickedLine = Lines.First(o => o.Value == (int)t.Line);
        Current = $"In use: {PickedFormation.Name}, {PickedPressing.Name.ToLowerInvariant()} press, {PickedTempo.Name.ToLowerInvariant()} tempo, {PickedLine.Name.ToLowerInvariant()} line.";
        OnPropertyChanged(nameof(Changed));

        var career = world.Career;
        var mode = career[Department.FirstTeam].Mode;
        UsesYourLineup = mode == DelegationMode.Manual;
        SelectionNote = mode switch
        {
            DelegationMode.Manual => "You pick the team: this line-up plays every match while it is valid.",
            DelegationMode.AskMe => "Your assistant proposes a team the day before each match. Reject it and this line-up plays.",
            _ => "Your assistant picks the team. Set first-team selection to Manual (Staff, Delegation) to play this line-up.",
        };

        var date = NextMatchDate(world, id);
        _loading = true;
        foreach (var p in world.Squad(id).OrderBy(p => p.Position).ThenByDescending(p => p.Ability).ThenBy(p => p.Id.Value))
        {
            var row = new LineupRow(p.Id.Value, p.FullName, p.Position.ToString(), Math.Round(p.Ability, 1), (int)Math.Round(p.Fitness),
                                    SquadViewModel.StatusOf(world, p), p.IsAvailable(date), Recount)
            {
                Starts = career.SelectedStarters?.Contains(p.Id) == true,
                OnBench = career.SelectedBench?.Contains(p.Id) == true,
            };
            Players.Add(row);
        }
        _loading = false;
        Recount();
    }

    static DateOnly NextMatchDate(World w, ClubId id)
        => w.Fixtures.Where(f => !f.Played && (f.Home == id || f.Away == id) && f.Date >= w.Date).Select(f => f.Date).DefaultIfEmpty(w.Date).Min();

    void Recount()
    {
        if (_loading) return;
        int starters = Players.Count(r => r.Starts), keepers = Players.Count(r => r.Starts && r.Position == "GK"), bench = Players.Count(r => r.OnBench);
        LineupSummary = $"{starters} of 11 starters, {bench} of 7 on the bench.";
        LineupProblem = starters != 11 ? $"Pick 11 starters ({starters} picked)."
            : keepers != 1 ? "Pick exactly one goalkeeper to start."
            : bench > 7 ? "The bench holds 7 at most."
            : Players.FirstOrDefault(r => (r.Starts || r.OnBench) && !r.Available) is { } out_ ? $"{out_.Name} is not available for the next match."
            : null;
    }

    Tactic? Picked() => PickedFormation is null || PickedPressing is null || PickedTempo is null || PickedLine is null ? null
        : new Tactic((Formation)PickedFormation.Value, (Pressing)PickedPressing.Value, (Tempo)PickedTempo.Value, (DefensiveLine)PickedLine.Value);

    [RelayCommand]
    async Task ApplyTactic()
    {
        if (Picked() is { } t) await Act(new SetTactic(t.Formation, t.Pressing, t.Tempo, t.Line));
    }

    /// <summary>Fill the sheet with the team your assistant would pick for the next match.</summary>
    [RelayCommand]
    void AssistantsPick()
    {
        if (_world?.Career?.Club is not { } id) return;
        var club = _world.Club(id);
        var sheet = Selection.Pick(_world, club, NextMatchDate(_world, id), fitnessWeight: Staffing.SelectionFitnessWeight(_world, id));
        _loading = true;
        foreach (var r in Players)
        {
            r.Starts = sheet.Starters.Any(p => p.Id.Value == r.Id);
            r.OnBench = sheet.Bench.Any(p => p.Id.Value == r.Id);
        }
        _loading = false;
        Recount();
        Feedback = null;
    }

    [RelayCommand]
    void ClearLineup()
    {
        _loading = true;
        foreach (var r in Players) { r.Starts = false; r.OnBench = false; }
        _loading = false;
        Recount();
    }

    bool LineupValid() => LineupProblem is null;

    [RelayCommand(CanExecute = nameof(LineupValid))]
    async Task SaveLineup()
        => await Act(new SetSelection([.. Players.Where(r => r.Starts).Select(r => r.Id)], [.. Players.Where(r => r.OnBench).Select(r => r.Id)]));
}
