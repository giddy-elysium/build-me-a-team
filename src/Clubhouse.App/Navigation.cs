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

/// <summary>A page whose screen is not built yet: it says what it will hold and when.</summary>
public sealed class PlaceholderViewModel(string title, string purpose, string arrives) : PageViewModel
{
    public override string Title => title;
    public string Purpose => purpose;
    public string Arrives => arrives;
    public override void Refresh(World world) { }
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

/// <summary>A labelled group of sidebar entries.</summary>
public sealed record NavGroup(string Title, Area Area, IReadOnlyList<NavItem> Items)
{
    public string Label => Title.ToUpperInvariant();
}

/// <summary>One day of the week strip in the top bar.</summary>
public sealed record WeekDay(string Day, string Date, bool IsToday, string? Marker, CalendarKind Kind)
{
    public bool HasMarker => Marker is not null;
    public bool IsMatch => Kind == CalendarKind.Match;
    public bool NeedsYou => Kind == CalendarKind.NeedsYou;
}
