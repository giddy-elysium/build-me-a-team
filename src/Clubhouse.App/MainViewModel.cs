using Clubhouse.Data;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Clubhouse.App;

/// <summary>The window's content: the start screen, or a career being played.</summary>
public sealed partial class MainViewModel : ViewModelBase, IDisposable
{
    readonly CareerStore _store;
    readonly IUiDispatcher _ui;
    readonly GameWorker _worker = new();

    public MainViewModel(CareerStore store, IUiDispatcher ui)
    {
        _store = store;
        _ui = ui;
        Current = NewStart();
    }

    [ObservableProperty] public partial ViewModelBase Current { get; set; }

    public string Title => Current is ShellViewModel s ? $"Clubhouse: {s.CareerName}" : "Clubhouse";

    partial void OnCurrentChanged(ViewModelBase oldValue, ViewModelBase newValue)
    {
        if (oldValue is ShellViewModel old) old.Dispose();
        OnPropertyChanged(nameof(Title));
    }

    StartViewModel NewStart() => new(_store, _worker, Play);

    void Play(SavedGame game) => Current = new ShellViewModel(game, _worker, _ui, () => Current = NewStart(), LoadFromGame);

    /// <summary>
    /// Load a save from the Saves page. The old game closes first: the save may be the one it just wrote, whose
    /// journal it still holds open. If the save cannot be opened, the start screen says why.
    /// </summary>
    async Task LoadFromGame(SaveEntry save)
    {
        if (Current is not ShellViewModel shell) return;
        shell.IsBusy = true;
        await _worker.Run(shell.Dispose);
        try { Play(await _worker.Run(() => SavedGame.Open(_store, save.CareerId, save.Slot))); }
        catch (Exception e) when (e is SaveFormatException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            var start = NewStart();
            start.Error = $"{save.Title} could not be loaded: {e.Message}";
            Current = start;
        }
    }

    public void Dispose()
    {
        if (Current is ShellViewModel s) s.Dispose();
        _worker.Dispose();
    }
}
