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

    StartViewModel NewStart() => new(_store, _worker, game => Current = new ShellViewModel(game, _worker, _ui, () => Current = NewStart()));

    public void Dispose()
    {
        if (Current is ShellViewModel s) s.Dispose();
        _worker.Dispose();
    }
}
