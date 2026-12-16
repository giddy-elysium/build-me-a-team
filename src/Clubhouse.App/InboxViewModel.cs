using System.Collections.ObjectModel;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Sessions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Clubhouse.App;

public sealed record InboxEntry(int Id, string Date, string Category, string Title, string Body, bool Read, bool NeedsAction, string? DecisionState,
                                string Icon = "Icon.Inbox", Area Area = Area.Today)
{
    /// <summary>A short note after the category in the list, so items waiting on the player stand out.</summary>
    public string ActionNote => NeedsAction ? " · needs a decision" : "";
    public string AreaName => Area.ToString();
    public bool HasDecisionState => DecisionState is not null;
    /// <summary>The decision chip's style: amber while it waits on you, otherwise neutral.</summary>
    public string DecisionChip => NeedsAction ? "warn" : "neutral";

    public static InboxEntry From(InboxItem i)
    {
        var (name, icon, area) = Describe(i.Category);
        return new(i.Id, Format.ShortDate(i.Date), name, i.Title, i.Body, i.Read, i.NeedsAction,
            i.Decision == DecisionKind.None ? null
            : i.Outcome switch
            {
                DecisionOutcome.Pending => i.Expires is { } e ? $"Waiting for your answer (until {Format.ShortDate(e)})" : "Waiting for your answer",
                DecisionOutcome.Approved => "You approved this.",
                DecisionOutcome.Rejected => "You rejected this.",
                DecisionOutcome.Expired => "This lapsed.",
                _ => "No longer needed.",
            }, icon, area);
    }

    /// <summary>The category's name, its tile icon and the area whose colour the tile takes.</summary>
    public static (string Name, string Icon, Area Area) Describe(InboxCategory c) => c switch
    {
        InboxCategory.Welcome => ("Welcome", "Icon.Home", Area.Today),
        InboxCategory.Board => ("Board", "Icon.Board", Area.Club),
        InboxCategory.Staff => ("Staff", "Icon.Staff", Area.Team),
        InboxCategory.Medical => ("Medical", "Icon.Medical", Area.Team),
        InboxCategory.FirstTeam => ("Match", "Icon.MatchCentre", Area.Team),
        InboxCategory.Recruitment => ("Transfers", "Icon.Transfers", Area.Club),
        InboxCategory.Contracts => ("Contracts", "Icon.Contract", Area.Club),
        InboxCategory.Jobs => ("Career", "Icon.Career", Area.You),
        InboxCategory.Finance => ("Finance", "Icon.Finances", Area.Club),
        _ => (c.ToString(), "Icon.Inbox", Area.Today),
    };
}

/// <summary>The inbox, newest first, filtered by the pills. Opening an unread item marks it read; decisions can be approved or rejected.</summary>
public sealed partial class InboxViewModel(ShellViewModel shell) : PageViewModel
{
    bool _refreshing;
    List<InboxEntry> _all = [];

    public override string Title => "Inbox";
    public override IReadOnlyList<string> SubTabs { get; } = ["All", "Needs you", "Unread"];
    public ObservableCollection<InboxEntry> Items { get; } = [];

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ApproveCommand), nameof(RejectCommand)), NotifyPropertyChangedFor(nameof(ShowDecision), nameof(HasSelection))]
    public partial InboxEntry? SelectedItem { get; set; }

    /// <summary>The selected item waits on the player: show Approve and Reject.</summary>
    public bool ShowDecision => SelectedItem is { NeedsAction: true };
    public bool HasSelection => SelectedItem is not null;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Summary))]
    public partial int Unread { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Summary))]
    public partial int Pending { get; set; }

    [ObservableProperty] public partial string? Empty { get; set; }

    public string Summary => $"{Unread} unread · {Pending} need{(Pending == 1 ? "s" : "")} you";

    public override void Refresh(World world)
    {
        _all.Clear();
        if (world.Career is { } career)
            for (int i = career.Inbox.Count - 1; i >= 0; i--) _all.Add(InboxEntry.From(career.Inbox[i]));
        Unread = _all.Count(i => !i.Read);
        Pending = _all.Count(i => i.NeedsAction);
        Filter();
    }

    protected override void SubTabChanged(int value) => Filter();

    void Filter()
    {
        int? keep = SelectedItem?.Id;
        _refreshing = true;
        try
        {
            Items.Clear();
            foreach (var e in _all)
                if (SelectedSubTab switch { 1 => e.NeedsAction, 2 => !e.Read, _ => true }) Items.Add(e);
            Empty = Items.Count > 0 ? null : SelectedSubTab switch
            {
                1 => "Nothing needs you. Press Continue.",
                2 => "You have read everything.",
                _ => "Nothing here yet.",
            };
            SelectedItem = keep is { } id ? Items.FirstOrDefault(i => i.Id == id) : null;
        }
        finally { _refreshing = false; }
        ApproveCommand.NotifyCanExecuteChanged();
        RejectCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Show an item (Continue opens the first item that stopped time). Shows every item if the filter hides it.</summary>
    public void Select(int id)
    {
        if (Items.All(i => i.Id != id) && SelectedSubTab != 0) SelectedSubTab = 0;
        SelectedItem = Items.FirstOrDefault(i => i.Id == id);
    }

    partial void OnSelectedItemChanged(InboxEntry? value)
    {
        if (_refreshing || value is not { Read: false }) return;
        _ = shell.Execute(new MarkRead(value.Id));
    }

    bool CanDecide() => SelectedItem is { NeedsAction: true } && !shell.IsLocked;

    [RelayCommand(CanExecute = nameof(CanDecide))]
    Task<Core.Clubs.CommandResult> Approve() => shell.Execute(new ResolveDecision(SelectedItem!.Id, Approve: true));

    [RelayCommand(CanExecute = nameof(CanDecide))]
    Task<Core.Clubs.CommandResult> Reject() => shell.Execute(new ResolveDecision(SelectedItem!.Id, Approve: false));
}
