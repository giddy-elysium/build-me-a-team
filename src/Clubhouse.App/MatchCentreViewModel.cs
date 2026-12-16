using System.Collections.ObjectModel;
using Clubhouse.Core.Competition;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Match;
using Clubhouse.Core.Sessions;
using Clubhouse.Core.Simulation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Clubhouse.App;

/// <summary>One line of commentary. <see cref="Kind"/> colours it: goal, card, injury, change or plain.</summary>
public sealed record CommentaryLine(string Clock, string Text, string Kind);

/// <summary>A statistic for both sides, with the home side's share for the bar.</summary>
public sealed record MatchStatRow(string Name, string Home, string Away, double HomeShare);

/// <summary>One of your players during the match: where he plays and how fresh he is.</summary>
public sealed record PitchPlayer(string Name, string Position, int Fitness, bool OutOfPosition)
{
    public string PositionClass => Format.PositionClass(Position);
    public string FitnessKind => Fitness >= 75 ? "good" : Fitness >= 60 ? "warn" : "bad";
}

/// <summary>
/// Match centre: your match, live. When Continue stops at kick-off it shows the two teams; Kick off plays it minute
/// by minute with commentary and statistics, and you can bring players on and change the tactic as it goes. Those
/// changes are kept with the minute they took effect and sent in one <c>play-match</c> command at the final whistle,
/// which plays the very same match into the world (and the journal). Instant result skips straight there. Between
/// matches the page shows your last match.
/// </summary>
/// <remarks>
/// The live match reads the world while it runs, so the shell runs no other command until it is over
/// (<see cref="ShellViewModel.IsMatchLive"/>). <see cref="Tick"/> plays one minute; the view calls it on a timer.
/// </remarks>
public sealed partial class MatchCentreViewModel(ShellViewModel shell) : ActionPage(shell)
{
    World? _world;
    LiveMatch? _live;
    MatchResult? _liveResult;
    string _pitchKey = "";

    public override string Title => "Match centre";

    /// <summary>How long a minute of the match lasts on screen.</summary>
    public IReadOnlyList<Choice> Speeds { get; } =
    [
        new(1200, "Slow", "A minute every 1.2 seconds."),
        new(500, "Normal", "A minute every half second."),
        new(120, "Fast", "The whole match in about ten seconds."),
    ];

    public IReadOnlyList<Choice> Formations { get; } = TacticsViewModel.AllFormations;
    public IReadOnlyList<Choice> Pressings { get; } = TacticsViewModel.AllPressings;
    public IReadOnlyList<Choice> Tempos { get; } = TacticsViewModel.AllTempos;
    public IReadOnlyList<Choice> Lines { get; } = TacticsViewModel.AllLines;

    public ObservableCollection<CommentaryLine> Commentary { get; } = [];
    public ObservableCollection<MatchStatRow> Stats { get; } = [];
    public ObservableCollection<PitchPlayer> OnPitch { get; } = [];
    public ObservableCollection<string> HomeTeam { get; } = [];
    public ObservableCollection<string> AwayTeam { get; } = [];
    public ObservableCollection<Choice> OffChoices { get; } = [];
    public ObservableCollection<Choice> OnChoices { get; } = [];

    /// <summary>What the page shows: <c>none</c>, <c>ready</c> (kick-off is waiting), <c>live</c> or <c>last</c> (your last match).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsReady), nameof(IsLive), nameof(ShowsMatch), nameof(IsNone))]
    public partial string Mode { get; set; } = "none";
    public bool IsNone => Mode == "none";
    public bool IsReady => Mode == "ready";
    public bool IsLive => Mode == "live";
    /// <summary>A scoreboard is on screen (live or your last match).</summary>
    public bool ShowsMatch => Mode is "live" or "last";

    [ObservableProperty] public partial string Headline { get; set; } = "";
    [ObservableProperty] public partial string Detail { get; set; } = "";
    [ObservableProperty] public partial string HomeName { get; set; } = "";
    [ObservableProperty] public partial string AwayName { get; set; } = "";
    [ObservableProperty] public partial string Score { get; set; } = "";
    [ObservableProperty] public partial string Clock { get; set; } = "";
    [ObservableProperty] public partial string SubsText { get; set; } = "";
    [ObservableProperty] public partial string CurrentTactic { get; set; } = "";

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(PauseCommand)), NotifyPropertyChangedFor(nameof(PauseText))]
    public partial bool IsRunning { get; set; }
    public string PauseText => IsRunning ? "Pause" : "Resume";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IntervalMs))] public partial Choice? PickedSpeed { get; set; }
    /// <summary>Milliseconds between minutes.</summary>
    public int IntervalMs => PickedSpeed?.Value ?? 500;

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SubstituteCommand))] public partial Choice? PickedOff { get; set; }
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SubstituteCommand))] public partial Choice? PickedOn { get; set; }
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SubstituteCommand))] public partial bool CanSubstitute { get; set; }

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ApplyTacticCommand))] public partial Choice? PickedFormation { get; set; }
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ApplyTacticCommand))] public partial Choice? PickedPressing { get; set; }
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ApplyTacticCommand))] public partial Choice? PickedTempo { get; set; }
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ApplyTacticCommand))] public partial Choice? PickedLine { get; set; }

    /// <summary>The live match, while one is on (tests read it).</summary>
    public LiveMatch? Live => _live;

    public override void Refresh(World world)
    {
        _world = world;
        if (_live is not null) return; // the world does not change while a match is live
        Commentary.Clear();
        Stats.Clear();
        OnPitch.Clear();
        HomeTeam.Clear();
        AwayTeam.Clear();
        IsRunning = false;

        if (LiveMatch.Open(world) is { } today)
        {
            Mode = "ready";
            HomeName = today.Home.Name;
            AwayName = today.Away.Name;
            Headline = $"Today: {today.Home.Name} v {today.Away.Name}";
            Detail = $"{world.Competition(today.Fixture.Competition).Name}, round {today.Fixture.Round}. " +
                     "Kick off to watch it live, or get the result straight away. Your line-up and tactic can still be changed first.";
            foreach (var p in today.Engine.Sheet(0).Starters) HomeTeam.Add(Line(p));
            foreach (var p in today.Engine.Sheet(1).Starters) AwayTeam.Add(Line(p));
            return;
        }
        if (LastMatch(world) is { Result: { } result } last)
        {
            Mode = "last";
            HomeName = world.Club(last.Home).Name;
            AwayName = world.Club(last.Away).Name;
            Score = $"{last.HomeGoals} - {last.AwayGoals}";
            Clock = "Full-time";
            Headline = $"Last match, {Format.ShortDate(last.Date)}";
            Detail = NextMatchText(world);
            int h = 0, a = 0;
            foreach (var e in result.Events) AddCommentary(e, result, ref h, ref a);
            ShowStats(result.Events);
            return;
        }
        Mode = "none";
        Headline = world.Career?.Club is null ? "You are not managing a club." : "No match played yet this season.";
        Detail = world.Career?.Club is null ? "Matches appear here once you have a club." : NextMatchText(world);
    }

    static string Line(Player p) => $"{p.Position}  {p.Name}";

    static Fixture? LastMatch(World w)
        => w.Career?.Club is { } club
            ? w.Fixtures.Where(f => f.Played && (f.Home == club || f.Away == club)).OrderByDescending(f => f.Date).FirstOrDefault()
            : null;

    static string NextMatchText(World w)
    {
        if (w.Career?.Club is not { } club) return "";
        var next = w.Fixtures.Where(f => !f.Played && (f.Home == club || f.Away == club)).OrderBy(f => f.Date).FirstOrDefault();
        if (next is null) return "No more matches this season.";
        bool home = next.Home == club;
        return $"Next: {w.Club(home ? next.Away : next.Home).Name} ({(home ? "home" : "away")}), {Format.Date(next.Date)}.";
    }

    // ---------------------------------------------------------------- playing

    bool CanStart() => IsReady && !Shell.IsBusy;

    /// <summary>Start the live match (the kick-off step plays at once).</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    void KickOff()
    {
        if (_world is null || LiveMatch.Open(_world) is not { } live) return;
        _live = live;
        _liveResult = live.Result();
        Shell.IsMatchLive = true;
        Commentary.Clear();
        Feedback = null;
        var tactic = live.Engine.TacticOf(live.PlayerSide);
        PickedFormation = Formations.First(c => c.Value == (int)tactic.Formation);
        PickedPressing = Pressings.First(c => c.Value == (int)tactic.Pressing);
        PickedTempo = Tempos.First(c => c.Value == (int)tactic.Tempo);
        PickedLine = Lines.First(c => c.Value == (int)tactic.Line);
        PickedSpeed ??= Speeds[1];
        Mode = "live";
        Headline = $"{live.Home.Name} v {live.Away.Name}";
        Detail = "Changes you make apply from the next minute.";
        Show(live.Step());
        IsRunning = true;
    }

    /// <summary>Play the match without watching it.</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    async Task InstantResult() => await Act(new PlayMatch());

    /// <summary>Play the next minute, if the match is running. At the final whistle the match is played into the world.</summary>
    public async Task Tick()
    {
        if (_live is not { } live || !IsRunning) return;
        Show(live.Step());
        if (live.IsOver) await Complete();
    }

    bool CanPause() => _live is not null;

    [RelayCommand(CanExecute = nameof(CanPause))]
    void Pause() => IsRunning = !IsRunning;

    /// <summary>Play the rest of the match at once.</summary>
    [RelayCommand(CanExecute = nameof(CanPause))]
    async Task SkipToEnd()
    {
        if (_live is not { } live) return;
        while (!live.IsOver) Show(live.Step());
        await Complete();
    }

    bool CanSub() => _live is not null && CanSubstitute && PickedOff is not null && PickedOn is not null;

    [RelayCommand(CanExecute = nameof(CanSub))]
    void Substitute()
    {
        if (_live is not { } live || PickedOff is not { } off || PickedOn is not { } on) return;
        bool ok = live.Substitute(new PersonId(off.Value), new PersonId(on.Value));
        Feedback = ok ? $"{on.Name} will replace {off.Name} at the next stoppage." : "That substitution is not possible now.";
        FeedbackKind = ok ? "good" : "bad";
        if (ok) PickedOn = null;
    }

    bool CanApplyTactic() => _live is not null && PickedFormation is not null && PickedPressing is not null && PickedTempo is not null && PickedLine is not null;

    [RelayCommand(CanExecute = nameof(CanApplyTactic))]
    void ApplyTactic()
    {
        if (_live is not { } live) return;
        var t = new Tactic((Formation)PickedFormation!.Value, (Pressing)PickedPressing!.Value, (Tempo)PickedTempo!.Value, (DefensiveLine)PickedLine!.Value);
        bool ok = live.ChangeTactic(t);
        Feedback = ok ? $"From the next minute: {Describe(t)}." : "That is the tactic already in use.";
        FeedbackKind = ok ? "good" : "info";
    }

    static string Describe(Tactic t)
        => $"{TacticsViewModel.AllFormations.First(c => c.Value == (int)t.Formation).Name}, {t.Pressing} press, {t.Tempo} tempo, {t.Line} line";

    /// <summary>The final whistle: send the match, with every change made, to be played into the world.</summary>
    async Task Complete()
    {
        IsRunning = false;
        var live = _live!;
        var orders = live.Orders.ToList();
        Shell.IsMatchLive = false;
        var result = await Shell.Execute(new PlayMatch(orders.Count == 0 ? null : orders));
        _live = null;
        _liveResult = null;
        PauseCommand.NotifyCanExecuteChanged();
        SkipToEndCommand.NotifyCanExecuteChanged();
        if (_world is { } w) Refresh(w);
        Feedback = result.Message;
        FeedbackKind = result.Ok ? "good" : "bad";
    }

    void Show(IReadOnlyList<MatchEvent> step)
    {
        var live = _live!;
        int h = live.HomeGoals, a = live.AwayGoals;
        // Goals in this step were already counted: rewind so each goal line shows the score it made.
        foreach (var e in step) if (e.Kind == MatchEventKind.Goal) { if (e.Side == 0) h--; else a--; }
        foreach (var e in step) AddCommentary(e, _liveResult!, ref h, ref a);
        Score = $"{live.HomeGoals} - {live.AwayGoals}";
        Clock = live.IsOver ? "Full-time" : live.Clock;
        ShowStats(live.Events);
        ShowPitch(live);
        PauseCommand.NotifyCanExecuteChanged();
        SkipToEndCommand.NotifyCanExecuteChanged();
    }

    void AddCommentary(MatchEvent e, MatchResult r, ref int h, ref int a)
    {
        if (e.Kind == MatchEventKind.Goal) { if (e.Side == 0) h++; else a++; }
        var w = _world!;
        var text = Clubhouse.Core.Match.Commentary.Line(e, r, w.PersonName, c => w.Club(c).Name, h, a);
        if (text is null) return;
        string kind = e.Kind switch
        {
            MatchEventKind.Goal => "goal",
            MatchEventKind.YellowCard => "warn",
            MatchEventKind.SecondYellow or MatchEventKind.RedCard => "bad",
            MatchEventKind.Injury => "bad",
            MatchEventKind.Substitution or MatchEventKind.TacticChange => "info",
            _ => "plain",
        };
        Commentary.Insert(0, new CommentaryLine(e.Clock, text, kind)); // newest first
    }

    void ShowStats(IReadOnlyList<MatchEvent> events)
    {
        var (home, away) = MatchStats.From(events);
        Stats.Clear();
        static double Share(double h, double a) => h + a <= 0 ? 0.5 : h / (h + a);
        Stats.Add(new("Possession", $"{home.Possession:0}%", $"{away.Possession:0}%", home.Possession / 100.0));
        Stats.Add(new("Shots", $"{home.Shots}", $"{away.Shots}", Share(home.Shots, away.Shots)));
        Stats.Add(new("On target", $"{home.OnTarget}", $"{away.OnTarget}", Share(home.OnTarget, away.OnTarget)));
        Stats.Add(new("Expected goals", $"{home.Xg:0.0}", $"{away.Xg:0.0}", Share(home.Xg, away.Xg)));
        Stats.Add(new("Fouls", $"{home.Fouls}", $"{away.Fouls}", Share(home.Fouls, away.Fouls)));
        Stats.Add(new("Cards", $"{home.Yellows}/{home.Reds}", $"{away.Yellows}/{away.Reds}", Share(home.Yellows + home.Reds, away.Yellows + away.Reds)));
    }

    void ShowPitch(LiveMatch live)
    {
        var engine = live.Engine;
        int side = live.PlayerSide;
        var players = engine.Players(side);
        OnPitch.Clear();
        foreach (var (p, slot, fit) in players)
            OnPitch.Add(new PitchPlayer(p.Name, slot.ToString(), (int)Math.Round(fit), slot != p.Position));
        SubsText = $"Substitutes: {engine.SubsUsed(side)} of {engine.MaxSubs} used.";
        CurrentTactic = Describe(engine.TacticOf(side));
        CanSubstitute = engine.CanSubstitute(side);

        // Rebuild the pickers only when someone has come on or gone off, so a choice being made is kept.
        var bench = engine.Bench(side);
        string key = string.Join(',', players.Select(p => p.Player.Id.Value)) + "|" + string.Join(',', bench.Select(p => p.Id.Value));
        if (key == _pitchKey) return;
        _pitchKey = key;
        int? off = PickedOff?.Value, on = PickedOn?.Value;
        OffChoices.Clear();
        foreach (var (p, slot, _) in players.Where(x => x.Slot != Position.GK || bench.Any(b => b.Position == Position.GK)))
            OffChoices.Add(new Choice(p.Id.Value, $"{p.Name} ({slot})"));
        OnChoices.Clear();
        foreach (var p in bench) OnChoices.Add(new Choice(p.Id.Value, $"{p.Name} ({p.Position})"));
        PickedOff = OffChoices.FirstOrDefault(c => c.Value == off);
        PickedOn = OnChoices.FirstOrDefault(c => c.Value == on);
    }
}
