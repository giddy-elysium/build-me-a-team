using Clubhouse.App;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Slice S3a: the desktop app's view-models, driven the way the window drives them.</summary>
public class AppTests
{
    /// <summary>Counts what the worker posts to the UI thread, and runs it at once.</summary>
    sealed class RecordingDispatcher : IUiDispatcher
    {
        public int Posts;
        public void Post(Action action)
        {
            Interlocked.Increment(ref Posts);
            action();
        }
    }

    /// <summary>Wait for fire-and-forget commands (such as marking an opened item read) to finish.</summary>
    static async Task Idle(ShellViewModel shell)
    {
        for (int i = 0; i < 1000 && shell.IsBusy; i++) await Task.Delay(10);
        Assert.False(shell.IsBusy);
    }

    static async Task<(ShellViewModel Shell, SavedGame Game)> NewCareer(CareerStore store, GameWorker worker, IUiDispatcher? ui = null)
    {
        SavedGame? opened = null;
        var start = new StartViewModel(store, worker, g => opened = g) { CareerName = "App test", Seed = 4242 };
        Assert.Equal(2, start.SelectedDivision!.Tier);
        var club = start.SelectedDivision.Clubs[3];
        start.SelectedClub = club;
        await start.StartCareerCommand.ExecuteAsync(null);
        Assert.Null(start.Error);
        Assert.NotNull(opened);
        opened.AutosaveEnabled = false;   // keep one journal from the start save, so the whole career replays
        var shell = new ShellViewModel(opened, worker, ui ?? new ImmediateDispatcher(), () => { });
        Assert.Equal(club.Name, shell.ClubName);
        return (shell, opened);
    }

    [Fact(DisplayName = "S3a Start a career, Continue, answer a decision, save, load: the world is the same, and the journal replays to it")]
    public async Task Career_round_trip()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        using var worker = new GameWorker();
        var (shell, game) = await NewCareer(store, worker);
        string journal = game.JournalPath;
        string careerId = game.Career.Id;

        await shell.Execute(new SetDelegation(Department.Recruitment, DelegationMode.AskMe, 2_000_000));
        InboxEntry? decision = null;
        for (int i = 0; i < 20 && decision is null; i++)
        {
            await shell.ContinueCommand.ExecuteAsync(null);
            await Idle(shell);
            decision = shell.Inbox.Items.FirstOrDefault(e => e.NeedsAction);
        }
        Assert.NotNull(decision);

        // Opening the decision marks it read (a command), and Approve resolves it
        shell.Inbox.SelectedItem = decision;
        await Idle(shell);
        Assert.True(shell.Inbox.SelectedItem!.Read);
        Assert.True(shell.Inbox.ApproveCommand.CanExecute(null));
        await shell.Inbox.ApproveCommand.ExecuteAsync(null);
        await Idle(shell);
        Assert.False(shell.Inbox.Items.Single(e => e.Id == decision.Id).NeedsAction);

        shell.SaveName = "Before the derby!";
        await shell.SaveCommand.ExecuteAsync(null);
        Assert.StartsWith("Saved as \"Before-the-derby\"", shell.Status, StringComparison.Ordinal);
        ulong saved = shell.World.ComputeHash();
        shell.Dispose();

        // The start screen lists the save, and loading it opens the same world
        SavedGame? loaded = null;
        var start = new StartViewModel(store, worker, g => loaded = g);
        start.SelectedSave = start.Saves.Single(s => s.CareerId == careerId && s.Slot == "manual-Before-the-derby");
        Assert.Equal("Before-the-derby", start.SelectedSave.Title);
        await start.LoadCommand.ExecuteAsync(null);
        Assert.NotNull(loaded);
        using (loaded)
            Assert.Equal(saved, loaded.World.ComputeHash());

        // Every change went through the journal, including MarkRead: replaying it on the start save gives the same world
        var entries = SavedGame.ReadJournal(journal);
        Assert.Contains(entries, e => e.Command is MarkRead);
        Assert.Contains(entries, e => e.Command is ResolveDecision);
        var (world, _) = store.Load(careerId, SavedGame.StartSlot);
        new GameSession(world).Replay(entries);
        Assert.Equal(saved, world.ComputeHash());
    }

    [Fact(DisplayName = "S3a Continue runs off the calling thread, reports each day, and refreshes the screens when it stops")]
    public async Task Continue_runs_on_the_worker()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        using var worker = new GameWorker();
        var ui = new RecordingDispatcher();
        var (shell, game) = await NewCareer(store, worker, ui);
        using var _ = shell;
        var before = shell.World.Date;
        Assert.DoesNotContain(shell.Tables.Fixtures, f => f.Played);

        var running = shell.ContinueCommand.ExecuteAsync(null);
        Assert.False(running.IsCompleted);           // the caller (the UI thread) is free while the days pass
        Assert.True(shell.IsBusy);
        Assert.False(shell.ContinueCommand.CanExecute(null));
        Assert.False(shell.SaveCommand.CanExecute(null));
        await running;
        await Idle(shell);

        int days = shell.World.Date.DayNumber - before.DayNumber;
        Assert.True(days > 0);
        Assert.True(ui.Posts >= days, $"{ui.Posts} date updates for {days} days");
        Assert.Equal(Format.Date(shell.World.Date), shell.DateText);
        Assert.NotNull(shell.Status);
        Assert.NotEmpty(shell.Squad.Players);
        Assert.NotEmpty(shell.Tables.Standings);
        Assert.Single(shell.Tables.Standings, r => r.IsYours);
        Assert.True(shell.ContinueCommand.CanExecute(null));
        Assert.Same(game.World, shell.World);
    }

    [Fact(DisplayName = "S3a The start screen lists every career's saves and marks recovered and unreadable ones")]
    public void Start_screen_marks_damaged_saves()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        var (w, sim) = TestWorlds.New(17);
        var career = store.Create("Marked", w);
        store.Save(career.Id, "manual-good", w);
        store.Save(career.Id, "manual-restored", w);
        sim.AdvanceDays(2);
        store.Save(career.Id, "manual-restored", w);   // leaves a .bak
        File.Delete(store.SlotPath(career.Id, "manual-restored"));
        File.WriteAllBytes(store.SlotPath(career.Id, "manual-broken"), [1, 2, 3, 4]);

        using var worker = new GameWorker();
        var start = new StartViewModel(store, worker, _ => { });

        Assert.True(start.HasCareers);
        var good = start.Saves.Single(s => s.Slot == "manual-good");
        var restored = start.Saves.Single(s => s.Slot == "manual-restored");
        var broken = start.Saves.Single(s => s.Slot == "manual-broken");
        Assert.Null(good.Warning);
        Assert.True(good.CanLoad);
        Assert.NotNull(restored.Warning);
        Assert.True(restored.CanLoad);
        Assert.NotNull(broken.Warning);
        Assert.False(broken.CanLoad);
        Assert.Equal("Cannot be read", broken.Detail);

        start.SelectedSave = broken;
        Assert.False(start.LoadCommand.CanExecute(null));
        start.SelectedSave = good;
        Assert.True(start.LoadCommand.CanExecute(null));
    }

    [Fact(DisplayName = "S3a The new-career choices come from the seed: the same seed lists the same clubs")]
    public void Start_screen_seed_preview()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var start = new StartViewModel(new CareerStore(dir.Path), worker, _ => { });
        Assert.False(start.HasCareers);

        start.Seed = 99;
        var first = start.Divisions.SelectMany(d => d.Clubs).Select(c => c.Name).ToList();
        start.Seed = 100;
        start.Seed = 99;
        Assert.Equal(first, start.Divisions.SelectMany(d => d.Clubs).Select(c => c.Name).ToList());
        var expected = WorldGenerator.Generate(99);
        Assert.Equal(expected.Competitions.Count, start.Divisions.Count);
        Assert.Equal(expected.Clubs.Count, first.Count);

        start.SelectedClub = null;
        Assert.False(start.StartCareerCommand.CanExecute(null));
        start.StartUnemployed = true;
        Assert.True(start.StartCareerCommand.CanExecute(null));
    }

    [Fact(DisplayName = "S3a Unemployed start: the shell shows no club and the tables highlight nobody")]
    public async Task Unemployed_start()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        using var worker = new GameWorker();
        SavedGame? opened = null;
        var start = new StartViewModel(store, worker, g => opened = g) { StartUnemployed = true, Seed = 3 };
        await start.StartCareerCommand.ExecuteAsync(null);
        using var shell = new ShellViewModel(opened!, worker, new ImmediateDispatcher(), () => { });
        Assert.Equal("Out of work", shell.ClubName);
        Assert.Equal("", shell.BalanceText);
        Assert.NotEmpty(shell.Squad.Empty ?? "");
        Assert.DoesNotContain(shell.Tables.Standings, r => r.IsYours);
    }

    [Fact(DisplayName = "S3a Money and dates are shown the same on every machine")]
    public void Formats()
    {
        Assert.Equal("£950", Format.Money(950));
        Assert.Equal("£12.5k", Format.Money(12_500));
        Assert.Equal("-£1.20m", Format.Money(-1_200_000));
        Assert.Equal("Sat 1 Aug 2026", Format.Date(new DateOnly(2026, 8, 1)));
        Assert.Equal("1 Aug 2026", Format.ShortDate(new DateOnly(2026, 8, 1)));
    }
}
