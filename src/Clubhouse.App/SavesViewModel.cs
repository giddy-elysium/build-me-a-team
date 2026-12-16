using System.Collections.ObjectModel;
using Clubhouse.Core.Domain;
using Clubhouse.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Clubhouse.App;

/// <summary>This career's saves: save under a name, load an earlier save, or go back to the main menu.</summary>
public sealed partial class SavesViewModel(ShellViewModel shell, SavedGame game) : PageViewModel
{
    public override string Title => "Saves";
    /// <summary>The shell's save name and Save command (Save itself never moves from the top bar).</summary>
    public ShellViewModel Shell => shell;
    public ObservableCollection<SaveEntry> Saves { get; } = [];

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(LoadCommand)), NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial SaveEntry? SelectedSave { get; set; }
    public bool HasSelection => SelectedSave is not null;

    [ObservableProperty] public partial string Journal { get; set; } = "";

    public override void Refresh(World world)
    {
        string? keep = SelectedSave?.Slot;
        Saves.Clear();
        foreach (var s in game.Store.Saves(game.Career.Id)) Saves.Add(SaveEntry.From(game.Career, s));
        SelectedSave = keep is null ? null : Saves.FirstOrDefault(s => s.Slot == keep);
        Journal = $"Since the last save, every command you give is kept in {Path.GetFileName(game.JournalPath)}, so the game can be replayed exactly.";
    }

    bool CanLoad() => SelectedSave is { CanLoad: true } && !shell.IsLocked;

    /// <summary>Load the picked save. Anything since your last save is lost, as in any game.</summary>
    [RelayCommand(CanExecute = nameof(CanLoad))]
    Task Load() => shell.Load(SelectedSave!);

    internal void Refreshed() => LoadCommand.NotifyCanExecuteChanged();
}
