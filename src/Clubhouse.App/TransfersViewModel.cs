using System.Collections.ObjectModel;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Market;
using Clubhouse.Core.Sessions;
using Clubhouse.Core.Simulation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Clubhouse.App;

/// <summary>A completed move in or out of your club.</summary>
public sealed record TransferRow(string Date, string Player, string From, string To, string Fee, string Kind, bool In)
{
    public string Direction => In ? "In" : "Out";
    public string DirectionKind => In ? "good" : "info";
}

/// <summary>One of your transfer-listed players, with a button to take him off the list.</summary>
public sealed record ListedRow(int Id, string Name, string Position, int Age, string Value, string Asking, System.Windows.Input.ICommand Unlist)
{
    public string PositionClass => Format.PositionClass(Position);
}

/// <summary>
/// Transfers: the window and your budgets, decisions waiting on you and what your recruitment department has done,
/// the players you have listed, and every move in and out of the club.
/// </summary>
public sealed partial class TransfersViewModel(ShellViewModel shell) : ActionPage(shell)
{
    public override string Title => "Transfers";
    public override IReadOnlyList<string> SubTabs { get; } = ["Activity", "Transfer list", "History"];
    public bool ShowActivity => SelectedSubTab == 0;
    public bool ShowListed => SelectedSubTab == 1;
    public bool ShowHistory => SelectedSubTab == 2;

    public ObservableCollection<StatTile> Tiles { get; } = [];
    public ObservableCollection<DecisionLink> Decisions { get; } = [];
    public ObservableCollection<LogRow> Activity { get; } = [];
    public ObservableCollection<ListedRow> Listed { get; } = [];
    public ObservableCollection<TransferRow> History { get; } = [];
    [ObservableProperty] public partial string? Empty { get; set; }
    [ObservableProperty] public partial bool HasDecisions { get; set; }

    protected override void SubTabChanged(int value)
    {
        base.SubTabChanged(value);
        OnPropertyChanged(nameof(ShowActivity));
        OnPropertyChanged(nameof(ShowListed));
        OnPropertyChanged(nameof(ShowHistory));
    }

    public override void Refresh(World world)
    {
        Tiles.Clear();
        Decisions.Clear();
        Activity.Clear();
        Listed.Clear();
        History.Clear();
        HasDecisions = false;
        if (world.Career?.Club is not { } id)
        {
            Empty = "You are not managing a club.";
            return;
        }
        Empty = null;
        var w = world;
        var club = w.Club(id);
        bool open = GameSimulator.InTransferWindow(w.Date);
        var closes = w.Date.Month == 1 ? new DateOnly(w.Date.Year, 1, 31) : new DateOnly(w.Date.Year, 8, 31);
        var opens = w.Date.Month >= 9 ? new DateOnly(w.Date.Year + 1, 1, 1) : new DateOnly(w.Date.Year, 7, 1);
        Tiles.Add(new StatTile("Transfer window", open ? "Open" : "Closed", open ? $"Closes {Format.ShortDate(closes)}" : $"Opens {Format.ShortDate(opens)}",
                               open ? "Bids and loans" : "Free agents only", open ? "good" : "neutral"));
        Tiles.Add(new StatTile("Transfer budget", Format.Money(club.TransferBudget), "Set by the board; half of every sale is added"));
        long bill = Economics.WeeklyWageBill(w, id);
        long room = club.WageBudget - bill;
        Tiles.Add(new StatTile("Wage room", Format.Money(Math.Max(0, room)), $"a week, of a {Format.Money(club.WageBudget)} budget",
                               room < 0 ? "Over budget" : null, room < 0 ? "bad" : "neutral"));
        int listed = w.ContractedPlayers(id).Count(p => p.Listed);
        Tiles.Add(new StatTile("Listed players", listed.ToString(System.Globalization.CultureInfo.InvariantCulture), "Cheaper for other clubs to buy"));

        var career = w.Career;
        foreach (var i in career.PendingDecisions.Where(i => i.Decision is DecisionKind.SignPlayer or DecisionKind.MakeBid or DecisionKind.SellPlayer or DecisionKind.LoanOut))
        {
            var entry = InboxEntry.From(i);
            Decisions.Add(new DecisionLink(entry, new RelayCommand(() => Shell.OpenInbox(entry.Id))));
        }
        HasDecisions = Decisions.Count > 0;
        foreach (var e in career.DepartmentLog.Where(e => e.Department == Department.Recruitment).Reverse().Take(40))
            Activity.Add(new LogRow(Format.ShortDate(e.Date), "Recruitment", e.Delegate, e.Action, e.Reason));

        foreach (var p in w.ContractedPlayers(id).Where(p => p.Listed).OrderBy(p => p.Position).ThenBy(p => p.LastName, StringComparer.Ordinal))
        {
            int pid = p.Id.Value;
            Listed.Add(new ListedRow(pid, p.FullName, p.Position.ToString(), p.Age(w.Date), Format.Money(Valuation.Value(w, p)), Format.Money(Valuation.AskingPrice(w, p)),
                new AsyncRelayCommand(() => Act(new SetListed(pid, false)))));
        }

        for (int i = w.Transfers.Count - 1; i >= 0; i--)
        {
            var t = w.Transfers[i];
            if (t.To != id && t.From != id) continue;
            string kind = t.Kind switch { TransferKind.Free => "Free transfer", TransferKind.Loan => "Loan", TransferKind.LoanReturn => "Loan ends", _ => "Transfer" };
            History.Add(new TransferRow(Format.ShortDate(t.Date), w.Players[t.Player.Value]?.FullName ?? w.PersonName(t.Player),
                t.From is { } f ? w.Club(f).Name : "Free agent", w.Club(t.To).Name, t.Fee > 0 ? Format.Money(t.Fee) : "-", kind, t.To == id));
        }
    }
}

/// <summary>A season-long loan, in or out.</summary>
public sealed record LoanRow(string Player, string Position, string Club, string Until, string WageShare, string Season)
{
    public string PositionClass => Format.PositionClass(Position);
}

/// <summary>Loans: players you have borrowed and players you have lent, until the end of the season.</summary>
public sealed partial class LoansViewModel : PageViewModel
{
    public override string Title => "Loans";
    public override IReadOnlyList<string> SubTabs { get; } = ["Borrowed", "Lent out"];
    public ObservableCollection<LoanRow> Loans { get; } = [];
    [ObservableProperty] public partial string? Empty { get; set; }
    [ObservableProperty] public partial string Summary { get; set; } = "";
    World? _world;

    protected override void SubTabChanged(int value)
    {
        if (_world is not null) Refresh(_world);
    }

    public override void Refresh(World world)
    {
        _world = world;
        Loans.Clear();
        if (world.Career?.Club is not { } id)
        {
            Empty = "You are not managing a club.";
            Summary = "";
            return;
        }
        bool borrowed = SelectedSubTab == 0;
        foreach (var l in world.Loans.Where(l => l.Active && (borrowed ? l.Borrower == id : l.Parent == id)))
        {
            var p = world.Player(l.Player);
            long wage = world.ActiveContract(p.Id)?.WeeklyWage ?? 0;
            Loans.Add(new LoanRow(p.FullName, p.Position.ToString(), world.Club(borrowed ? l.Parent : l.Borrower).Name, Format.ShortDate(l.End),
                $"{l.WageShare:0%} of {Format.Money(wage)}", $"{p.Apps} apps, {p.Goals} goals"));
        }
        Empty = Loans.Count > 0 ? null
            : borrowed ? "You have no players on loan. Ask to borrow one from Scouting while the window is open."
            : "None of your players is out on loan. Lend one from his panel in Squad while the window is open.";
        Summary = borrowed ? "Borrowed players play for you until 30 June; you pay the share of their wage shown."
                           : "Lent players play elsewhere until 30 June; the borrower pays the share of their wage shown.";
    }
}
