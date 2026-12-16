using System.Collections.ObjectModel;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Market;
using Clubhouse.Core.Sessions;
using Clubhouse.Core.Simulation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Clubhouse.App;

/// <summary>A player in the search results, as your chief scout judges him.</summary>
public sealed record ScoutRow(int Id, string Name, string Position, int PositionOrder, int Age, string Club, double Ability, double Potential,
                              long AskingAmount, string Asking, string Status)
{
    public string PositionClass => Format.PositionClass(Position);
    public string StatusKind => KindOf(Status);
    /// <summary>The status in a word, for the grid.</summary>
    public string ShortStatus => Status switch { "Free agent" => "Free", "Under contract" => "Contract", "Transfer-listed" => "Listed", _ => Status };

    public static string KindOf(string status) => status switch
    {
        "Free agent" or "Transfer-listed" => "good",
        _ when status.StartsWith("Injured", StringComparison.Ordinal) => "bad",
        "On loan" => "neutral",
        _ => "info",
    };
}

/// <summary>The detail panel for a scouted player: the report, the price, and what you can do.</summary>
public sealed record ScoutCard(int Id, string Name, string Position, string Summary, string Club, string Report, string Contract,
                               string Value, string Price, string WageDemand, string Status, string StatusKind, IReadOnlyList<Rating> Attributes)
{
    public string PositionClass => Format.PositionClass(Position);
    public bool CanBid { get; init; }
    public bool CanLoan { get; init; }
    public bool CanSign { get; init; }
    /// <summary>Why none of the actions is open, or null.</summary>
    public string? Blocked { get; init; }
    public bool IsBlocked => Blocked is not null;
}

/// <summary>
/// Scouting: every player in the world outside your club, searched by name and position, with ability as your chief
/// scout judges it. Bid, ask to borrow, or sign a free agent from the panel.
/// </summary>
public sealed partial class ScoutingViewModel(ShellViewModel shell) : ActionPage(shell)
{
    /// <summary>The most rows the list shows; narrow the search to see others.</summary>
    public const int MaxRows = 200;

    World? _world;

    public override string Title => "Scouting";
    public override IReadOnlyList<string> SubTabs { get; } = ["Everyone", "Goalkeepers", "Defenders", "Midfielders", "Forwards", "Free agents"];

    public ObservableCollection<ScoutRow> Players { get; } = [];
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial bool ListedOnly { get; set; }
    /// <summary>Hide players older than this (0 shows everyone).</summary>
    [ObservableProperty] public partial decimal MaxAge { get; set; }
    public IReadOnlyList<Choice> AgeLimits { get; } =
        [new(0, "Any age"), new(19, "19 and under"), new(21, "21 and under"), new(23, "23 and under"), new(25, "25 and under"), new(29, "29 and under"), new(32, "32 and under")];
    /// <summary>The age drop-down: sets <see cref="MaxAge"/>.</summary>
    [ObservableProperty] public partial Choice? AgeLimit { get; set; }

    partial void OnAgeLimitChanged(Choice? value) => MaxAge = value?.Value ?? 0;
    [ObservableProperty] public partial string Summary { get; set; } = "";
    [ObservableProperty] public partial string? Empty { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection))] public partial ScoutRow? SelectedPlayer { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanBid), nameof(CanLoan), nameof(CanSign), nameof(Blocked), nameof(IsBlocked), nameof(NeedsTerms))]
    public partial ScoutCard? Card { get; set; }
    public bool CanBid => Card?.CanBid == true;
    public bool CanLoan => Card?.CanLoan == true;
    public bool CanSign => Card?.CanSign == true;
    /// <summary>A bid or a free signing needs a wage and a length of contract.</summary>
    public bool NeedsTerms => CanBid || CanSign;
    public string Blocked => Card?.Blocked ?? "";
    public bool IsBlocked => Card?.IsBlocked == true;
    public bool HasSelection => SelectedPlayer is not null;

    // The panel's forms
    [ObservableProperty] public partial decimal Fee { get; set; }
    [ObservableProperty] public partial decimal Wage { get; set; }
    [ObservableProperty] public partial decimal Years { get; set; } = 3;
    /// <summary>Percent of his wage you pay while he is on loan.</summary>
    [ObservableProperty] public partial decimal LoanShare { get; set; } = 50;

    protected override void SubTabChanged(int value)
    {
        base.SubTabChanged(value);
        Find();
    }

    partial void OnSearchChanged(string value) => Find();
    partial void OnListedOnlyChanged(bool value) => Find();
    partial void OnMaxAgeChanged(decimal value) => Find();

    public override void Refresh(World world)
    {
        _world = world;
        Find();
    }

    void Find()
    {
        if (_world is not { } w) return;
        int? keep = SelectedPlayer?.Id;
        Players.Clear();
        if (w.Career?.Club is not { } mine)
        {
            Empty = "Scouting needs a club: you are out of work.";
            Summary = "";
            SelectedPlayer = null;
            return;
        }
        Empty = null;
        string text = Search.Trim();
        var today = w.Date;
        var matches = new List<(Player P, Scouting.Estimate E)>();
        foreach (var p in w.ActivePlayers)
        {
            if (w.ContractClub(p) == mine) continue;
            bool show = SelectedSubTab switch
            {
                1 => p.Position == Position.GK,
                2 => p.Position == Position.DF,
                3 => p.Position == Position.MF,
                4 => p.Position == Position.FW,
                5 => p.Club is null,
                _ => true,
            };
            if (!show || (ListedOnly && !p.Listed) || (MaxAge > 0 && p.Age(today) > MaxAge)) continue;
            if (text.Length > 0 && !p.FullName.Contains(text, StringComparison.OrdinalIgnoreCase)
                && !(w.ContractClub(p) is { } c && w.Club(c).Name.Contains(text, StringComparison.OrdinalIgnoreCase))) continue;
            matches.Add((p, Scouting.Judge(w, mine, p)));
        }
        foreach (var (p, e) in matches.OrderByDescending(m => m.E.Ability).ThenBy(m => m.P.Id.Value).Take(MaxRows))
        {
            long asking = p.Club is null ? 0 : Valuation.AskingPrice(w, p);
            Players.Add(new ScoutRow(p.Id.Value, p.FullName, p.Position.ToString(), (int)p.Position, p.Age(today),
                ClubOf(w, p), Math.Round(e.Ability, 1), Math.Round(Math.Max(e.Ability, e.Potential), 1),
                asking, p.Club is null ? "Free" : Format.Money(asking), StatusOf(w, p)));
        }
        double sd = Scouting.ErrorSd(Staffing.Quality(w, mine, StaffRole.ChiefScout));
        Summary = (matches.Count > MaxRows ? $"The best {MaxRows} of {matches.Count:N0} players, as your scout judges them." : $"{matches.Count:N0} players.")
                  + $" Reports are within about ±{sd:0.0} of the truth.";
        SelectedPlayer = keep is { } id ? Players.FirstOrDefault(r => r.Id == id) : null;
        if (SelectedPlayer is { } sel) Card = CardFor(w, sel.Id);
    }

    static string ClubOf(World w, Player p) => p.Club is { } c ? w.Club(c).Name : "Free agent";

    static string StatusOf(World w, Player p)
        => p.Club is null ? "Free agent"
         : p.InjuredUntil is { } inj && inj > w.Date ? "Injured"
         : p.LoanId is not null ? "On loan"
         : p.Listed ? "Transfer-listed"
         : "Under contract";

    partial void OnSelectedPlayerChanged(ScoutRow? value)
    {
        Feedback = null;
        Card = value is null || _world is null ? null : CardFor(_world, value.Id);
        if (Card is null || _world?.Career?.Club is not { } mine) return;
        var p = _world.Player(new PersonId(Card.Id));
        Fee = p.Club is null ? 0 : Valuation.AskingPrice(_world, p);
        Wage = Economics.MarketWage(_world, p.Ability, mine);
    }

    internal static ScoutCard CardFor(World w, int id)
    {
        var p = w.Player(new PersonId(id));
        var mine = w.Career!.Club!.Value;
        var e = Scouting.Judge(w, mine, p);
        double sd = Scouting.ErrorSd(Staffing.Quality(w, mine, StaffRole.ChiefScout));
        var contract = w.ActiveContract(p.Id);
        string status = StatusOf(w, p);
        bool window = GameSimulator.InTransferWindow(w.Date);
        bool free = p.Club is null;
        bool onLoan = p.LoanId is not null;
        bool willing = Valuation.WillingToJoin(w, p, mine);
        string? blocked = free ? null
            : onLoan ? $"He is on loan until {Format.ShortDate(w.Loans[p.LoanId!.Value].End)}."
            : !window ? "The transfer window is closed. It opens on 1 July and 1 January; free agents can be signed at any time."
            : !willing ? $"He won't drop down to the {w.Competition(w.Club(mine).Competition).Name}."
            : null;
        // The scout's view of the attributes: blurred the same way as his ability, so a poor scout sees a vague picture.
        int Blur(byte v) => (int)Math.Clamp(Math.Round(v + (e.Ability - p.Ability)), 1, 20);
        Rating[] attrs = p.Position == Position.GK
            ? [new("Goalkeeping", Blur(p.Goalkeeping)), new("Positioning", Blur(p.Positioning)), new("Passing", Blur(p.Passing)), new("Pace", Blur(p.Pace))]
            : [new("Finishing", Blur(p.Finishing)), new("Passing", Blur(p.Passing)), new("Tackling", Blur(p.Tackling)), new("Pace", Blur(p.Pace)),
               new("Stamina", Blur(p.Stamina)), new("Positioning", Blur(p.Positioning))];
        long wage = Economics.MarketWage(w, p.Ability, mine);
        return new ScoutCard(id, p.FullName, p.Position.ToString(),
            $"Age {p.Age(w.Date)} · {p.Apps} appearances, {p.Goals} goals this season",
            ClubOf(w, p),
            $"Ability about {e.Ability:0.0} (±{sd:0.0}), potential about {Math.Max(e.Ability, e.Potential):0.0}.",
            contract is null ? "No contract" : $"{Format.Money(contract.WeeklyWage)} a week until {Format.ShortDate(contract.End)}",
            Format.Money(Valuation.Value(w, p)),
            free ? "No fee: he is a free agent." : $"{w.Club(w.ContractClub(p)!.Value).Name} want about {Format.Money(Valuation.AskingPrice(w, p))}.",
            $"He wants at least {Format.Money(wage)} a week to join you.",
            status, ScoutRow.KindOf(status), attrs)
        {
            CanSign = free,
            CanBid = blocked is null && !free,
            CanLoan = blocked is null && !free,
            Blocked = blocked,
        };
    }

    [RelayCommand]
    async Task Bid()
    {
        if (Card is { CanBid: true } card) await Act(new MakeBid(card.Id, (long)Fee, (long)Wage, (int)Years));
    }

    [RelayCommand]
    async Task Borrow()
    {
        if (Card is { CanLoan: true } card) await Act(new LoanIn(card.Id, (double)LoanShare / 100));
    }

    [RelayCommand]
    async Task Sign()
    {
        if (Card is { CanSign: true } card) await Act(new SignFreeAgent(card.Id, (long)Wage, (int)Years));
    }
}
