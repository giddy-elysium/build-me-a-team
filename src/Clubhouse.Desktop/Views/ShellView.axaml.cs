using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Clubhouse.App;

namespace Clubhouse.Desktop.Views;

/// <summary>
/// The game window's frame. The view-model holds everything it shows; this adds the keyboard (Space continues,
/// Ctrl+S saves, Alt+Left and Alt+Right go back and forward, 1 to 9 open sidebar pages, / searches players) and collapses the sidebar
/// to its icon rail when the window is narrow.
/// </summary>
public partial class ShellView : UserControl
{
    /// <summary>Below this width the sidebar shows icons only.</summary>
    public const double RailBelow = 1180;

    TopLevel? _top;

    public ShellView() => InitializeComponent();

    ShellViewModel? Shell => DataContext as ShellViewModel;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        _top?.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _top?.RemoveHandler(KeyDownEvent, OnKeyDown);
        _top = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (Shell is { } shell) shell.IsRail = e.NewSize.Width < RailBelow;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Shell is { } shell && Bounds.Width > 0) shell.IsRail = Bounds.Width < RailBelow;
    }

    void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (Shell is not { } shell || e.Handled) return;
        bool typing = _top?.FocusManager?.GetFocusedElement() is TextBox;
        e.Handled = Handle(shell, e.Key, e.KeyModifiers, typing);
        if (e.Handled && IsSearchKey(e.Key)) Dispatcher.UIThread.Post(FocusSearch, DispatcherPriority.Loaded);
    }

    static bool IsSearchKey(Key key) => key is Key.OemQuestion or Key.Divide;

    /// <summary>Put the cursor in Scouting's search box (after / has opened the page).</summary>
    void FocusSearch()
    {
        if (this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "Search") is { } box)
        {
            box.Focus();
            box.SelectAll();
        }
    }

    /// <summary>Act on a key. Plain keys are left alone while the player is typing in a text box.</summary>
    public static bool Handle(ShellViewModel shell, Key key, KeyModifiers modifiers, bool typing)
    {
        if (modifiers == KeyModifiers.Control && key == Key.S) return Run(shell.SaveCommand);
        if (modifiers == KeyModifiers.Alt && key == Key.Left) return Run(shell.BackCommand);
        if (modifiers == KeyModifiers.Alt && key == Key.Right) return Run(shell.ForwardCommand);
        if (typing || modifiers != KeyModifiers.None) return false;
        if (key == Key.Space) return Run(shell.ContinueCommand);
        if (IsSearchKey(key) && !shell.IsBusy) { shell.OpenSearch(); return true; }
        if (key is >= Key.D1 and <= Key.D9 && !shell.IsBusy) return shell.Jump(key - Key.D0);
        if (key is >= Key.NumPad1 and <= Key.NumPad9 && !shell.IsBusy) return shell.Jump(key - Key.NumPad0);
        return false;
    }

    static bool Run(System.Windows.Input.ICommand command)
    {
        if (!command.CanExecute(null)) return false;
        command.Execute(null);
        return true;
    }
}
