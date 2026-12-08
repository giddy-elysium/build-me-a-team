using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Clubhouse.App;

/// <summary>A screen in the navigation rail.</summary>
public interface IPage
{
    string Title { get; }
    /// <summary>Reread the world. Called on the UI thread while no command is running.</summary>
    void Refresh(World world);
}

/// <summary>
/// The game window's frame: who and where you are, the date and balance, navigation, Continue and Save.
/// Every command goes through <see cref="Execute"/>, which runs it on the worker and refreshes every screen after.
/// </summary>
public sealed partial class ShellViewModel : ViewModelBase, IDisposable
{
    readonly SavedGame _game;
    readonly GameWorker _worker;
    readonly IUiDispatcher _ui;
    readonly Action _mainMenu;

    public ShellViewModel(SavedGame game, GameWorker worker, IUiDispatcher ui, Action mainMenu)
    {
        _game = game;
        _worker = worker;
        _ui = ui;
        _mainMenu = mainMenu;
        Inbox = new InboxViewModel(this);
        Squad = new SquadViewModel();
        Tables = new TablesViewModel();
        Pages = [Inbox, Squad, Tables];
        SelectedPage = Inbox;
        Refresh();
    }

    public InboxViewModel Inbox { get; }
    public SquadViewModel Squad { get; }
    public TablesViewModel Tables { get; }
    public IReadOnlyList<IPage> Pages { get; }
    public World World => _game.World;
    public string CareerName => _game.Career.Name;

    [ObservableProperty] public partial IPage SelectedPage { get; set; }
    [ObservableProperty] public partial string ClubName { get; set; } = "";
    [ObservableProperty] public partial string Division { get; set; } = "";
    [ObservableProperty] public partial string ManagerName { get; set; } = "";
    [ObservableProperty] public partial string DateText { get; set; } = "";
    [ObservableProperty] public partial string BalanceText { get; set; } = "";
    [ObservableProperty] public partial string? Status { get; set; }
    [ObservableProperty] public partial string SaveName { get; set; } = "";

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ContinueCommand), nameof(SaveCommand), nameof(MainMenuCommand))]
    public partial bool IsBusy { get; set; }

    bool NotBusy() => !IsBusy;

    /// <summary>Run one command on the worker, then refresh every screen.</summary>
    public async Task<CommandResult> Execute(GameCommand command)
    {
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

    /// <summary>Continue until something needs you. The date in the header moves as the days pass.</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    async Task Continue()
    {
        Status = null;
        var sim = _game.Session.Simulator;
        void OnDay() { var d = sim.World.Date; _ui.Post(() => DateText = Format.Date(d)); }
        sim.DayAdvanced += OnDay;
        try { await Execute(new ContinueCommand()); }
        finally { sim.DayAdvanced -= OnDay; }

        var stop = _game.Session.LastContinue;
        if (stop is null) return;
        Status = stop.StoppedOn.Count == 0 ? $"{stop.DaysAdvanced} days passed." : $"{stop.DaysAdvanced} days. {stop.Reason}";
        if (_game.LastAutosaveError is { } err) Status += $" Autosave failed: {err}";
        if (stop.StoppedOn.Count > 0)
        {
            SelectedPage = Inbox;
            Inbox.Select(stop.StoppedOn[0].Id);
        }
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    async Task Save()
    {
        string name = new([.. SaveName.Trim().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')]);
        name = name.Trim('-');
        if (name.Length == 0) name = World.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        IsBusy = true;
        try
        {
            var meta = await _worker.Run(() => _game.Save(name));
            Status = $"Saved as \"{name}\" ({Format.ShortDate(meta.GameDate)}).";
            SaveName = "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SaveFormatException or ArgumentException)
        {
            Status = $"Not saved: {e.Message}";
        }
        finally { IsBusy = false; }
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    void MainMenu() => _mainMenu();

    /// <summary>Reread the world into the header and every screen.</summary>
    public void Refresh()
    {
        var w = World;
        var career = w.Career;
        ManagerName = career is null ? "" : w.Manager(career.Manager).Name;
        if (career?.Club is { } id)
        {
            var club = w.Club(id);
            ClubName = club.Name;
            Division = w.Competition(club.Competition).Name;
            BalanceText = Format.Money(club.Balance);
        }
        else
        {
            ClubName = "Out of work";
            Division = "";
            BalanceText = "";
        }
        DateText = Format.Date(w.Date);
        foreach (var p in Pages) p.Refresh(w);
    }

    public void Dispose() => _game.Dispose();
}
