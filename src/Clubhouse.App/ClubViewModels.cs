using System.Collections.ObjectModel;
using Clubhouse.Core.Boards;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Sessions;
using Clubhouse.Core.Simulation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StadiumRules = Clubhouse.Core.Clubs.Stadium;

namespace Clubhouse.App;

/// <summary>A sum of money in one category: income is positive, spending negative.</summary>
public sealed record MoneyRow(string Name, long Amount)
{
    public string Text => Format.Money(Amount);
    public bool Income => Amount >= 0;
}

/// <summary>One posting on the club's account.</summary>
public sealed record TxnRow(string Date, string Category, long Amount)
{
    public string Text => Format.Money(Amount);
    public bool Income => Amount >= 0;
}

/// <summary>Finances: the balance, budgets and wage bill, and the season's income and spending by category.</summary>
public sealed partial class FinancesViewModel : PageViewModel
{
    World? _world;

    public override string Title => "Finances";
    public override IReadOnlyList<string> SubTabs { get; } = ["This season", "Transactions"];
    public bool ShowSummary => SelectedSubTab == 0;
    public bool ShowTransactions => SelectedSubTab == 1;

    public ObservableCollection<StatTile> Tiles { get; } = [];
    public ObservableCollection<MoneyRow> Income { get; } = [];
    public ObservableCollection<MoneyRow> Spending { get; } = [];
    public ObservableCollection<MoneyRow> Wages { get; } = [];
    public ObservableCollection<TxnRow> Transactions { get; } = [];
    [ObservableProperty] public partial string? Empty { get; set; }
    [ObservableProperty] public partial string Net { get; set; } = "";
    [ObservableProperty] public partial string SeasonTitle { get; set; } = "";

    protected override void SubTabChanged(int value)
    {
        OnPropertyChanged(nameof(ShowSummary));
        OnPropertyChanged(nameof(ShowTransactions));
    }

    public static string CategoryName(FinanceCategory c) => c switch
    {
        FinanceCategory.GateReceipts => "Gate receipts",
        FinanceCategory.CentralDistribution => "TV and central money",
        FinanceCategory.MeritPayment => "Prize money",
        FinanceCategory.Commercial => "Commercial",
        FinanceCategory.PlayerWages => "Player wages",
        FinanceCategory.StaffWages => "Staff wages",
        FinanceCategory.TransferFee => "Transfer fees",
        FinanceCategory.Construction => "Building work",
        FinanceCategory.Maintenance => "Ground maintenance",
        FinanceCategory.Severance => "Severance",
        FinanceCategory.SigningOn => "Agents and signing-on",
        _ => "Running costs",
    };

    public override void Refresh(World world)
    {
        _world = world;
        Tiles.Clear();
        Income.Clear();
        Spending.Clear();
        Wages.Clear();
        Transactions.Clear();
        if (world.Career?.Club is not { } id)
        {
            Empty = "You are not managing a club.";
            Net = "";
            SeasonTitle = "";
            return;
        }
        Empty = null;
        var club = world.Club(id);
        var comp = world.Competition(club.Competition);
        long bill = Economics.WeeklyWageBill(world, id);
        Tiles.Add(new StatTile("Balance", Format.Money(club.Balance), "In the bank", club.Balance < 0 ? "In debt" : null, club.Balance < 0 ? "bad" : "neutral"));
        Tiles.Add(new StatTile("Transfer budget", Format.Money(club.TransferBudget), "Left to spend on fees"));
        Tiles.Add(new StatTile("Wages a week", Format.Money(bill), $"Budget {Format.Money(club.WageBudget)}",
                               bill > club.WageBudget ? "Over budget" : "Within budget", bill > club.WageBudget ? "bad" : "good"));
        Tiles.Add(new StatTile("Expected revenue", Format.Money(Economics.ProjectedSeasonRevenue(club, comp)), "This season: gates, TV and commercial"));

        var from = new DateOnly(world.SeasonYear, 7, 1);
        SeasonTitle = $"Season {world.SeasonYear}/{(world.SeasonYear + 1) % 100:00} so far";
        var sums = new Dictionary<FinanceCategory, long>();
        foreach (var t in world.Finance)
            if (t.Club == id && t.Date >= from) sums[t.Category] = sums.GetValueOrDefault(t.Category) + t.Amount;
        foreach (var (cat, amount) in sums.OrderByDescending(kv => Math.Abs(kv.Value)))
            (amount >= 0 ? Income : Spending).Add(new MoneyRow(CategoryName(cat), amount));
        long net = sums.Values.Sum();
        Net = $"{(net >= 0 ? "Profit" : "Loss")} so far: {Format.Money(net)}";

        Wages.Add(new MoneyRow("Players", -Economics.PlayerWageBill(world, id)));
        Wages.Add(new MoneyRow("Staff and manager", -Economics.StaffWageBill(world, id)));

        for (int i = world.Finance.Count - 1; i >= 0 && Transactions.Count < 300; i--)
        {
            var t = world.Finance[i];
            if (t.Club == id) Transactions.Add(new TxnRow(Format.ShortDate(t.Date), CategoryName(t.Category), t.Amount));
        }
    }
}

/// <summary>A stand of the ground.</summary>
public sealed record StandRow(string Name, int Capacity, string Status, string StatusKind, string Condition)
{
    public string CapacityText => Capacity.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>A building project: in progress, finished or turned down by the board.</summary>
public sealed record ProjectRow(string Stand, string Seats, string Cost, string Dates, string Status, string StatusKind);

/// <summary>Stadium: the four stands, attendances, building work, and a quote to expand a stand.</summary>
public sealed partial class StadiumViewModel(ShellViewModel shell) : ActionPage(shell)
{
    World? _world;

    public override string Title => "Stadium";
    public ObservableCollection<StandRow> Stands { get; } = [];
    public ObservableCollection<ProjectRow> Projects { get; } = [];
    public ObservableCollection<StatTile> Tiles { get; } = [];
    public ObservableCollection<Choice> Sides { get; } = [];
    [ObservableProperty] public partial string? Empty { get; set; }
    [ObservableProperty] public partial Choice? Side { get; set; }
    [ObservableProperty] public partial decimal Seats { get; set; } = 2_000;
    [ObservableProperty] public partial string Quote { get; set; } = "";
    /// <summary>Whether the board has to agree, and what it would say.</summary>
    [ObservableProperty] public partial string Approval { get; set; } = "";
    [ObservableProperty] public partial string ApprovalKind { get; set; } = "neutral";
    /// <summary>Why no expansion can start now (one is under way), or null.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanBuild))] public partial string? Busy { get; set; }
    public bool CanBuild => Busy is null && Empty is null;

    partial void OnSideChanged(Choice? value) => Price();
    partial void OnSeatsChanged(decimal value) => Price();

    public override void Refresh(World world)
    {
        _world = world;
        Stands.Clear();
        Projects.Clear();
        Tiles.Clear();
        if (world.Career?.Club is not { } id)
        {
            Empty = "You are not managing a club.";
            OnPropertyChanged(nameof(CanBuild));
            return;
        }
        Empty = null;
        var club = world.Club(id);
        foreach (var s in club.Stands)
            Stands.Add(new StandRow($"{s.Side} Stand", s.Capacity,
                s.Status switch { StandStatus.UnderConstruction => $"Building: {s.ClosedSeats:N0} seats closed", StandStatus.Closed => "Closed", _ => "Open" },
                s.Status == StandStatus.Open ? "good" : "warn", $"{s.Condition:0%}"));

        var home = world.Fixtures.Where(f => f.Played && f.Home == id && f.SeasonYear == world.SeasonYear).ToList();
        int full = home.Count(f => f.Attendance >= club.TotalOpenCapacity * 0.95);
        Tiles.Add(new StatTile("Capacity", club.TotalOpenCapacity.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), "Seats open today"));
        Tiles.Add(new StatTile("Average crowd", home.Count == 0 ? "-" : home.Average(f => f.Attendance).ToString("N0", System.Globalization.CultureInfo.InvariantCulture),
                               home.Count == 0 ? "No home games yet this season" : $"{home.Count} home games this season"));
        Tiles.Add(new StatTile("Sold out", $"{full} of {home.Count}", "Home games at 95% or more", full * 4 >= Math.Max(1, home.Count) * 3 && home.Count > 0 ? "Demand for more seats" : null, "good"));

        foreach (var p in world.Projects.Where(p => p.Club == id).Reverse())
            Projects.Add(new ProjectRow($"{p.Stand} Stand", $"{p.AddedSeats:N0} seats", Format.Money(p.Cost),
                p.Status == ProjectStatus.Rejected ? Format.ShortDate(p.Start) : $"{Format.ShortDate(p.Start)} to {Format.ShortDate(p.End)}",
                p.Status switch { ProjectStatus.InProgress => "Under way", ProjectStatus.Complete => "Finished", _ => "Board said no" },
                p.Status switch { ProjectStatus.InProgress => "info", ProjectStatus.Complete => "good", _ => "bad" }));
        var running = world.Projects.FirstOrDefault(p => p.Club == id && p.Status == ProjectStatus.InProgress);
        Busy = running is null ? null : $"The {running.Stand} Stand work finishes on {Format.ShortDate(running.End)}. One project at a time.";

        int? keep = Side?.Value;
        Sides.Clear();
        foreach (var s in club.Stands.OrderBy(s => s.Capacity))
            Sides.Add(new Choice((int)s.Side, $"{s.Side} Stand", $"{s.Capacity:N0} seats"));
        Side = Sides.FirstOrDefault(o => o.Value == keep) ?? Sides.FirstOrDefault();
        Price();
    }

    void Price()
    {
        if (_world?.Career?.Club is not { } id || Side is not { } side) { Quote = ""; Approval = ""; return; }
        int seats = (int)Seats;
        var q = StadiumRules.Price(_world, id, (StandSide)side.Value, seats);
        Quote = $"{seats:N0} seats cost {Format.Money(q.Cost)} and take {q.Days} days (ready by {Format.ShortDate(_world.Date.AddDays(q.Days))}). " +
                $"Half the stand, {q.ClosedSeats:N0} seats, is closed while the work goes on.";
        long authority = StadiumRules.Authority(_world.Tier(id));
        if (q.Cost <= authority)
        {
            Approval = $"Within your authority of {Format.Money(authority)}: you can go ahead.";
            ApprovalKind = "good";
        }
        else
        {
            var (ok, reason) = StadiumRules.BoardDecision(_world, id, q.Cost);
            Approval = $"Above your {Format.Money(authority)} authority, so the board decides. {reason}";
            ApprovalKind = ok ? "warn" : "bad";
        }
    }

    [RelayCommand]
    async Task Expand()
    {
        if (Side is { } side) await Act(new ExpandStand((StandSide)side.Value, (int)Seats));
    }
}

/// <summary>One of the board's objectives for the season, with how it is going.</summary>
public sealed record ObjectiveRow(string Text, string Importance, string Status, string StatusKind);

/// <summary>
/// Board: its confidence in you and why (as of its last weekly review), the season's objectives, its character, and
/// the four rules under which it dismisses a manager.
/// </summary>
public sealed partial class BoardViewModel : PageViewModel
{
    public override string Title => "Board";
    public ObservableCollection<Meter> Confidence { get; } = [];
    public ObservableCollection<ObjectiveRow> Objectives { get; } = [];
    public ObservableCollection<Rating> Character { get; } = [];
    public ObservableCollection<string> Warnings { get; } = [];
    public IReadOnlyList<string> Rules { get; } = [.. Enum.GetValues<BoardRoom.Rule>().Select(BoardRoom.RuleText)];
    [ObservableProperty] public partial string? Empty { get; set; }
    [ObservableProperty] public partial string Overall { get; set; } = "";
    [ObservableProperty] public partial string Mood { get; set; } = "";
    [ObservableProperty] public partial string MoodKind { get; set; } = "neutral";
    [ObservableProperty] public partial string Expectation { get; set; } = "";
    [ObservableProperty] public partial string Recent { get; set; } = "";
    [ObservableProperty] public partial bool HasWarnings { get; set; }

    public override void Refresh(World world)
    {
        Confidence.Clear();
        Objectives.Clear();
        Character.Clear();
        Warnings.Clear();
        if (world.Career?.Club is not { } id)
        {
            Empty = "You are not managing a club.";
            HasWarnings = false;
            return;
        }
        Empty = null;
        var club = world.Club(id);
        var b = club.Board;
        var comp = world.Competition(club.Competition);
        Overall = $"{b.Confidence:0}";
        Mood = HomeViewModel.BoardWord(b.Confidence);
        MoodKind = b.Confidence >= 55 ? "good" : b.Confidence >= 35 ? "warn" : "bad";
        // The stored components are the board's last weekly review: reading them changes nothing.
        Confidence.Add(new Meter("Results", b.Results, "60% of its view: points against what this squad should get"));
        Confidence.Add(new Meter("Finances", b.Finances, "25%: wage spend against budget, and the balance"));
        Confidence.Add(new Meter("Objectives", b.ObjectivesScore, "15%: how the season's targets are going"));

        foreach (var o in b.Objectives)
            Objectives.Add(new ObjectiveRow(o.Text, o.Importance.ToString(),
                o.Status switch { ObjectiveStatus.OnTrack => "On track", ObjectiveStatus.AtRisk => "At risk", ObjectiveStatus.Failed => "Failed", _ => "Achieved" },
                o.Status switch { ObjectiveStatus.OnTrack => "good", ObjectiveStatus.AtRisk => "warn", ObjectiveStatus.Failed => "bad", _ => "good" }));

        Character.Add(new Rating("Ambition", b.Ambition));
        Character.Add(new Rating("Patience", b.Patience));
        Character.Add(new Rating("Prudence", b.Prudence));
        Character.Add(new Rating("Wealth", b.Wealth));

        Expectation = $"The board ranked the squad {BoardRoom.Ordinal(b.SquadRank + 1)} of {comp.Clubs.Count} in the {comp.Name} and expects about {b.ExpectedPpg:0.00} points a game.";
        Recent = b.RecentPoints.Count == 0 ? "No league matches yet under you."
            : $"{b.RecentPoints.Sum(x => x)} points from your last {b.RecentPoints.Count} league games ({b.MatchesInCharge} in charge).";

        if (b.UltimatumMatchesLeft is { } left) Warnings.Add($"Ultimatum: improve within {left} more match{(left == 1 ? "" : "es")}, or confidence below 20 ends your job.");
        if (b.WarningSent) Warnings.Add("The board has warned you that it is concerned.");
        if (b.WageWarningSent) Warnings.Add($"Wage warning: spend above 130% of budget for two more months ends your job ({b.WageBreachMonths} so far).");
        if (b.MatchesInCharge < BoardRoom.ProtectedMatches) Warnings.Add($"You are safe from dismissal for your first {BoardRoom.ProtectedMatches} matches ({b.MatchesInCharge} played).");
        HasWarnings = Warnings.Count > 0;
    }
}
