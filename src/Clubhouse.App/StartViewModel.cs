using System.Collections.ObjectModel;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Clubhouse.App;

/// <summary>One save in the start screen's list.</summary>
public sealed record SaveEntry(string CareerId, string CareerName, string Slot, string Title, string Detail, string? Warning, bool CanLoad)
{
    public static SaveEntry From(CareerInfo career, SaveSlot slot)
    {
        string title = slot.Name switch
        {
            SavedGame.StartSlot => "Start of career",
            var n when n.StartsWith("autosave-", StringComparison.Ordinal) => "Autosave " + n["autosave-".Length..],
            var n when n.StartsWith("manual-", StringComparison.Ordinal) => n["manual-".Length..],
            var n => n,
        };
        if (slot.Meta is not { } m)
            return new SaveEntry(career.Id, career.Name, slot.Name, title, "Cannot be read", slot.Problem, false);
        string who = m.ClubName is { } club ? $"{m.ManagerName}, {club}" : m.ManagerName ?? "No career started";
        string detail = $"{Format.ShortDate(m.GameDate)} · {who} · saved {m.SavedAtUtc.ToLocalTime():d MMM HH:mm}";
        return new SaveEntry(career.Id, career.Name, slot.Name, title, detail, slot.Recovered, true);
    }
}

/// <summary>A career and its saves, newest first.</summary>
public sealed record CareerEntry(string Id, string Name, IReadOnlyList<SaveEntry> Saves);

/// <summary>A division and its clubs, for choosing where a new career starts.</summary>
public sealed record DivisionOption(string Name, int Tier, IReadOnlyList<ClubOption> Clubs)
{
    public override string ToString() => Name;
}

public sealed record ClubOption(int Id, string Name, string Detail)
{
    public override string ToString() => Name;
}

/// <summary>
/// The start screen: load a save from any career, or start a new one. Saves that recovery restored, or that cannot
/// be read, are marked. A new career is generated from a seed, so the same seed always gives the same world.
/// </summary>
public sealed partial class StartViewModel : ViewModelBase
{
    readonly CareerStore _store;
    readonly GameWorker _worker;
    readonly Action<SavedGame> _opened;
    World? _preview;

    public StartViewModel(CareerStore store, GameWorker worker, Action<SavedGame> opened)
    {
        _store = store;
        _worker = worker;
        _opened = opened;
        RefreshCareers();
        BuildPreview();
    }

    public ObservableCollection<CareerEntry> Careers { get; } = [];
    /// <summary>Every save of every career, for one list: careers in name order, each career's saves newest first.</summary>
    public ObservableCollection<SaveEntry> Saves { get; } = [];
    public bool HasCareers => Careers.Count > 0;

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(LoadCommand))]
    public partial SaveEntry? SelectedSave { get; set; }

    [ObservableProperty] public partial string CareerName { get; set; } = "My career";
    [ObservableProperty] public partial string FirstName { get; set; } = "Alex";
    [ObservableProperty] public partial string LastName { get; set; } = "Morgan";
    [ObservableProperty] public partial decimal Seed { get; set; } = 2026;
    [ObservableProperty] public partial IReadOnlyList<DivisionOption> Divisions { get; set; } = [];
    [ObservableProperty] public partial DivisionOption? SelectedDivision { get; set; }
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(StartCareerCommand))]
    public partial ClubOption? SelectedClub { get; set; }
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(StartCareerCommand))]
    public partial bool StartUnemployed { get; set; }
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(LoadCommand), nameof(StartCareerCommand))]
    public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }

    partial void OnSeedChanged(decimal value) => BuildPreview();

    partial void OnSelectedDivisionChanged(DivisionOption? value) => SelectedClub = value?.Clubs.FirstOrDefault();

    /// <summary>Reread the careers folder (and repair interrupted saves on the way).</summary>
    public void RefreshCareers()
    {
        Careers.Clear();
        Saves.Clear();
        foreach (var c in _store.Careers())
        {
            var entry = new CareerEntry(c.Id, c.Name, [.. _store.Saves(c.Id).Select(s => SaveEntry.From(c, s))]);
            Careers.Add(entry);
            foreach (var s in entry.Saves) Saves.Add(s);
        }
        SelectedSave = Saves.FirstOrDefault(s => s.CanLoad);
        OnPropertyChanged(nameof(HasCareers));
    }

    void BuildPreview()
    {
        _preview = WorldGenerator.Generate((ulong)Math.Max(0, Seed));
        var w = _preview;
        Divisions = [.. w.Competitions.OrderBy(c => c.Tier).Select(c => new DivisionOption(c.Name, c.Tier,
            [.. c.Clubs.Select(id => w.Club(id)).OrderByDescending(cl => cl.Reputation).ThenBy(cl => cl.Name, StringComparer.Ordinal)
                .Select(cl => new ClubOption(cl.Id.Value, cl.Name, $"Reputation {cl.Reputation:N0} · balance {Format.Money(cl.Balance)}"))]))];
        // A middle division is a good first job: an achievable promotion push.
        SelectedDivision = Divisions.Count > 1 ? Divisions[1] : Divisions.Count == 1 ? Divisions[0] : null;
    }

    bool CanLoad() => !IsBusy && SelectedSave is { CanLoad: true };

    [RelayCommand(CanExecute = nameof(CanLoad))]
    async Task Load()
    {
        var save = SelectedSave!;
        await Busy(async () => _opened(await _worker.Run(() => SavedGame.Open(_store, save.CareerId, save.Slot))));
    }

    bool CanStart() => !IsBusy && (StartUnemployed || SelectedClub is not null);

    [RelayCommand(CanExecute = nameof(CanStart))]
    async Task StartCareer()
    {
        string name = string.IsNullOrWhiteSpace(CareerName) ? "My career" : CareerName.Trim();
        var world = _preview!;
        int? club = StartUnemployed ? null : SelectedClub!.Id;
        string first = string.IsNullOrWhiteSpace(FirstName) ? "Alex" : FirstName.Trim();
        string last = string.IsNullOrWhiteSpace(LastName) ? "Morgan" : LastName.Trim();
        await Busy(async () =>
        {
            var game = await _worker.Run(() =>
            {
                var g = SavedGame.New(_store, name, world);
                g.Session.Execute(new StartCareer(club, first, last));
                return g;
            });
            _preview = null;
            _opened(game);
        });
    }

    async Task Busy(Func<Task> work)
    {
        IsBusy = true;
        Error = null;
        try { await work(); }
        catch (Exception e) when (e is SaveFormatException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Error = e.Message;
            RefreshCareers();
        }
        finally { IsBusy = false; }
    }
}
