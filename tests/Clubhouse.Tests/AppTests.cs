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
    internal static async Task Idle(ShellViewModel shell)
    {
        for (int i = 0; i < 1000 && shell.IsBusy; i++) await Task.Delay(10);
        Assert.False(shell.IsBusy);
    }

    internal static async Task<(ShellViewModel Shell, SavedGame Game)> NewCareer(CareerStore store, GameWorker worker, IUiDispatcher? ui = null)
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
        Assert.DoesNotContain(shell.Fixtures.Fixtures, f => f.Played);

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

    [Fact(DisplayName = "Shell: Club, Infrastructure and Competition open and close, stay open, and open for the page shown")]
    public async Task Shell_collapsible_groups()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        using var worker = new GameWorker();
        var (shell, _) = await NewCareer(store, worker);
        using var _ = shell;
        NavGroup Group(string title) => shell.Groups.Single(g => g.Title == title);

        Assert.Equal(["Club", "Infrastructure", "Competition"], shell.Groups.Where(g => g.Collapsible).Select(g => g.Title));
        Assert.All(shell.Groups, g => Assert.Equal(!g.Collapsible, g.IsExpanded));

        var club = Group("Club");
        club.Toggle.Execute(null);
        Assert.True(club.IsExpanded);
        shell.SelectedPage = shell.Finances;
        shell.SelectedPage = shell.Home;
        Assert.True(club.IsExpanded);
        club.Toggle.Execute(null);
        Assert.False(club.IsExpanded);

        shell.NavigateTo("Fixtures");
        Assert.True(Group("Competition").IsExpanded);

        var today = Group("Today");
        today.Toggle.Execute(null);
        Assert.True(today.IsExpanded);

        var scouting = club.Items.Single(i => i.Title == "Scouting");
        scouting.Badge = 3;
        Assert.Equal(3, club.Badge);
        Assert.True(club.HasBadge);
        club.Toggle.Execute(null);
        Assert.Equal(0, club.Badge);
    }

    [Fact(DisplayName = "Shell: the sidebar has the five groups, Back and Forward work like a browser, and 1 to 9 open pages")]
    public async Task Shell_navigation()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        using var worker = new GameWorker();
        var (shell, _) = await NewCareer(store, worker);
        using var _ = shell;

        Assert.Equal(["Today", "Team", "Club", "Infrastructure", "Competition", "You"], shell.Groups.Select(g => g.Title));
        Assert.Equal(18, shell.Items.Count);
        Assert.Equal(Enumerable.Range(1, 9), shell.Items.Take(9).Select(i => i.Shortcut!.Value));
        Assert.All(shell.Items.Skip(9), i => Assert.Null(i.Shortcut));
        Assert.Same(shell.Home, shell.SelectedPage);
        Assert.Single(shell.Items, i => i.IsSelected);
        Assert.False(shell.BackCommand.CanExecute(null));

        shell.SelectedPage = shell.Squad;
        Assert.True(shell.Jump(1 + shell.Items.ToList().FindIndex(i => i.Page == shell.Inbox)));
        shell.NavigateTo("Tables");
        Assert.Same(shell.Tables, shell.SelectedPage);
        Assert.Equal("Competition › Tables", shell.Breadcrumb);
        Assert.Equal(Area.Competition, shell.SelectedNav.Area);

        shell.BackCommand.Execute(null);
        Assert.Same(shell.Inbox, shell.SelectedPage);
        shell.BackCommand.Execute(null);
        Assert.Same(shell.Squad, shell.SelectedPage);
        Assert.True(shell.ForwardCommand.CanExecute(null));
        shell.ForwardCommand.Execute(null);
        Assert.Same(shell.Inbox, shell.SelectedPage);
        // A new page after going back clears Forward, as a browser does
        shell.Navigate(shell.Calendar);
        Assert.False(shell.ForwardCommand.CanExecute(null));
        Assert.Single(shell.Items, i => i.IsSelected && i.Page == shell.Calendar);
        Assert.False(shell.Jump(10));

        // Every page has its screen: the last one to arrive was the match centre (S3c)
        Assert.Same(shell.MatchCentre, Assert.Single(shell.Items, i => i.Title == "Match centre").Page);
    }

    [Fact(DisplayName = "Shell: the top bar takes the club's kit with readable text, and shows the week and what Continue will reach")]
    public async Task Shell_top_bar()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        using var worker = new GameWorker();
        var (shell, _) = await NewCareer(store, worker);
        using var _ = shell;
        var club = shell.World.Club(shell.World.Career!.Club!.Value);

        Assert.Equal(Format.Hex(club.KitPrimary), shell.KitPrimary);
        Assert.Equal(Format.Hex(Core.Generation.Kits.InkOn(club.KitPrimary)), shell.KitInk);
        Assert.Matches("^#[0-9A-F]{6}$", shell.KitPrimary);
        Assert.Equal(2, shell.Crest.Length);
        Assert.Matches(@" · \d+(st|nd|rd|th) of 24$", shell.Division);
        Assert.Equal(7, shell.Week.Count);
        Assert.True(shell.Week[0].IsToday);
        Assert.Equal(shell.World.Date.Day.ToString(System.Globalization.CultureInfo.InvariantCulture), shell.Week[0].Date);
        Assert.StartsWith("Next: ", shell.ContinueHint, StringComparison.Ordinal);

        // Black text on white, white text on navy
        Assert.Equal(0x15201Au, Core.Generation.Kits.InkOn(0xF5F5F0));
        Assert.Equal(0xFFFFFFu, Core.Generation.Kits.InkOn(0x0B1F41));
    }

    [Fact(DisplayName = "Home and inbox: decisions waiting on you are counted on Home, the sidebar and Continue, and the inbox filters them")]
    public async Task Home_and_inbox_show_what_needs_you()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        using var worker = new GameWorker();
        var (shell, _) = await NewCareer(store, worker);
        using var _ = shell;
        Assert.NotNull(shell.Home.Next);
        Assert.Equal(4, shell.Home.Tiles.Count);
        Assert.Equal(5, shell.Home.TableSlice.Count);
        Assert.Single(shell.Home.TableSlice, r => r.IsYours);

        await shell.Execute(new SetDelegation(Department.Recruitment, DelegationMode.AskMe, 2_000_000));
        for (int i = 0; i < 20 && shell.NeedsYou == 0; i++)
        {
            await shell.ContinueCommand.ExecuteAsync(null);
            await Idle(shell);
        }
        Assert.True(shell.NeedsYou > 0);
        Assert.Equal(shell.NeedsYou, shell.Home.NeedsYouCount);
        Assert.Equal(shell.NeedsYou, shell.Items.Single(i => i.Page == shell.Inbox).Badge);
        Assert.True(shell.HasNeedsYou);
        Assert.Equal(Math.Min(5, shell.Fixtures.Fixtures.Count(f => f.Played)), shell.Home.Form.Count);

        // "Needs you" shows only decisions; opening one from Home goes to the inbox
        shell.Inbox.SelectedSubTab = 1;
        Assert.All(shell.Inbox.Items, e => Assert.True(e.NeedsAction));
        Assert.Equal(shell.NeedsYou, shell.Inbox.Items.Count);
        shell.Inbox.SelectedSubTab = 0;
        shell.Home.NeedsYou[0].Open.Execute(null);
        await Idle(shell);
        Assert.Same(shell.Inbox, shell.SelectedPage);
        Assert.Equal(shell.Home.NeedsYou[0].Entry.Id, shell.Inbox.SelectedItem!.Id);
        Assert.True(shell.Inbox.ShowDecision);

        // The unread filter hides what has been read
        shell.Inbox.SelectedSubTab = 2;
        Assert.All(shell.Inbox.Items, e => Assert.False(e.Read));
    }

    [Fact(DisplayName = "Calendar: matches, deadlines and decisions are listed by week, and the season's fixed points are there")]
    public void Calendar_events()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        var events = CalendarEvents.Between(w, w.Date, new DateOnly(w.SeasonYear + 1, 6, 30));
        Assert.Contains(events, e => e is { Kind: CalendarKind.Deadline, Title: "Transfer deadline day" } && e.Date == new DateOnly(w.SeasonYear, 8, 31));
        Assert.Contains(events, e => e is { Kind: CalendarKind.Deadline, Title: "Transfer deadline day" } && e.Date == new DateOnly(w.SeasonYear + 1, 1, 31));
        Assert.Contains(events, e => e.Title == "Youth intake");
        Assert.Equal(w.Fixtures.Count(f => f.SeasonYear == w.SeasonYear && (f.Home == club.Id || f.Away == club.Id)),
                     events.Count(e => e.Kind == CalendarKind.Match));
        Assert.Equal(events.OrderBy(e => e.Date).Select(e => e.Date), events.Select(e => e.Date));

        var calendar = new CalendarViewModel();
        calendar.Refresh(w);
        Assert.Equal("This week", calendar.Weeks[0].Title);
        int nearWeeks = calendar.Weeks.Count;
        Assert.InRange(nearWeeks, 1, 8);
        calendar.SelectedSubTab = 1;
        Assert.True(calendar.Weeks.Count > nearWeeks);
    }

    [Fact(DisplayName = "Tables and squad: division pills, the picked club's card, and the picked player's panel")]
    public async Task Tables_and_squad_detail()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        using var worker = new GameWorker();
        var (shell, _) = await NewCareer(store, worker);
        using var _ = shell;

        Assert.Equal(3, shell.Tables.SubTabs.Count);
        Assert.Equal(1, shell.Tables.SelectedSubTab);   // the player's division (tier 2)
        Assert.Equal(24, shell.Tables.Standings.Count);
        shell.Tables.SelectedSubTab = 0;
        Assert.Equal(20, shell.Tables.Standings.Count);
        Assert.DoesNotContain(shell.Tables.Standings, r => r.IsYours);
        Assert.Equal("Title", shell.Tables.Standings[0].Zone);
        shell.Tables.SelectedRow = shell.Tables.Standings[5];
        Assert.Equal(shell.Tables.Standings[5].Club, shell.Tables.Card!.Name);
        Assert.Equal("No matches yet", shell.Tables.Card.Form);

        Assert.Equal(6, shell.Squad.SubTabs.Count);
        int all = shell.Squad.Players.Count;
        shell.Squad.SelectedSubTab = 1;
        Assert.All(shell.Squad.Players, p => Assert.Equal("GK", p.Position));
        Assert.InRange(shell.Squad.Players.Count, 1, all - 1);
        shell.Squad.SelectedPlayer = shell.Squad.Players[0];
        Assert.Equal(shell.Squad.Players[0].Name, shell.Squad.Card!.Name);
        Assert.Equal("gk", shell.Squad.Card.PositionClass);
        Assert.Equal("Goalkeeping", shell.Squad.Card.Attributes[0].Name);
        shell.Squad.SelectedSubTab = 0;
        Assert.Equal(all, shell.Squad.Players.Count);
        Assert.NotNull(shell.Squad.SelectedPlayer);   // the picked player stays picked
    }

    [Fact(DisplayName = "Saves page: lists the career's saves, saves under a name, and loads another save through the window")]
    public async Task Saves_page()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        using var worker = new GameWorker();
        SavedGame? opened = null;
        var start = new StartViewModel(store, worker, g => opened = g) { Seed = 5 };
        await start.StartCareerCommand.ExecuteAsync(null);
        SaveEntry? loaded = null;
        using var shell = new ShellViewModel(opened!, worker, new ImmediateDispatcher(), () => { }, s => { loaded = s; return Task.CompletedTask; });

        Assert.Single(shell.Saves.Saves);
        Assert.False(shell.Saves.LoadCommand.CanExecute(null));
        shell.Saves.Shell.SaveName = "Pre-season";
        await shell.SaveCommand.ExecuteAsync(null);
        Assert.Equal(2, shell.Saves.Saves.Count);
        shell.Saves.SelectedSave = shell.Saves.Saves.Single(s => s.Slot == "manual-Pre-season");
        Assert.True(shell.Saves.LoadCommand.CanExecute(null));
        await shell.Saves.LoadCommand.ExecuteAsync(null);
        Assert.Equal("manual-Pre-season", loaded!.Slot);
    }

    [Fact(DisplayName = "Window: loading from the Saves page opens the save in a new shell")]
    public async Task Main_loads_from_the_game()
    {
        using var dir = new TempDir();
        var store = new CareerStore(dir.Path);
        using var main = new MainViewModel(store, new ImmediateDispatcher());
        var start = Assert.IsType<StartViewModel>(main.Current);
        start.Seed = 6;
        await start.StartCareerCommand.ExecuteAsync(null);
        var first = Assert.IsType<ShellViewModel>(main.Current);
        await first.SaveCommand.ExecuteAsync(null);
        first.Saves.SelectedSave = first.Saves.Saves.Single(s => s.Slot.StartsWith("manual-", StringComparison.Ordinal));
        await first.Saves.LoadCommand.ExecuteAsync(null);
        var second = Assert.IsType<ShellViewModel>(main.Current);
        Assert.NotSame(first, second);
        Assert.Equal(first.World.ComputeHash(), second.World.ComputeHash());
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
