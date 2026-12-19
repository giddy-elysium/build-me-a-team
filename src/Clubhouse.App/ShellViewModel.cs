using System.Collections.ObjectModel;
using Clubhouse.Core.Boards;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Sessions;
using Clubhouse.Core.Simulation;
using Clubhouse.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Clubhouse.App;

/// <summary>
/// The game window's frame ("the mix"): the top bar in the club's colours with the week strip, Save and Continue;
/// the grouped sidebar; the page header with its sub-tabs; Back and Forward. Every command goes through
/// <see cref="Execute"/>, which runs it on the worker and refreshes every screen after.
/// </summary>
public sealed partial class ShellViewModel : ViewModelBase, IDisposable
{
    readonly SavedGame _game;
    readonly GameWorker _worker;
    readonly IUiDispatcher _ui;
    readonly Action _mainMenu;
    readonly Func<SaveEntry, Task>? _load;
    readonly List<NavItem> _back = [], _forward = [];
    NavItem _selected;

    public ShellViewModel(SavedGame game, GameWorker worker, IUiDispatcher ui, Action mainMenu, Func<SaveEntry, Task>? load = null)
    {
        _game = game;
        _worker = worker;
        _ui = ui;
        _mainMenu = mainMenu;
        _load = load;

        Home = new HomeViewModel(this);
        Inbox = new InboxViewModel(this);
        Calendar = new CalendarViewModel(this);
        Squad = new SquadViewModel(this);
        Tactics = new TacticsViewModel(this);
        Staff = new StaffViewModel(this);
        Scouting = new ScoutingViewModel(this);
        Transfers = new TransfersViewModel(this);
        Loans = new LoansViewModel();
        Finances = new FinancesViewModel();
        Infrastructure = new InfrastructureViewModel(this);
        Projects = new ProjectsViewModel(this);
        Stadium = new StadiumViewModel(this);
        Facilities = new FacilitiesViewModel(this);
        Training = new FacilitiesViewModel(this, FacilityPage.Training);
        Academy = new FacilitiesViewModel(this, FacilityPage.Academy);
        Estate = new EstateViewModel(this);
        GroundRules = new GroundRulesViewModel(this);
        Board = new BoardViewModel();
        Tables = new TablesViewModel();
        Fixtures = new FixturesViewModel();
        MatchCentre = new MatchCentreViewModel(this);
        Career = new CareerViewModel(this);
        Saves = new SavesViewModel(this, game);

        int key = 1;
        NavItem Item(string title, string icon, Area area, IPage page) => new(title, icon, area, page, key <= 9 ? key++ : null);
        Groups =
        [
            new("Today", Area.Today, [
                Item("Home", "Icon.Home", Area.Today, Home),
                Item("Inbox", "Icon.Inbox", Area.Today, Inbox),
                Item("Calendar", "Icon.Calendar", Area.Today, Calendar)]),
            new("Team", Area.Team, [
                Item("Squad", "Icon.Squad", Area.Team, Squad),
                Item("Tactics", "Icon.Tactics", Area.Team, Tactics),
                Item("Staff", "Icon.Staff", Area.Team, Staff)]),
            new("Club", Area.Club, collapsible: true, items: [
                Item("Scouting", "Icon.Scouting", Area.Club, Scouting),
                Item("Transfers", "Icon.Transfers", Area.Club, Transfers),
                Item("Loans", "Icon.Loans", Area.Club, Loans),
                Item("Finances", "Icon.Finances", Area.Club, Finances),
                Item("Board", "Icon.Board", Area.Club, Board)]),
            new("Grounds", Area.Club, collapsible: true, items: [
                Item("Overview", "Icon.Infrastructure", Area.Club, Infrastructure),
                Item("Projects", "Icon.Projects", Area.Club, Projects),
                Item("Stadium", "Icon.Stadium", Area.Club, Stadium),
                Item("Facilities", "Icon.Facilities", Area.Club, Facilities),
                Item("Training centre", "Icon.Training", Area.Club, Training),
                Item("Youth academy", "Icon.Academy", Area.Club, Academy),
                Item("Estate", "Icon.Estate", Area.Club, Estate),
                Item("Ground rules", "Icon.Rules", Area.Club, GroundRules)]),
            new("Competition", Area.Competition, collapsible: true, items: [
                Item("Tables", "Icon.Tables", Area.Competition, Tables),
                Item("Fixtures", "Icon.Fixtures", Area.Competition, Fixtures),
                Item("Match centre", "Icon.MatchCentre", Area.Competition, MatchCentre)]),
            new("You", Area.You, [
                Item("Career and jobs", "Icon.Career", Area.You, Career),
                Item("Saves", "Icon.Save", Area.You, Saves)]),
        ];
        Items = [.. Groups.SelectMany(g => g.Items)];
        foreach (var item in Items) item.Open = new RelayCommand(() => Navigate(item.Page));
        _selected = Items[0];
        _selected.IsSelected = true;
        _game.AutosaveFailed += error => _ui.Post(() => Status = $"Autosave failed: {error}");
        Refresh();
    }

    public HomeViewModel Home { get; }
    public InboxViewModel Inbox { get; }
    public CalendarViewModel Calendar { get; }
    public SquadViewModel Squad { get; }
    public TacticsViewModel Tactics { get; }
    public StaffViewModel Staff { get; }
    public ScoutingViewModel Scouting { get; }
    public TransfersViewModel Transfers { get; }
    public LoansViewModel Loans { get; }
    public FinancesViewModel Finances { get; }
    public InfrastructureViewModel Infrastructure { get; }
    public ProjectsViewModel Projects { get; }
    /// <summary>When new building work starts and how it is paid: one choice shared by every page that orders work.</summary>
    public ProjectTermsChoice ProjectTerms { get; } = new();
    public StadiumViewModel Stadium { get; }
    public FacilitiesViewModel Facilities { get; }
    /// <summary>The training centre: the same page as <see cref="Facilities"/>, for the training and medical facilities.</summary>
    public FacilitiesViewModel Training { get; }
    /// <summary>The youth academy: the same page again, for the academy's facilities.</summary>
    public FacilitiesViewModel Academy { get; }
    public EstateViewModel Estate { get; }
    public GroundRulesViewModel GroundRules { get; }
    public BoardViewModel Board { get; }
    public TablesViewModel Tables { get; }
    public FixturesViewModel Fixtures { get; }
    public MatchCentreViewModel MatchCentre { get; }
    public CareerViewModel Career { get; }
    public SavesViewModel Saves { get; }
    public IReadOnlyList<NavGroup> Groups { get; }
    /// <summary>Every sidebar entry, in order.</summary>
    public IReadOnlyList<NavItem> Items { get; }
    public IEnumerable<IPage> Pages => Items.Select(i => i.Page);
    public World World => _game.World;
    public string CareerName => _game.Career.Name;
    public ObservableCollection<WeekDay> Week { get; } = [];

    /// <summary>The page on screen. Setting it navigates (and goes into the history, like a browser).</summary>
    public IPage SelectedPage
    {
        get => _selected.Page;
        set => Navigate(value);
    }

    public NavItem SelectedNav => _selected;
    public string Breadcrumb => $"{Groups.First(g => g.Items.Contains(_selected)).Title} › {_selected.Title}";

    // The top bar
    [ObservableProperty] public partial string ClubName { get; set; } = "";
    [ObservableProperty] public partial string Crest { get; set; } = "";
    [ObservableProperty] public partial string Division { get; set; } = "";
    [ObservableProperty] public partial string ManagerName { get; set; } = "";
    [ObservableProperty] public partial string DateText { get; set; } = "";
    [ObservableProperty] public partial string BalanceText { get; set; } = "";
    [ObservableProperty] public partial string KitPrimary { get; set; } = "#0E2A1F";
    [ObservableProperty] public partial string KitSecondary { get; set; } = "#FFFFFF";
    /// <summary>White or dark, whichever reads on the kit colour.</summary>
    [ObservableProperty] public partial string KitInk { get; set; } = "#FFFFFF";
    [ObservableProperty] public partial string ContinueHint { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNeedsYou), nameof(NeedsYouText))]
    public partial int NeedsYou { get; set; }
    public bool HasNeedsYou => NeedsYou > 0;
    public string NeedsYouText => $"{NeedsYou} need{(NeedsYou == 1 ? "s" : "")} you";

    [ObservableProperty] public partial string? Status { get; set; }
    [ObservableProperty] public partial string SaveName { get; set; } = "";
    /// <summary>The sidebar shows icons only (the window is narrow).</summary>
    [ObservableProperty] public partial bool IsRail { get; set; }

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ContinueCommand), nameof(SaveCommand), nameof(MainMenuCommand))]
    [NotifyPropertyChangedFor(nameof(IsLocked), nameof(PageEnabled))]
    public partial bool IsBusy { get; set; }

    /// <summary>
    /// A match is being watched live. It reads the world as it plays, so no other command runs until the final
    /// whistle: Continue, saving and the other pages' actions wait; you can still look around.
    /// </summary>
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ContinueCommand), nameof(SaveCommand), nameof(MainMenuCommand))]
    [NotifyPropertyChangedFor(nameof(IsLocked), nameof(PageEnabled))]
    public partial bool IsMatchLive { get; set; }

    /// <summary>Nothing that changes the world may start: a command is running, or a match is live.</summary>
    public bool IsLocked => IsBusy || IsMatchLive;
    /// <summary>The page on screen can be used: nothing is running, and during a live match only the match centre.</summary>
    public bool PageEnabled => !IsBusy && (!IsMatchLive || SelectedPage == MatchCentre);

    partial void OnIsBusyChanged(bool value) => LockChanged();
    partial void OnIsMatchLiveChanged(bool value) => LockChanged();

    void LockChanged()
    {
        Inbox.ApproveCommand.NotifyCanExecuteChanged();
        Inbox.RejectCommand.NotifyCanExecuteChanged();
        MatchCentre.KickOffCommand.NotifyCanExecuteChanged();
        MatchCentre.InstantResultCommand.NotifyCanExecuteChanged();
        Saves.Refreshed();
    }

    bool NotBusy() => !IsLocked;

    // ---------------------------------------------------------------- navigation

    /// <summary>Show a page, remembering where you were for Back.</summary>
    public void Navigate(IPage page)
    {
        var item = Items.FirstOrDefault(i => i.Page == page) ?? throw new ArgumentException($"{page.Title} is not in the sidebar.", nameof(page));
        if (item == _selected) return;
        _back.Add(_selected);
        _forward.Clear();
        Show(item);
    }

    /// <summary>Show a page by its sidebar title (Home's links use this).</summary>
    public void NavigateTo(string title)
    {
        if (Items.FirstOrDefault(i => i.Title == title) is { } item) Navigate(item.Page);
    }

    void Show(NavItem item)
    {
        _selected.IsSelected = false;
        _selected = item;
        item.IsSelected = true;
        Groups.First(g => g.Items.Contains(item)).IsExpanded = true;
        OnPropertyChanged(nameof(SelectedPage));
        OnPropertyChanged(nameof(PageEnabled));
        OnPropertyChanged(nameof(SelectedNav));
        OnPropertyChanged(nameof(Breadcrumb));
        BackCommand.NotifyCanExecuteChanged();
        ForwardCommand.NotifyCanExecuteChanged();
    }

    bool CanGoBack() => _back.Count > 0;
    bool CanGoForward() => _forward.Count > 0;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    void Back()
    {
        _forward.Add(_selected);
        var item = _back[^1];
        _back.RemoveAt(_back.Count - 1);
        Show(item);
    }

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    void Forward()
    {
        _back.Add(_selected);
        var item = _forward[^1];
        _forward.RemoveAt(_forward.Count - 1);
        Show(item);
    }

    /// <summary>The number keys: 1 to 9 open the first nine sidebar pages.</summary>
    public bool Jump(int number)
    {
        if (Items.FirstOrDefault(i => i.Shortcut == number) is not { } item) return false;
        Navigate(item.Page);
        return true;
    }

    // ---------------------------------------------------------------- commands

    /// <summary>Run one command on the worker, then refresh every screen.</summary>
    public async Task<CommandResult> Execute(GameCommand command)
    {
        if (IsMatchLive && command is not PlayMatch)
            return CommandResult.Fail("Your match is live: finish it in the match centre first.");
        IsBusy = true;
        try
        {
            var result = await _worker.Run(() => _game.Session.Execute(command));
            if (!result.Ok) Status = result.Message;
            return result;
        }
        finally
        {
            // Refresh before re-enabling the screens, so nobody acts on what the command just changed.
            Refresh();
            IsBusy = false;
        }
    }

    /// <summary>Run a command a screen asked for, and say what happened in the status bar either way.</summary>
    public async Task<CommandResult> Act(GameCommand command)
    {
        var result = await Execute(command);
        Status = result.Message;
        return result;
    }

    /// <summary>Open the inbox on one item (links from other screens use this).</summary>
    public void OpenInbox(int id)
    {
        Navigate(Inbox);
        Inbox.Select(id);
    }

    /// <summary>Open the screen a calendar event links to: the inbox on its decision, or the page that deals with it.</summary>
    public void OpenEvent(CalendarEvent e)
    {
        if (e is { Link: CalendarLink.Inbox, LinkId: { } id }) OpenInbox(id);
        else if (e.LinkPage is { } page) NavigateTo(page);
    }

    /// <summary>The / key: Scouting, ready to type a name.</summary>
    public void OpenSearch()
    {
        Navigate(Scouting);
        Scouting.SelectedSubTab = 0;
    }

    /// <summary>
    /// Continue until something needs you, or your next match kicks off. The date in the top bar moves as the days
    /// pass. With your match waiting, Continue first opens the match centre (kick off there, or take the result);
    /// pressed again on the match centre, it takes the result and carries on.
    /// </summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    Task Continue() => RunContinue(new ContinueCommand(StopForMatches: true));

    /// <summary>
    /// Continue to a date chosen on the calendar. It still stops when something needs you, at your matches, and on
    /// the last day of a decision you have not answered, so nothing lapses unseen.
    /// </summary>
    public Task ContinueTo(DateOnly date) =>
        NotBusy() && date > World.Date ? RunContinue(new ContinueCommand(StopForMatches: true, Until: date)) : Task.CompletedTask;

    async Task RunContinue(ContinueCommand command)
    {
        Status = null;
        if (World.MatchesPending && GameSimulator.PlayerFixtureToday(World) is not null && SelectedPage != MatchCentre)
        {
            Navigate(MatchCentre);
            Status = "Your match is waiting: kick off, or get the result.";
            return;
        }
        var sim = _game.Session.Simulator;
        void OnDay() { var d = sim.World.Date; _ui.Post(() => DateText = Format.Date(d)); }
        sim.DayAdvanced += OnDay;
        try { await Execute(command); }
        finally { sim.DayAdvanced -= OnDay; }

        var stop = _game.Session.LastContinue;
        if (stop is null) return;
        Status = stop.StoppedOn.Count == 0 && stop.Match is null
            ? stop.Reached is not null ? $"{stop.DaysAdvanced} days passed. {stop.Reason}" : $"{stop.DaysAdvanced} days passed."
            : $"{stop.DaysAdvanced} days. {stop.Reason}";
        if (_game.LastAutosaveError is { } err) Status += $" Autosave failed: {err}";
        if (stop.Match is not null) Navigate(MatchCentre);
        else if (stop.StoppedOn.Count > 0)
        {
            Navigate(Inbox);
            Inbox.Select(stop.StoppedOn[0].Id);
        }
    }

    /// <summary>
    /// Save under the name typed on the Saves page, or under today's game date. Only the snapshot holds the game up;
    /// the file is written, checked and swapped in while you play on.
    /// </summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    async Task Save()
    {
        string name = new([.. SaveName.Trim().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')]);
        name = name.Trim('-');
        if (name.Length == 0) name = World.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Task<SaveMeta> writing;
        IsBusy = true;
        try
        {
            writing = await _worker.Run(() => _game.BeginSave(name));
            Status = $"Saving as \"{name}\"...";
            SaveName = "";
        }
        catch (ArgumentException e)
        {
            Status = $"Not saved: {e.Message}";
            return;
        }
        finally
        {
            IsBusy = false;
        }
        try
        {
            var meta = await writing;
            Status = $"Saved as \"{name}\" ({Format.ShortDate(meta.GameDate)}).";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SaveFormatException)
        {
            Status = $"Not saved: {e.Message}";
        }
        // The list reads the save files only; with a command running it waits for the next refresh.
        if (!IsBusy) Saves.Refresh(World);
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    void MainMenu() => _mainMenu();

    /// <summary>Load another save of this career (the window opens it in a new shell).</summary>
    internal Task Load(SaveEntry save) => _load is null ? Task.CompletedTask : _load(save);

    /// <summary>Reread the world into the top bar, the sidebar's counts and every screen.</summary>
    public void Refresh()
    {
        var w = World;
        ProjectTerms.Refresh(w.Date);
        var career = w.Career;
        ManagerName = career is null ? "" : w.Manager(career.Manager).Name;
        if (career?.Club is { } id)
        {
            var club = w.Club(id);
            var comp = w.Competition(club.Competition);
            var table = BoardRoom.CurrentTable(w, comp);
            int pos = table.FindIndex(r => r.Club == id) + 1;
            ClubName = club.Name;
            Crest = string.Concat(club.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(s => s[0]));
            Division = $"{comp.Name} · {BoardRoom.Ordinal(pos)} of {table.Count}";
            BalanceText = Format.Money(club.Balance);
            KitPrimary = Format.Hex(club.KitPrimary);
            KitSecondary = Format.Hex(club.KitSecondary);
            KitInk = Format.Hex(Kits.InkOn(club.KitPrimary));
        }
        else
        {
            ClubName = "Out of work";
            Crest = "";
            Division = "Looking for a club";
            BalanceText = "";
            KitPrimary = "#0E2A1F";
            KitSecondary = "#FFFFFF";
            KitInk = "#FFFFFF";
        }
        DateText = Format.Date(w.Date);
        NeedsYou = career?.PendingDecisions.Count() ?? 0;
        foreach (var item in Items) item.Badge = item.Page == Inbox ? NeedsYou : 0;

        Week.Clear();
        foreach (var d in CalendarEvents.Week(w)) Week.Add(d);
        var next = CalendarEvents.Between(w, w.Date.AddDays(1), w.Date.AddDays(60))
            .FirstOrDefault(e => e.Kind is CalendarKind.Match or CalendarKind.Deadline);
        ContinueHint = w.MatchesPending && GameSimulator.PlayerFixtureToday(w) is { } today
            ? $"Kick-off: {w.Club(today.Home).ShortName} v {w.Club(today.Away).ShortName}"
            : next is null ? "Until something needs you" : $"Next: {next.Title}, {next.DayText} {next.Date.Day}";

        foreach (var p in Pages) p.Refresh(w);
    }

    public void Dispose() => _game.Dispose();
}
