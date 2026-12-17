using Clubhouse.Core.Domain;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Clubhouse.App;

/// <summary>The five areas of the sidebar. Each has its own colour, used on page headers and inbox tiles only.</summary>
public enum Area { Today, Team, Club, Competition, You }

/// <summary>A screen in the sidebar.</summary>
public interface IPage
{
    string Title { get; }
    /// <summary>Pills under the page title (at most six); empty when the page has none.</summary>
    IReadOnlyList<string> SubTabs { get; }
    int SelectedSubTab { get; set; }
    /// <summary>Reread the world. Called on the UI thread while no command is running.</summary>
    void Refresh(World world);
}

/// <summary>The shared parts of a page: its title, and the selected sub-tab.</summary>
public abstract partial class PageViewModel : ViewModelBase, IPage
{
    public abstract string Title { get; }
    public virtual IReadOnlyList<string> SubTabs => [];
    public bool HasSubTabs => SubTabs.Count > 0;
    [ObservableProperty] public partial int SelectedSubTab { get; set; }
    public abstract void Refresh(World world);

    partial void OnSelectedSubTabChanged(int value) => SubTabChanged(value);

    /// <summary>A pill was picked: show its view.</summary>
    protected virtual void SubTabChanged(int value) { }
}

/// <summary>
/// A page that changes the world: it runs commands through the shell and shows what happened beside the form
/// that asked (and in the status bar).
/// </summary>
public abstract partial class ActionPage(ShellViewModel shell) : PageViewModel
{
    protected ShellViewModel Shell => shell;

    /// <summary>The last command's answer, in words.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFeedback))]
    public partial string? Feedback { get; set; }
    [ObservableProperty] public partial string FeedbackKind { get; set; } = "info";
    public bool HasFeedback => Feedback is not null;

    /// <summary>Run a command and show its answer.</summary>
    protected async Task<bool> Act(Clubhouse.Core.Sessions.GameCommand command)
    {
        var result = await shell.Act(command);
        Feedback = result.Message;
        FeedbackKind = result.Ok ? "good" : "bad";
        return result.Ok;
    }

    protected override void SubTabChanged(int value) => Feedback = null;
}

/// <summary>A choice in a drop-down: the value (an enum or an id, as a number) and its name.</summary>
public sealed record Choice(int Value, string Name, string? Hint = null)
{
    public override string ToString() => Name;
}

/// <summary>A labelled score out of <see cref="Max"/> with a bar (board confidence, staff quality and the like).</summary>
public sealed record Meter(string Name, double Value, string Text, double Max = 100)
{
    public string Kind => Value / Max >= 0.55 ? "good" : Value / Max >= 0.35 ? "warn" : "bad";
}

/// <summary>One sidebar entry: a page with its icon, area and keyboard shortcut, and an amber count when it needs you.</summary>
public sealed partial class NavItem(string title, string icon, Area area, IPage page, int? shortcut) : ObservableObject
{
    public string Title => title;
    /// <summary>The line icon's resource key, such as <c>Icon.Squad</c>.</summary>
    public string Icon => icon;
    public Area Area => area;
    public IPage Page => page;
    /// <summary>1 to 9: the number key that opens this page.</summary>
    public int? Shortcut => shortcut;
    public string ToolTip => shortcut is { } n ? $"{title} ({n})" : title;
    public string AreaName => area.ToString();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasBadge))]
    public partial int Badge { get; set; }
    public bool HasBadge => Badge > 0;

    [ObservableProperty] public partial bool IsSelected { get; set; }

    /// <summary>Opens this page (the shell sets it).</summary>
    public System.Windows.Input.ICommand? Open { get; internal set; }
}

/// <summary>
/// A labelled group of sidebar entries. A collapsible group shows only its header until it is opened, and stays open
/// until it is closed again; the shell opens it when one of its pages is shown, so the highlighted entry is never hidden.
/// </summary>
public sealed partial class NavGroup : ObservableObject
{
    public NavGroup(string title, Area area, IReadOnlyList<NavItem> items, bool collapsible = false)
    {
        Title = title;
        Area = area;
        Items = items;
        Collapsible = collapsible;
        IsExpanded = !collapsible;
        Toggle = new CommunityToolkit.Mvvm.Input.RelayCommand(() => IsExpanded = !IsExpanded || !Collapsible);
        foreach (var item in items)
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(NavItem.Badge)) Notify();
            };
    }

    public string Title { get; }
    public Area Area { get; }
    public IReadOnlyList<NavItem> Items { get; }
    public string Label => Title.ToUpperInvariant();

    /// <summary>Whether the header opens and closes the group; groups that are not collapsible are always open.</summary>
    public bool Collapsible { get; }

    /// <summary>Opens or closes the group (a collapsible one only).</summary>
    public System.Windows.Input.ICommand Toggle { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Badge), nameof(HasBadge))]
    public partial bool IsExpanded { get; set; }

    /// <summary>While closed, the group's badges added up, so nothing waiting is hidden.</summary>
    public int Badge => IsExpanded ? 0 : Items.Sum(i => i.Badge);
    public bool HasBadge => Badge > 0;

    void Notify()
    {
        OnPropertyChanged(nameof(Badge));
        OnPropertyChanged(nameof(HasBadge));
    }
}

/// <summary>One day of the week strip in the top bar.</summary>
public sealed record WeekDay(string Day, string Date, bool IsToday, string? Marker, CalendarKind Kind)
{
    public bool HasMarker => Marker is not null;
    public bool IsMatch => Kind == CalendarKind.Match;
    public bool NeedsYou => Kind == CalendarKind.NeedsYou;
}
