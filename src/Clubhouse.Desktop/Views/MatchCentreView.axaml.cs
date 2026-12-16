using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Clubhouse.App;

namespace Clubhouse.Desktop.Views;

/// <summary>
/// The match centre. The view-model plays the match; this runs the clock that asks it for the next minute. The clock
/// runs only while the page is on screen, so the match waits while you look at another page.
/// </summary>
public partial class MatchCentreView : UserControl
{
    readonly DispatcherTimer _timer = new();
    MatchCentreViewModel? _vm;
    bool _attached;

    public MatchCentreView()
    {
        InitializeComponent();
        _timer.Tick += async (_, _) =>
        {
            if (_vm is { } vm) await vm.Tick();
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PropertyChanged -= OnChanged;
        _vm = DataContext as MatchCentreViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnChanged;
        Sync();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Sync();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        Sync();
        base.OnDetachedFromVisualTree(e);
    }

    void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MatchCentreViewModel.IsRunning) or nameof(MatchCentreViewModel.IntervalMs)) Sync();
    }

    void Sync()
    {
        _timer.Interval = TimeSpan.FromMilliseconds(_vm?.IntervalMs ?? 500);
        if (_attached && _vm?.IsRunning == true) _timer.Start();
        else _timer.Stop();
    }
}
