using Clubhouse.App;
using Clubhouse.Core.Careers;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Match;
using Clubhouse.Core.Random;
using Clubhouse.Core.Sessions;
using Clubhouse.Core.Simulation;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Slice S3c: the live match (engine steps, orders, the split day, PlayMatch) and saving from a snapshot.</summary>
public class MatchCentreTests
{
    // ---------------------------------------------------------------- helpers

    /// <summary>A career in the second tier, continued (stopping for matches) to kick-off of its first match.</summary>
    static (GameSession Session, ContinueResult Stop, List<JournalEntry> Journal) ToKickOff(ulong seed)
    {
        var w = WorldGenerator.Generate(seed);
        var s = new GameSession(w);
        var journal = new List<JournalEntry>();
        s.CommandRecorded += journal.Add;
        s.Execute(new StartCareer(w.Competitions[1].Clubs[0].Value));
        return (s, NextKickOff(s), journal);
    }

    static ContinueResult NextKickOff(GameSession s)
    {
        for (int i = 0; i < 40; i++)
            if (s.Continue(60, stopForMatches: true) is { Match: not null } r) return r;
        throw new InvalidOperationException("No match in 40 stops.");
    }

    /// <summary>Watch the waiting match: 50 steps, a substitution and a tactic change, then to the final whistle.</summary>
    static LiveMatch PlayLive(World w)
    {
        var live = LiveMatch.Open(w)!;
        while (live.Engine.Tick < 50) live.Step();
        int side = live.PlayerSide;
        var off = live.Engine.Players(side).Last(p => p.Slot != Position.GK).Player.Id;
        var on = live.Engine.Bench(side).First(p => p.Position != Position.GK).Id;
        Assert.True(live.Substitute(off, on));
        var t = live.Engine.TacticOf(side);
        Assert.False(live.ChangeTactic(t));
        Assert.True(live.ChangeTactic(t with { Pressing = t.Pressing == Pressing.High ? Pressing.Low : Pressing.High }));
        live.Finish();
        Assert.False(live.ChangeTactic(t));
        return live;
    }

    static List<JournalEntry> ThroughJson(IEnumerable<JournalEntry> entries) => [.. entries.Select(e => JournalEntry.FromJson(e.ToJson()))];

    // ---------------------------------------------------------------- the engine

    [Fact(DisplayName = "S3c Stepping the engine minute by minute plays the same match as playing it instantly")]
    public void Steps_equal_instant()
    {
        var (w, _) = TestWorlds.New();
        TeamSheet H() => Selection.Pick(w, w.Clubs[4], w.Date);
        TeamSheet A() => Selection.Pick(w, w.Clubs[5], w.Date);
        var instant = new MatchEngine(H(), A(), Rng.For(7, "m", 3)).SimulateInstant();

        var stepped = new MatchEngine(H(), A(), Rng.For(7, "m", 3));
        var events = new List<MatchEvent>();
        while (!stepped.IsFinished) stepped.Step(events);
        Assert.Equal(instant.Events, events);
        Assert.Equal(MatchEventKind.KickOff, events[0].Kind);
        Assert.Equal(MatchEventKind.FullTime, events[^1].Kind);
        Assert.Throws<InvalidOperationException>(() => stepped.Step(events));
        Assert.False(stepped.CanSubstitute(0));
        Assert.False(stepped.Substitute(0, H().Starters[5].Id, H().Bench[0].Id));
    }

    [Fact(DisplayName = "S3c An order scheduled at a step plays exactly as the same order given live at that step")]
    public void Scheduled_orders_replay_live_ones()
    {
        var (w, _) = TestWorlds.New();
        var home = Selection.Pick(w, w.Clubs[0], w.Date);
        var away = Selection.Pick(w, w.Clubs[1], w.Date);
        var tactic = new Tactic(Formation.F433, Pressing.High, Tempo.Fast, DefensiveLine.High);

        var live = new MatchEngine(home, away, Rng.For(3, "orders"), homeAutoSubs: false);
        var liveEvents = new List<MatchEvent>();
        var orders = new List<MatchOrder>();
        while (!live.IsFinished)
        {
            if (live.Tick == 30)
            {
                var off = live.Players(0).Last(p => p.Slot != Position.GK).Player.Id;
                var on = live.Bench(0).First(p => p.Position != Position.GK).Id;
                Assert.True(live.CanSubstitute(0));
                Assert.True(live.Substitute(0, off, on));
                Assert.False(live.Substitute(0, off, new PersonId(-1)));  // nobody of that id on the bench
                orders.Add(MatchOrder.Sub(live.Tick, off.Value, on.Value));
                live.ChangeTactic(0, tactic);
                orders.Add(MatchOrder.Change(live.Tick, tactic));
            }
            live.Step(liveEvents);
        }

        var replay = new MatchEngine(home, away, Rng.For(3, "orders"), homeAutoSubs: false);
        foreach (var o in orders) replay.Schedule(0, o);
        Assert.Equal(liveEvents, replay.SimulateInstant().Events);
        var sub = Assert.Single(liveEvents, e => e.Kind == MatchEventKind.Substitution && e.Side == 0);
        Assert.Equal("manager's decision", sub.Detail);
        Assert.Single(liveEvents, e => e.Kind == MatchEventKind.TacticChange && e.Side == 0);
        Assert.Equal(tactic, live.TacticOf(0));
        Assert.Equal(1, live.SubsUsed(0));
    }

    [Fact(DisplayName = "S3c A scheduled substitution that is no longer possible when its step comes is skipped")]
    public void Impossible_orders_are_skipped()
    {
        var (w, _) = TestWorlds.New();
        var home = Selection.Pick(w, w.Clubs[0], w.Date);
        var engine = new MatchEngine(home, Selection.Pick(w, w.Clubs[1], w.Date), Rng.For(4, "skip"), homeAutoSubs: false);
        // Someone on the bench for someone who is not playing, and a player who is not in the squad at all
        engine.Schedule(0, MatchOrder.Sub(10, home.Bench[0].Id.Value, home.Bench[1].Id.Value));
        engine.Schedule(0, MatchOrder.Sub(11, home.Starters[3].Id.Value, -5));
        var r = engine.SimulateInstant();
        Assert.DoesNotContain(r.Events, e => e.Kind == MatchEventKind.Substitution && e.Side == 0);
    }

    // ---------------------------------------------------------------- the split day and PlayMatch

    [Fact(DisplayName = "S3c Continue stops at kick-off; the live match changes nothing, and PlayMatch plays that very match into the world")]
    public void Live_match_is_the_played_match()
    {
        var (s, stop, journal) = ToKickOff(41);
        var w = s.World;
        var f = stop.Match!;
        Assert.True(w.MatchesPending);
        Assert.Equal(w.Date, f.Date);
        Assert.False(f.Played);
        Assert.Contains("Match day:", stop.Reason, StringComparison.Ordinal);
        Assert.Same(f, GameSimulator.PlayerFixtureToday(w));
        var date = w.Date;
        ulong before = w.ComputeHash();

        var live = PlayLive(w);
        Assert.Equal(before, w.ComputeHash());
        Assert.Equal(2, live.Orders.Count);
        Assert.True(live.IsOver);
        Assert.Equal(live.Fixture, f);

        var result = s.Execute(new PlayMatch(live.Orders));
        Assert.True(result.Ok, result.Message);
        Assert.StartsWith("Full-time:", result.Message, StringComparison.Ordinal);
        Assert.True(f.Played);
        Assert.False(w.MatchesPending);
        Assert.Equal(date, w.Date);
        Assert.Equal(live.Events, f.Result!.Events);
        Assert.Equal((live.HomeGoals, live.AwayGoals), (f.HomeGoals, f.AwayGoals));
        Assert.Contains(f.Result.Events, e => e.Kind == MatchEventKind.TacticChange && e.Side == live.PlayerSide);

        // The journal, through its JSON, replays to the same world
        ulong final = w.ComputeHash();
        var again = new GameSession(WorldGenerator.Generate(41));
        again.Replay(ThroughJson(journal));
        Assert.Equal(final, again.World.ComputeHash());
    }

    [Fact(DisplayName = "S3c A match left waiting is played by the next day-moving command; PlayMatch with nothing waiting fails")]
    public void Waiting_match_is_played_by_the_next_command()
    {
        var (s, stop, _) = ToKickOff(43);
        var w = s.World;
        var date = w.Date;
        s.Execute(new AdvanceDays(1));
        Assert.True(stop.Match!.Played);
        Assert.Equal(date.AddDays(1), w.Date);
        Assert.False(w.MatchesPending);
        Assert.False(s.Execute(new PlayMatch()).Ok);
        Assert.Null(LiveMatch.Open(w));

        var next = NextKickOff(s).Match!;
        var r = s.Continue(1);                       // plain Continue plays it first
        Assert.True(next.Played);
        Assert.Null(r.Match);
        Assert.Throws<InvalidOperationException>(() => s.Simulator.FinishDay());

        var third = NextKickOff(s).Match!;
        Assert.Throws<InvalidOperationException>(() => s.Simulator.BeginDay());
        s.Simulator.AdvanceTo(w.Date);               // finishing the day is enough to reach today
        Assert.True(third.Played);
    }

    [Fact(DisplayName = "S3c Choosing the team writes nothing; picking it plays the same eleven and logs it")]
    public void Choose_team_is_read_only()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        Delegates.SetDelegation(w, Department.FirstTeam, DelegationMode.Manual);
        ulong before = w.ComputeHash();
        int inbox = w.Career!.Inbox.Count;
        var (sheet, record) = Delegates.ChooseTeam(w, club, w.Date);
        Assert.NotNull(record);
        Assert.Equal(before, w.ComputeHash());
        var picked = Delegates.PickTeam(w, club, w.Date);   // no line-up set: the assistant's pick, with a note
        Assert.Equal(sheet.Starters, picked.Starters);
        Assert.Equal(inbox + 1, w.Career.Inbox.Count);
        Assert.Null(Delegates.ChooseTeam(w, w.Clubs[0], w.Date).Record);
    }

    [Fact(DisplayName = "S3c A day saved before kick-off loads with its match waiting, and plays on the same")]
    public void Saved_before_kick_off()
    {
        using var dir = new TempDir();
        var (s, _, _) = ToKickOff(45);
        var w = s.World;
        SaveFile.Write(w, dir.File("kickoff.db"), "k", DateTime.UnixEpoch);
        var (loaded, _) = SaveFile.Read(dir.File("kickoff.db"));
        Assert.True(loaded.MatchesPending);
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());

        var orders = PlayLive(w).Orders;
        var other = new GameSession(loaded);
        var watched = PlayLive(loaded);
        Assert.Equal(orders, watched.Orders);
        s.Execute(new PlayMatch(orders));
        other.Execute(new PlayMatch(watched.Orders));
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
    }

    [Fact(DisplayName = "S3c An autosave is asked for at kick-off of the player's match, once")]
    public void Autosave_at_kick_off()
    {
        var w = WorldGenerator.Generate(47);
        var s = new GameSession(w);
        var due = new List<bool>();
        s.AutosaveDue += x => due.Add(x.MatchesPending);
        s.Execute(new StartCareer(w.Competitions[1].Clubs[0].Value));
        NextKickOff(s);
        Assert.True(due[^1]);
        int count = due.Count;
        s.Execute(new MarkRead(-1));                  // a command that does not move time
        Assert.Equal(count, due.Count);
    }

    // ---------------------------------------------------------------- saving from a snapshot

    [Fact(DisplayName = "S3c A snapshot keeps the world as it was: play on, then write it, and it loads to the snapshot")]
    public void Snapshot_is_a_copy()
    {
        using var dir = new TempDir();
        var (w, sim) = TestWorlds.New(51);
        var timings = new SaveTimings();
        using var snap = SaveFile.Snapshot(w, "snap", DateTime.UnixEpoch, timings);
        ulong then = w.ComputeHash();
        sim.AdvanceDays(5);
        Assert.NotEqual(then, w.ComputeHash());
        var meta = SaveFile.Commit(snap, dir.File("snap.db"));
        Assert.Equal(then, meta.WorldHash);
        Assert.Equal(then, SaveFile.Read(dir.File("snap.db")).World.ComputeHash());
        Assert.True(timings.Snapshot > 0 && timings.Total >= timings.Snapshot);
        Assert.Contains("background", timings.ToString(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "S3c Saving in the background: play goes on, both journals get the commands, and each replays to the same world")]
    public async Task Background_save_and_two_journals()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        var game = SavedGame.New(store, "Snapshot", WorldGenerator.Generate(53));
        game.AutosaveEnabled = false;
        var s = game.Session;
        s.Execute(new StartCareer(s.World.Competitions[2].Clubs[1].Value));
        s.Execute(new AdvanceDays(3));
        string oldJournal = game.JournalPath;
        string id = game.Career.Id;

        using var gate = new ManualResetEventSlim();
        game.BeforeSwap = () => gate.Wait(TimeSpan.FromSeconds(30));
        var saving = game.BeginSave("snap");
        ulong atSnapshot = s.World.ComputeHash();
        s.Execute(new AdvanceDays(4));
        s.Execute(new SetTactic(Formation.F532, Pressing.Low, Tempo.Slow, DefensiveLine.Deep));
        Assert.Equal(oldJournal, game.JournalPath);  // not on disk yet
        Assert.Empty(store.Recover(id).DeletedTemporaryFiles);
        gate.Set();
        var meta = await saving;
        Assert.Equal(atSnapshot, meta.WorldHash);
        Assert.Equal(meta.SaveId, game.BaseSave.SaveId);
        string newJournal = game.JournalPath;
        Assert.NotEqual(oldJournal, newJournal);
        ulong now = s.World.ComputeHash();
        game.Dispose();

        var (fromStart, _) = store.Load(id, SavedGame.StartSlot);
        new GameSession(fromStart).Replay(SavedGame.ReadJournal(oldJournal));
        Assert.Equal(now, fromStart.ComputeHash());
        var (fromSnap, _) = store.Load(id, "manual-snap");
        Assert.Equal(atSnapshot, fromSnap.ComputeHash());
        new GameSession(fromSnap).Replay(SavedGame.ReadJournal(newJournal));
        Assert.Equal(now, fromSnap.ComputeHash());
    }

    [Fact(DisplayName = "S3c While an autosave is being written, recovery leaves its slot alone and the next autosave picks another")]
    public async Task Slot_being_written_is_left_alone()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        using var game = SavedGame.New(store, "Busy slot", WorldGenerator.Generate(55));
        using var gate = new ManualResetEventSlim();
        game.BeforeSwap = () => gate.Wait(TimeSpan.FromSeconds(30));
        var writing = game.BeginAutosave();
        string tmp = store.SlotPath(game.Career.Id, "autosave-1") + ".tmp";
        for (int i = 0; i < 500 && !File.Exists(tmp); i++) await Task.Delay(10);
        Assert.True(File.Exists(tmp));
        Assert.Equal("autosave-2", store.NextAutosaveSlot(game.Career.Id));
        Assert.Empty(store.Recover(game.Career.Id).DeletedTemporaryFiles);
        Assert.True(File.Exists(tmp));
        gate.Set();
        Assert.NotNull(await writing);
        await game.WhenSaved();
        Assert.False(File.Exists(tmp));
    }

    [Fact(DisplayName = "S3c A background save that fails deletes its journal; the old save and journal still replay, and autosave failures are reported")]
    public async Task Failed_background_save()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        var game = SavedGame.New(store, "Failing", WorldGenerator.Generate(57));
        var s = game.Session;
        s.Execute(new StartCareer(null));
        string journal = game.JournalPath;
        string? reported = null;
        game.AutosaveFailed += e => reported = e;
        game.BeforeSwap = () => throw new IOException("The disk is full.");

        await Assert.ThrowsAsync<IOException>(() => game.BeginSave("full"));
        Assert.Throws<ArgumentException>(() => { _ = game.BeginSave(new string('x', 80)); });   // refused before any snapshot
        Assert.Null(await game.BeginAutosave());
        Assert.Equal("The disk is full.", game.LastAutosaveError);
        Assert.Equal("The disk is full.", reported);
        Assert.Equal(journal, game.JournalPath);
        Assert.Single(Directory.GetFiles(store.LogsDir(game.Career.Id)));

        // Play on, then a save that works: the start save and its journal reach that point, the autosave and its journal the end
        s.Execute(new AdvanceDays(2));
        ulong atAutosave = s.World.ComputeHash();
        game.BeforeSwap = null;
        var autosave = game.Autosave();
        Assert.NotNull(autosave);
        Assert.Null(game.LastAutosaveError);
        s.Execute(new AdvanceDays(3));
        ulong now = s.World.ComputeHash();
        string latest = game.JournalPath;
        game.Dispose();
        var (world, _) = store.Load(game.Career.Id, SavedGame.StartSlot);
        new GameSession(world).Replay(SavedGame.ReadJournal(journal));
        Assert.Equal(atAutosave, world.ComputeHash());
        var (later, _) = store.Load(game.Career.Id, "autosave-1");
        new GameSession(later).Replay(SavedGame.ReadJournal(latest));
        Assert.Equal(now, later.ComputeHash());
    }

    // ---------------------------------------------------------------- the match centre screen

    /// <summary>Press Continue until the match centre shows a kick-off.</summary>
    static async Task ContinueToKickOff(ShellViewModel shell)
    {
        for (int i = 0; i < 40 && !shell.MatchCentre.IsReady; i++)
        {
            await shell.ContinueCommand.ExecuteAsync(null);
            await AppTests.Idle(shell);
        }
        Assert.True(shell.MatchCentre.IsReady);
        Assert.Same(shell.MatchCentre, shell.SelectedPage);
    }

    [Fact(DisplayName = "S3c Match centre: watch the match live with a substitution and a tactic change; the world gets the same match and the journal replays")]
    public async Task Match_centre_live()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        using var worker = new GameWorker();
        var (shell, game) = await AppTests.NewCareer(store, worker);
        var mc = shell.MatchCentre;
        Assert.Equal("none", mc.Mode);
        Assert.Contains("No match played yet", mc.Headline, StringComparison.Ordinal);

        await ContinueToKickOff(shell);
        Assert.Equal(11, mc.HomeTeam.Count);
        Assert.Equal(11, mc.AwayTeam.Count);
        Assert.StartsWith("Kick-off:", shell.ContinueHint, StringComparison.Ordinal);

        // Continue from another page goes back to the waiting match without playing it
        shell.SelectedPage = shell.Home;
        await shell.ContinueCommand.ExecuteAsync(null);
        Assert.Same(mc, shell.SelectedPage);
        Assert.True(mc.IsReady);
        Assert.Contains("waiting", shell.Status, StringComparison.Ordinal);

        // Kick off: everything else waits until the final whistle
        Assert.True(mc.KickOffCommand.CanExecute(null));
        mc.KickOffCommand.Execute(null);
        var live = mc.Live!;
        Assert.True(mc.IsLive);
        Assert.True(shell.IsMatchLive);
        Assert.True(shell.IsLocked);
        Assert.False(shell.SaveCommand.CanExecute(null));
        Assert.False(mc.KickOffCommand.CanExecute(null));
        shell.SelectedPage = shell.Squad;
        Assert.False(shell.PageEnabled);
        shell.SelectedPage = mc;
        Assert.True(shell.PageEnabled);
        Assert.False((await shell.Execute(new SetTactic(Formation.F442, Pressing.Low, Tempo.Slow, DefensiveLine.Deep))).Ok);

        for (int i = 0; i < 40; i++) await mc.Tick();
        Assert.NotEmpty(mc.Commentary);
        Assert.Equal(6, mc.Stats.Count);
        Assert.Equal(11, mc.OnPitch.Count);
        Assert.Contains("of 5 used", mc.SubsText, StringComparison.Ordinal);

        mc.PauseCommand.Execute(null);
        Assert.Equal("Resume", mc.PauseText);
        int tick = live.Engine.Tick;
        await mc.Tick();
        Assert.Equal(tick, live.Engine.Tick);
        mc.PauseCommand.Execute(null);
        Assert.Equal("Pause", mc.PauseText);

        mc.PickedOff = mc.OffChoices[^1];
        mc.PickedOn = mc.OnChoices[0];
        Assert.True(mc.SubstituteCommand.CanExecute(null));
        mc.SubstituteCommand.Execute(null);
        Assert.Equal("good", mc.FeedbackKind);
        mc.ApplyTacticCommand.Execute(null);          // nothing changed yet
        Assert.Equal("info", mc.FeedbackKind);
        mc.PickedTempo = mc.Tempos.First(t => t != mc.PickedTempo);
        mc.ApplyTacticCommand.Execute(null);
        Assert.Equal("good", mc.FeedbackKind);
        await mc.Tick();
        mc.PickedSpeed = mc.Speeds[2];
        Assert.Equal(120, mc.IntervalMs);

        await mc.SkipToEndCommand.ExecuteAsync(null);
        await AppTests.Idle(shell);
        Assert.False(shell.IsMatchLive);
        Assert.Null(mc.Live);
        Assert.Equal("last", mc.Mode);
        Assert.Equal("Full-time", mc.Clock);
        Assert.StartsWith("Full-time:", mc.Feedback, StringComparison.Ordinal);
        Assert.True(live.Fixture.Played);
        Assert.Equal(live.Events, live.Fixture.Result!.Events);
        Assert.Equal(live.Events.Count(e => Commentary.Line(e, live.Result(), _ => "", _ => "", 0, 0) is not null), mc.Commentary.Count);

        // The journal holds the match with both changes, and the career replays to the same world
        ulong final = shell.World.ComputeHash();
        string journal = game.JournalPath, careerId = game.Career.Id;
        shell.Dispose();
        var entries = SavedGame.ReadJournal(journal).ToList();
        var play = (PlayMatch)Assert.Single(entries, e => e.Command is PlayMatch).Command;
        Assert.Equal(2, play.Orders!.Count);
        var (world, _) = store.Load(careerId, SavedGame.StartSlot);
        new GameSession(world).Replay(entries);
        Assert.Equal(final, world.ComputeHash());
    }

    [Fact(DisplayName = "S3c Match centre: take the instant result, or press Continue again on the match centre to play on")]
    public async Task Match_centre_instant()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        using var worker = new GameWorker();
        var (shell, game) = await AppTests.NewCareer(store, worker);
        using var _ = shell;
        var mc = shell.MatchCentre;

        await ContinueToKickOff(shell);
        var first = GameSimulator.PlayerFixtureToday(shell.World)!;
        await mc.InstantResultCommand.ExecuteAsync(null);
        Assert.True(first.Played);
        Assert.Equal("last", mc.Mode);
        Assert.StartsWith("Full-time:", mc.Feedback, StringComparison.Ordinal);
        Assert.Contains("Next:", mc.Detail, StringComparison.Ordinal);

        await ContinueToKickOff(shell);
        var second = GameSimulator.PlayerFixtureToday(shell.World)!;
        await shell.ContinueCommand.ExecuteAsync(null);   // already on the match centre: take the result, carry on
        await AppTests.Idle(shell);
        Assert.True(second.Played);

        // A background save from the shell, and one with a name too long to be a file name
        shell.SaveName = "after the match";
        await shell.SaveCommand.ExecuteAsync(null);
        Assert.StartsWith("Saved as \"after-the-match\"", shell.Status, StringComparison.Ordinal);
        shell.SaveName = new string('a', 80);
        await shell.SaveCommand.ExecuteAsync(null);
        Assert.StartsWith("Not saved:", shell.Status, StringComparison.Ordinal);

        // A failed autosave reaches the status bar
        game.BeforeSwap = () => throw new IOException("No room.");
        await await worker.Run(() => game.BeginAutosave());
        Assert.Equal("Autosave failed: No room.", shell.Status);
        game.BeforeSwap = () => throw new UnauthorizedAccessException("Read-only.");
        shell.SaveName = "locked";
        await shell.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Not saved: Read-only.", shell.Status);
    }

    [Fact(DisplayName = "S3c Match centre while out of work says so")]
    public void Match_centre_out_of_work()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        using var worker = new GameWorker();
        var game = SavedGame.New(store, "Unemployed", WorldGenerator.Generate(59));
        game.Session.Execute(new StartCareer(null));
        using var shell = new ShellViewModel(game, worker, new ImmediateDispatcher(), () => { });
        Assert.Equal("none", shell.MatchCentre.Mode);
        Assert.True(shell.MatchCentre.IsNone);
        Assert.Equal("You are not managing a club.", shell.MatchCentre.Headline);
        Assert.False(shell.MatchCentre.KickOffCommand.CanExecute(null));
    }
}
