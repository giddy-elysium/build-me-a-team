using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Logging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Clubhouse.App;
using Clubhouse.Data;
using Clubhouse.Desktop;
using Clubhouse.Desktop.Views;

[assembly: AvaloniaTestApplication(typeof(Clubhouse.Desktop.Tests.TestApp))]

namespace Clubhouse.Desktop.Tests;

/// <summary>The real <see cref="App"/> (its styles and view templates) on Avalonia's headless platform.</summary>
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp()
        // Real drawing (Skia) and the app's fonts, so tests can render views to pictures.
        => AppBuilder.Configure<App>().UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>Collects binding problems and errors that Avalonia logs instead of throwing.</summary>
sealed class ProblemSink : ILogSink
{
    public List<string> Problems { get; } = [];

    public bool IsEnabled(LogEventLevel level, string area)
        => level >= LogEventLevel.Error || (level >= LogEventLevel.Warning && area == LogArea.Binding);

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate)
        => Log(level, area, source, messageTemplate, []);

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
    {
        if (IsEnabled(level, area)) Problems.Add($"{level} {area} {source?.GetType().Name}: {messageTemplate} [{string.Join(", ", propertyValues)}]");
    }
}

/// <summary>Slice S3a: every view loads in the real window, binds without errors, and shows the world.</summary>
public sealed class ViewTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "clubhouse-desktop-tests", Guid.NewGuid().ToString("N"));
    readonly ProblemSink _sink = new();

    public ViewTests()
    {
        Directory.CreateDirectory(_root);
        Logger.Sink = _sink;
    }

    public void Dispose()
    {
        Logger.Sink = null;
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    static T Shown<T>(Window window) where T : Control
    {
        Dispatcher.UIThread.RunJobs();
        return Assert.Single(window.GetVisualDescendants().OfType<T>());
    }

    /// <summary>A picture of the window for reviewers: bin/.../snapshots/&lt;name&gt;.png.</summary>
    static void Snapshot(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        string dir = Path.Combine(AppContext.BaseDirectory, "snapshots");
        Directory.CreateDirectory(dir);
        frame.Save(Path.Combine(dir, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    /// <summary>Open a page and show each of its sub-tabs in turn, running the given picks on the matching tab.</summary>
    static void Visit(ShellViewModel shell, IPage page, params Action[] onTab)
    {
        shell.SelectedPage = page;
        Dispatcher.UIThread.RunJobs();
        for (int tab = 0; tab < Math.Max(1, page.SubTabs.Count); tab++)
        {
            page.SelectedSubTab = tab;
            if (tab < onTab.Length) onTab[tab]();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact(DisplayName = "Shell: every page loads and binds in the real window: start, Home, inbox, calendar, squad, tables, fixtures, saves")]
    public async Task Every_view_loads_and_binds()
    {
        using var main = new MainViewModel(new CareerStore(_root), new AvaloniaDispatcher());
        var window = new MainWindow { DataContext = main, Width = 1440, Height = 900 };
        window.Show();

        // Start screen: no careers yet, clubs to choose from
        var startView = Shown<StartView>(window);
        var start = Assert.IsType<StartViewModel>(main.Current);
        Assert.Equal("Clubhouse", window.Title);
        var clubs = startView.GetVisualDescendants().OfType<ListBox>().Single(l => l.ItemsSource == start.SelectedDivision!.Clubs);
        Assert.True(clubs.ItemCount > 10);
        Assert.NotNull(start.SelectedClub);
        Snapshot(window, "start");

        // Start a career: the window switches to the shell, on Home, with the top bar in the club's colours
        await start.StartCareerCommand.ExecuteAsync(null);
        var shellView = Shown<ShellView>(window);
        var shell = Assert.IsType<ShellViewModel>(main.Current);
        Assert.Equal($"Clubhouse: {shell.CareerName}", window.Title);
        Assert.Contains(shellView.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == shell.ClubName);
        var topBar = shellView.FindControl<Border>("TopBar")!;
        Assert.Equal(shell.KitPrimary, "#" + ((Avalonia.Media.ISolidColorBrush)topBar.Background!).Color.ToString()[3..].ToUpperInvariant());
        Assert.Equal(7, shellView.FindControl<ItemsControl>("WeekStrip")!.ItemCount);
        // Club, Grounds and Competition start closed: only their headers show
        Assert.Equal(shell.Groups.Where(g => g.IsExpanded).Sum(g => g.Items.Count),
            shellView.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("nav") && b.IsEffectivelyVisible));
        Assert.Equal(3, shellView.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("nav-group") && b.IsEffectivelyVisible));
        Assert.False(shell.IsRail);
        Shown<HomeView>(window);
        Snapshot(window, "home");

        // Continue: the date moves and the inbox fills
        string before = shell.DateText;
        await shell.ContinueCommand.ExecuteAsync(null);
        while (shell.IsBusy) await Task.Delay(10);
        Assert.NotEqual(before, shell.DateText);
        shell.SelectedPage = shell.Inbox;
        var inbox = Shown<InboxView>(window);
        Assert.NotEmpty(shell.Inbox.Items);
        Assert.True(inbox.FindControl<ListBox>("Items")!.ItemCount > 0);
        shell.Inbox.SelectedItem = shell.Inbox.Items[0];
        while (shell.IsBusy) await Task.Delay(10);
        Snapshot(window, "inbox");

        // The sub-tabs under the title follow the page
        var subTabs = shellView.FindControl<ListBox>("SubTabs")!;
        Assert.Equal(3, subTabs.ItemCount);

        // Squad: the grid shows the players, and picking one opens the panel
        shell.SelectedPage = shell.Squad;
        var squad = Shown<SquadView>(window);
        var grid = Assert.Single(squad.GetVisualDescendants().OfType<DataGrid>());
        Assert.Equal(shell.Squad.Players.Count, grid.ItemsSource!.Cast<object>().Count());
        Assert.NotEmpty(grid.GetVisualDescendants().OfType<DataGridRow>());
        shell.Squad.SelectedPlayer = shell.Squad.Players[3];
        Assert.Equal(6, subTabs.ItemCount);
        Snapshot(window, "squad");

        // Tables: every club in the division, the player's highlighted
        shell.SelectedPage = shell.Tables;
        var tables = Shown<TablesView>(window);
        var standings = tables.FindControl<ListBox>("Standings")!;
        Assert.Equal(shell.Tables.Standings.Count, standings.ItemCount);
        standings.ScrollIntoView(shell.Tables.Standings.Single(r => r.IsYours));
        Dispatcher.UIThread.RunJobs();
        Assert.Single(tables.GetVisualDescendants().OfType<Border>(), b => b.DataContext is StandingRow && b.Classes.Contains("yours"));
        shell.Tables.SelectedRow = shell.Tables.Standings[0];
        Snapshot(window, "tables");

        // Fixtures, calendar, saves and a page still to come
        shell.SelectedPage = shell.Fixtures;
        Assert.True(Shown<FixturesView>(window).FindControl<ItemsControl>("Fixtures")!.ItemCount > 30);
        shell.SelectedPage = shell.Calendar;
        Assert.True(Shown<CalendarView>(window).FindControl<ItemsControl>("Days")!.ItemCount >= 28);
        Snapshot(window, "calendar");
        shell.SelectedPage = shell.Saves;
        Assert.True(Shown<SavesView>(window).FindControl<ListBox>("Saves")!.ItemCount > 0);

        // The club screens (S3b): each loads and binds on every sub-tab
        shell.SelectedPage = shell.Tactics;
        Shown<TacticsView>(window);
        Snapshot(window, "tactics");
        shell.Tactics.SelectedSubTab = 1;
        shell.Tactics.AssistantsPickCommand.Execute(null);
        Assert.True(Shown<TacticsView>(window).FindControl<ListBox>("Lineup")!.ItemCount > 15);
        Snapshot(window, "lineup");
        Visit(shell, shell.Staff, () => shell.Staff.SelectedMember = shell.Staff.Members[0], () => shell.Staff.SelectedCandidate = shell.Staff.Candidates[0]);
        Assert.Equal(5, Shown<StaffView>(window).FindControl<ListBox>("Members")!.ItemCount);
        shell.Staff.SelectedSubTab = 0;
        Snapshot(window, "staff");
        shell.Staff.SelectedSubTab = 2;
        Snapshot(window, "delegation");

        // Scouting: / opens it from anywhere
        Assert.True(ShellView.Handle(shell, Avalonia.Input.Key.OemQuestion, Avalonia.Input.KeyModifiers.None, typing: false));
        Assert.Same(shell.Scouting, shell.SelectedPage);
        var scouting = Shown<ScoutingView>(window);
        Assert.NotNull(scouting.FindControl<TextBox>("Search"));
        shell.Scouting.SelectedPlayer = shell.Scouting.Players[0];
        Snapshot(window, "scouting");

        Visit(shell, shell.Transfers);
        shell.Transfers.SelectedSubTab = 0;
        Snapshot(window, "transfers");
        Visit(shell, shell.Loans);
        Visit(shell, shell.Finances);
        shell.Finances.SelectedSubTab = 0;
        Snapshot(window, "finances");
        Visit(shell, shell.Infrastructure);
        shell.Infrastructure.SelectedSubTab = 0;
        Dispatcher.UIThread.RunJobs();
        // Headquarters (G10a): the ground drawn, a panel for each part of the grounds, and the season's money
        var overview = Shown<InfrastructureView>(window);
        Assert.NotNull(overview.FindControl<Clubhouse.Desktop.Controls.StadiumCanvas>("GroundNow")!.Drawing);
        Assert.Equal(6, overview.FindControl<ItemsControl>("Panels")!.ItemCount);
        Assert.True(overview.FindControl<ItemsControl>("Money")!.ItemCount >= 2);
        Snapshot(window, "infrastructure");
        shell.Infrastructure.SelectedSubTab = 1;
        // History (G10b): the snapshot charts, the ground as it was, the trophy cabinet and the timeline are there
        var history = Shown<InfrastructureView>(window);
        Assert.NotNull(history.FindControl<ItemsControl>("Charts"));
        Assert.NotNull(history.FindControl<Clubhouse.Desktop.Controls.StadiumCanvas>("PastGround"));
        Assert.NotNull(history.FindControl<ItemsControl>("Cabinet"));
        Assert.False(string.IsNullOrEmpty(history.FindControl<TextBlock>("SnapshotNote")!.Text));
        Snapshot(window, "infrastructure-history");
        shell.Infrastructure.SelectedSubTab = 0;
        // Projects (G2b): the page loads, with its tiles, on both tabs
        Visit(shell, shell.Projects);
        Assert.Equal(4, Shown<ProjectsView>(window).FindControl<ItemsControl>("Tiles")!.ItemCount);
        shell.Projects.SelectedSubTab = 1;
        Snapshot(window, "projects");
        shell.Projects.SelectedSubTab = 0;
        // Estate (G6b, G6c): the map with its tools, several plots chosen, and each overlay
        Visit(shell, shell.Estate);
        var estateMap = Shown<EstateView>(window).FindControl<Clubhouse.Desktop.Controls.EstateCanvas>("Map");
        Assert.NotNull(estateMap?.Drawing);
        shell.Estate.Choose([0, 1], PickMode.Add);
        Snapshot(window, "estate");
        foreach (var overlay in shell.Estate.Overlays)
        {
            shell.Estate.Overlay = overlay;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((EstateOverlay)overlay.Value, estateMap!.Drawing!.Overlay);
        }
        Snapshot(window, "estate-club");
        shell.Estate.Overlay = shell.Estate.Overlays[0];
        shell.Estate.ClearChoiceCommand.Execute(null);
        // Masterplan and Timeline (G9): two proposals on one stand, weighed up together and drawn as bars, here and in the calendar
        var clubId = shell.World.Career!.Club!.Value;
        var proposedStand = shell.World.Club(clubId).Stands.First(s => !s.IsCorner && s.IsBuilt && s.Tiers == 1);
        var propose = new Clubhouse.Core.Clubs.ProjectTerms(Propose: true);
        Assert.True(Clubhouse.Core.Clubs.Stadium.Expand(shell.World, clubId, proposedStand.Side, 2_000, terms: propose).Ok);
        Assert.True(Clubhouse.Core.Clubs.Stadium.Build(shell.World, clubId, proposedStand.Side, Clubhouse.Core.Domain.StadiumWork.Tier, propose).Ok);
        shell.Refresh();
        Visit(shell, shell.Projects);
        shell.Projects.SelectedSubTab = ProjectsViewModel.Plan;
        var projectsView = Shown<ProjectsView>(window);
        Assert.Equal(2, projectsView.FindControl<ItemsControl>("Proposals")!.ItemCount);
        Assert.Equal(1, projectsView.FindControl<ItemsControl>("Overlaps")!.ItemCount);
        Snapshot(window, "projects-masterplan");
        shell.Projects.SelectedSubTab = ProjectsViewModel.Timeline;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, projectsView.GetVisualDescendants().OfType<ProjectTimelineView>().Single().FindControl<ItemsControl>("Bars")!.ItemCount);
        Snapshot(window, "projects-timeline");
        shell.Projects.SelectedSubTab = 0;
        shell.SelectedPage = shell.Calendar;
        shell.Calendar.SelectedSubTab = CalendarViewModel.Timeline;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, Shown<CalendarView>(window).GetVisualDescendants().OfType<ProjectTimelineView>().Single().FindControl<ItemsControl>("Bars")!.ItemCount);
        Snapshot(window, "calendar-timeline");
        shell.Calendar.SelectedSubTab = 0;
        Visit(shell, shell.Stadium);
        Assert.NotNull(Shown<StadiumView>(window).FindControl<ProjectTermsPicker>("Terms")?.FindControl<ComboBox>("TermsStart"));
        var ground = Shown<StadiumView>(window).FindControl<Clubhouse.Desktop.Controls.StadiumCanvas>("Ground");
        Assert.NotNull(ground);
        Assert.NotNull(ground!.Drawing);
        Assert.Equal(8, ground.Drawing!.Parts.Count);
        Snapshot(window, "stadium");
        // Each look paints the same ground; the choice reaches the drawing.
        var lookBefore = GroundLooks.Current;
        foreach (var look in shell.Stadium.Looks)
        {
            shell.Stadium.LookChoice = look;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((GroundLook)look.Value, ground.Look);
            Snapshot(window, $"stadium-look-{look.Value}");
        }
        shell.Stadium.LookChoice = shell.Stadium.Looks.Single(c => c.Value == (int)lookBefore);
        var corner = shell.Stadium.Stands.FirstOrDefault(s => s.IsCorner && !s.IsBuilt) ?? shell.Stadium.Stands.First(s => s.IsCorner);
        corner.Pick!.Execute(null);
        Snapshot(window, "stadium-corner");
        shell.Stadium.SelectedSubTab = 1;
        Snapshot(window, "stadium-proposed");
        shell.Stadium.SelectedSubTab = 0;

        // Facilities: the ground drawn with its facilities, a pin on each one the picture shows, and a pin picks it
        Visit(shell, shell.Facilities);
        shell.Facilities.SelectedSubTab = 0;
        var drawn = Shown<FacilitiesView>(window).FindControl<Clubhouse.Desktop.Controls.StadiumCanvas>("Ground");
        Assert.NotNull(drawn?.Drawing);
        Snapshot(window, "facilities");
        Assert.NotEmpty(drawn!.Marks);
        var shown = drawn.Pins!.First(p => drawn.Marks.ContainsKey(p.Key) && p.Key != drawn.SelectedPin);
        var mark = drawn.Marks[shown.Key];
        Assert.NotNull(drawn.PinAt(new Point(mark.X, mark.Y - 15)));
        shown.Pick();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(shown.Key, drawn.SelectedPin);
        Snapshot(window, "facilities-picked");

        // Ground rules (G10c): the licence, the league's dates, now against the division above, and what to do
        Visit(shell, shell.GroundRules);
        var rules = Shown<GroundRulesView>(window);
        Assert.False(string.IsNullOrEmpty(((TextBlock)rules.FindControl<Border>("Licence")!.Child!).Text));
        Assert.True(rules.FindControl<ItemsControl>("Inspections")!.ItemCount > 0);
        Assert.Equal(shell.GroundRules.Compare.Count, rules.FindControl<ItemsControl>("Compare")!.ItemCount);
        Assert.Equal(shell.GroundRules.Actions.Count, rules.FindControl<ItemsControl>("Actions")!.ItemCount);
        Snapshot(window, "ground-rules");
        Visit(shell, shell.Board);
        Snapshot(window, "board");
        Visit(shell, shell.Career);
        shell.Career.SelectedSubTab = 0;
        Snapshot(window, "career");
        shell.NavigateTo("Match centre");
        Shown<MatchCentreView>(window);

        // Keyboard: 1 opens Home, Alt+Left goes back; a narrow window shows the icon rail
        Assert.True(ShellView.Handle(shell, Avalonia.Input.Key.D1, Avalonia.Input.KeyModifiers.None, typing: false));
        Shown<HomeView>(window);
        Assert.False(ShellView.Handle(shell, Avalonia.Input.Key.D2, Avalonia.Input.KeyModifiers.None, typing: true));
        Assert.True(ShellView.Handle(shell, Avalonia.Input.Key.Left, Avalonia.Input.KeyModifiers.Alt, typing: true));
        Shown<MatchCentreView>(window);
        window.Width = 1024;
        Dispatcher.UIThread.RunJobs();
        Assert.True(shell.IsRail);
        Assert.Equal(84, shellView.FindControl<Border>("Sidebar")!.Width);
        Snapshot(window, "rail");

        // Main menu: back to the start screen, which now lists the career's first save
        shell.MainMenuCommand.Execute(null);
        Shown<StartView>(window);
        Assert.NotEmpty(Assert.IsType<StartViewModel>(main.Current).Saves);

        window.Close();
        Assert.True(_sink.Problems.Count == 0, string.Join(Environment.NewLine, _sink.Problems.Distinct()));
    }

    [AvaloniaFact(DisplayName = "G4b The Training centre page draws its campus; clicking a building opens it, and a new building is previewed on the plot picked")]
    public async Task Training_centre_campus()
    {
        using var main = new MainViewModel(new CareerStore(_root), new AvaloniaDispatcher());
        var window = new MainWindow { DataContext = main, Width = 1440, Height = 900 };
        window.Show();
        Shown<StartView>(window);
        await Assert.IsType<StartViewModel>(main.Current).StartCareerCommand.ExecuteAsync(null);
        var shell = Assert.IsType<ShellViewModel>(main.Current);
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        club.TrainingGround = null;
        club.Facilities.RemoveAll(f => f.Key == "player-hub");
        club.Campus.Clear();
        Clubhouse.Core.Clubs.Campus.PlaceAll(shell.World, club);

        Visit(shell, shell.Training);
        shell.Training.SelectedSubTab = 0;
        var canvas = Shown<FacilitiesView>(window).FindControl<Clubhouse.Desktop.Controls.CampusCanvas>("Campus");
        Assert.NotNull(canvas?.Scene);
        Snapshot(window, "training-campus");
        Assert.True(canvas!.Paints > 0);
        Assert.NotEmpty(canvas.Marks);

        // clicking the gym on the picture opens it; nothing needs painting again for that
        string gym = Clubhouse.Core.Clubs.Campus.PlacementOf(club, "gym")!.Plot;
        int paints = canvas.Paints;
        Assert.Equal(gym, canvas.HitTest(canvas.Marks[gym]));
        canvas.Scene!.Pick!(gym);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("gym", shell.Training.Selected!.Key);
        Assert.Equal(gym, canvas.SelectedPlot);
        Assert.Equal(paints, canvas.Paints);
        Snapshot(window, "training-campus-gym");

        // the player hub isn't built: its plot can be picked, and it is drawn there as a ghost before it is built
        shell.Training.Selected = shell.Training.Groups.SelectMany(g => g.Rows).First(r => r.Key == "player-hub");
        Dispatcher.UIThread.RunJobs();
        var picker = Shown<FacilitiesView>(window).FindControl<ComboBox>("PlotChoice")!;
        Assert.True(picker.IsEffectivelyVisible);
        Assert.Equal(shell.Training.PlotChoices.Count, picker.ItemCount);
        string plot = shell.Training.ChosenPlot!.Id;
        Assert.True(canvas.Scene!.Piece(plot)!.Preview);
        Snapshot(window, "training-campus-preview");

        var lookBefore = shell.Stadium.LookChoice;
        foreach (var look in shell.Stadium.Looks)
        {
            shell.Stadium.LookChoice = look;
            shell.Training.Refresh(shell.World);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((GroundLook)look.Value, canvas.Look);
            Snapshot(window, $"training-campus-look-{look.Value}");
        }
        shell.Stadium.LookChoice = lookBefore;

        window.Close();
        Assert.True(_sink.Problems.Count == 0, string.Join(Environment.NewLine, _sink.Problems.Distinct()));
    }

    [AvaloniaFact(DisplayName = "G5a The Youth academy page draws the academy's own grounds, at each of its five stages, with its grade roadmap (G5b)")]
    public async Task Youth_academy_campus()
    {
        using var main = new MainViewModel(new CareerStore(_root), new AvaloniaDispatcher());
        var window = new MainWindow { DataContext = main, Width = 1440, Height = 900 };
        window.Show();
        Shown<StartView>(window);
        await Assert.IsType<StartViewModel>(main.Current).StartCareerCommand.ExecuteAsync(null);
        var shell = Assert.IsType<ShellViewModel>(main.Current);
        var w = shell.World;
        var club = w.Club(w.Career!.Club!.Value);
        club.TrainingGround = Clubhouse.Core.Clubs.TrainingGround.Founded;
        var keys = Clubhouse.Core.Infrastructure.Catalogue.Current.Facilities
            .Where(f => Clubhouse.Core.Infrastructure.Catalogue.AcademyCategories.Any(c => c.Key == f.Category)).Select(f => f.Key).ToList();
        foreach (var key in keys)
        {
            var f = club.Facilities.FirstOrDefault(x => x.Key == key);
            if (f is null) club.Facilities.Add(f = new Clubhouse.Core.Domain.Facility { Key = key });
            f.Level = 0;
        }
        club.StaffByRole[(int)Clubhouse.Core.Domain.StaffRole.HeadOfYouth] ??= w.Clubs.Select(c => c.StaffIn(Clubhouse.Core.Domain.StaffRole.HeadOfYouth)).First(p => p is not null);
        club.Facilities.First(f => f.Key == "academy-pitches").Level = 1;
        club.Campus.Clear();
        Clubhouse.Core.Clubs.Campus.PlaceAll(w, club);

        Visit(shell, shell.Academy);
        shell.Academy.SelectedSubTab = 0;
        var canvas = Shown<FacilitiesView>(window).FindControl<Clubhouse.Desktop.Controls.CampusCanvas>("Campus")!;
        int stage = -1;
        foreach (int grade in new[] { 4, 4, 3, 2, 1 })
        {
            stage++;
            if (stage == 1) club.Facilities.First(f => f.Key == "academy-pitches").Level = 2;
            if (stage >= 2)
                foreach (var n in Clubhouse.Core.Infrastructure.Catalogue.Current.AcademyGrades.Single(g => g.Grade == grade).Needs)
                    if (club.Facilities.First(f => f.Key == n.Key).Level < n.Level) club.Facilities.First(f => f.Key == n.Key).Level = n.Level;
            Clubhouse.Core.Clubs.Campus.PlaceAll(w, club);
            shell.Academy.Refresh(w);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(stage, canvas.Scene!.AcademyIndex);
            Assert.True(Shown<FacilitiesView>(window).FindControl<Border>("CampusStage")!.IsEffectivelyVisible);
            Snapshot(window, $"academy-campus-stage-{stage + 1}");
            // G5b: the grade roadmap lists the next grade's requirements while there is one
            var roadmap = Shown<FacilitiesView>(window).FindControl<ItemsControl>("Roadmap")!;
            Assert.Equal(shell.Academy.Roadmap.Count, roadmap.ItemCount);
            Assert.Equal(grade != 1, roadmap.ItemCount > 0);
        }
        Assert.Contains(canvas.Scene!.Pieces, p => p.Kind == Clubhouse.Core.Clubs.PlotKind.MiniStadium && p.InUse);

        window.Close();
        Assert.True(_sink.Problems.Count == 0, string.Join(Environment.NewLine, _sink.Problems.Distinct()));
    }

    [AvaloniaFact(DisplayName = "Match centre: kick-off, the live match with a substitution and a tactic change, and full-time bind in the real window")]
    public async Task Match_centre_live()
    {
        using var main = new MainViewModel(new CareerStore(_root), new AvaloniaDispatcher());
        var window = new MainWindow { DataContext = main, Width = 1440, Height = 900 };
        window.Show();
        Shown<StartView>(window);
        await Assert.IsType<StartViewModel>(main.Current).StartCareerCommand.ExecuteAsync(null);
        Shown<ShellView>(window);
        var shell = Assert.IsType<ShellViewModel>(main.Current);
        var match = shell.MatchCentre;

        // Continue until it stops at kick-off: the match centre shows both teams
        for (int i = 0; i < 40 && !match.IsReady; i++)
        {
            if (shell.SelectedPage == shell.MatchCentre) shell.SelectedPage = shell.Home;
            await shell.ContinueCommand.ExecuteAsync(null);
            while (shell.IsBusy) await Task.Delay(10);
        }
        Assert.True(match.IsReady);
        var view = Shown<MatchCentreView>(window);
        Assert.Equal(11, match.HomeTeam.Count);
        Snapshot(window, "match-ready");

        // Live: a few minutes, a substitution and a tactic change, then the rest at once
        match.KickOffCommand.Execute(null);
        Assert.True(shell.IsMatchLive);
        Assert.False(shell.ContinueCommand.CanExecute(null));
        match.IsRunning = false; // the test plays the minutes itself
        for (int i = 0; i < 30; i++) { match.IsRunning = true; await match.Tick(); match.IsRunning = false; }
        match.PickedOff = match.OffChoices[^1];
        match.PickedOn = match.OnChoices[0];
        match.SubstituteCommand.Execute(null);
        match.PickedPressing = match.Pressings[2];
        match.ApplyTacticCommand.Execute(null);
        match.IsRunning = true;
        await match.Tick();
        Dispatcher.UIThread.RunJobs();
        Assert.True(view.FindControl<ItemsControl>("Commentary")!.ItemCount > 0);
        Assert.Equal(11, view.FindControl<ItemsControl>("OnPitch")!.ItemCount);
        Snapshot(window, "match-live");

        await match.SkipToEndCommand.ExecuteAsync(null);
        while (shell.IsBusy) await Task.Delay(10);
        Assert.False(shell.IsMatchLive);
        Assert.Equal("last", match.Mode);
        Snapshot(window, "match-full-time");

        window.Close();
        Assert.True(_sink.Problems.Count == 0, string.Join(Environment.NewLine, _sink.Problems.Distinct()));
    }

    [AvaloniaFact(DisplayName = "Design system: the gallery draws every token, component and icon")]
    public void Gallery_renders()
    {
        var gallery = new DesignSystemGallery();
        var window = new Window { Width = 1280, Height = 2600, Content = gallery };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.NotEmpty(gallery.Swatches);
        Assert.Equal(38, gallery.Icons.Count);
        Assert.Equal(23, gallery.GameIcons.Count);
        Assert.Equal(gallery.Icons.Count, gallery.GetVisualDescendants().OfType<Controls.LineIcon>().Count(i => i.DataContext is IconEntry));

        // A picture for reviewers: bin/.../snapshots/design-system.png
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        string dir = Path.Combine(AppContext.BaseDirectory, "snapshots");
        Directory.CreateDirectory(dir);
        frame.Save(Path.Combine(dir, "design-system.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        window.Close();
        Assert.True(_sink.Problems.Count == 0, string.Join(Environment.NewLine, _sink.Problems.Distinct()));
    }
}
