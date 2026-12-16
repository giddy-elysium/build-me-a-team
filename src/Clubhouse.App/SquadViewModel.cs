using System.Collections.ObjectModel;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Market;
using Clubhouse.Core.Sessions;
using Clubhouse.Core.Simulation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Clubhouse.App;

/// <summary>One player in the squad grid. Numbers are numbers, so the grid sorts them properly.</summary>
public sealed record PlayerRow(
    int Id, string Name, string Position, int PositionOrder, int Age, double Ability, double Potential, int Fitness, int Morale,
    long WeeklyWage, string Wage, DateOnly? ContractEnd, string Contract, int Apps, int Goals, string Status)
{
    /// <summary>The chip style for the status: available is good, injured or banned is bad, the rest are information.</summary>
    public string StatusKind => KindOf(Status);
    public string PositionClass => Format.PositionClass(Position);

    public static string KindOf(string status) => status switch
    {
        "Available" => "good",
        _ when status.StartsWith("Injured", StringComparison.Ordinal) || status.StartsWith("Banned", StringComparison.Ordinal) => "bad",
        "Contract ending" => "warn",
        _ => "info",
    };
}

/// <summary>A labelled attribute (1 to 20) in the player panel.</summary>
public sealed record Rating(string Name, int Value)
{
    /// <summary>The bar's share of its full width.</summary>
    public double Share => Value / 20.0;
}

/// <summary>The detail panel for a picked player.</summary>
public sealed record PlayerCard(int Id, string Name, string Position, string Summary, string Status, string StatusKind,
                                string Contract, string Value, string Season, IReadOnlyList<Rating> Attributes)
{
    public string PositionClass => Format.PositionClass(Position);
    /// <summary>He is under contract to you (not a loanee from another club), so you can list, renew or lend him.</summary>
    public bool Yours { get; init; }
    public bool Listed { get; init; }
    public string ListText => Listed ? "Take off the transfer list" : "Put on the transfer list";
    /// <summary>The least he will sign a new contract for.</summary>
    public string WageDemand { get; init; } = "";
}

/// <summary>The player's squad: everyone playing for the club, including loanees, with their contract and fitness.</summary>
public sealed partial class SquadViewModel(ShellViewModel shell) : ActionPage(shell)
{
    World? _world;
    readonly List<PlayerRow> _all = [];

    // The panel's forms: renew the picked player, or lend him out.
    [ObservableProperty] public partial decimal RenewWage { get; set; }
    [ObservableProperty] public partial decimal RenewYears { get; set; } = 2;
    public ObservableCollection<Choice> LoanClubs { get; } = [];
    [ObservableProperty] public partial Choice? LoanClub { get; set; }
    /// <summary>Percent of his wage the borrower pays.</summary>
    [ObservableProperty] public partial decimal LoanShare { get; set; } = 75;

    public override string Title => "Squad";
    public override IReadOnlyList<string> SubTabs { get; } = ["Everyone", "Goalkeepers", "Defenders", "Midfielders", "Forwards", "Unavailable"];
    public ObservableCollection<PlayerRow> Players { get; } = [];
    [ObservableProperty] public partial string? Empty { get; set; }
    [ObservableProperty] public partial string Summary { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial PlayerRow? SelectedPlayer { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanManage), nameof(ListText), nameof(WageDemand))]
    public partial PlayerCard? Card { get; set; }
    /// <summary>The picked player is under contract to you, so the panel shows list, renew and lend.</summary>
    public bool CanManage => Card?.Yours == true;
    public string ListText => Card?.ListText ?? "";
    public string WageDemand => Card?.WageDemand ?? "";
    public bool HasSelection => SelectedPlayer is not null;

    public override void Refresh(World world)
    {
        _world = world;
        _all.Clear();
        if (world.Career?.Club is not { } clubId)
        {
            Empty = "You are not managing a club. Apply for jobs from Career and jobs.";
            Summary = "";
            Filter();
            return;
        }
        Empty = null;
        var today = world.Date;
        foreach (var p in world.Squad(clubId).OrderBy(p => p.Position).ThenByDescending(p => p.Ability).ThenBy(p => p.Id.Value))
        {
            var contract = world.ActiveContract(p.Id);
            _all.Add(new PlayerRow(
                p.Id.Value, p.FullName, p.Position.ToString(), (int)p.Position, p.Age(today), Math.Round(p.Ability, 1),
                Math.Round(Math.Max(p.Ability, p.Potential), 1), (int)Math.Round(p.Fitness), (int)Math.Round(p.Morale),
                contract?.WeeklyWage ?? 0, contract is null ? "-" : Format.Money(contract.WeeklyWage),
                contract?.End, contract is null ? "-" : contract.End.Year.ToString(System.Globalization.CultureInfo.InvariantCulture), p.Apps, p.Goals, StatusOf(world, p)));
        }
        int available = _all.Count(r => world.Player(new PersonId(r.Id)).IsAvailable(today));
        Summary = $"{_all.Count} players, {available} available. Wage bill {Format.Money(_all.Sum(r => r.WeeklyWage))} a week.";

        // Clubs to lend to: everyone else, nearest division first
        int? keepClub = LoanClub?.Value;
        LoanClubs.Clear();
        foreach (var c in world.Clubs.Where(c => c.Id != clubId).OrderBy(c => world.Tier(c.Id)).ThenBy(c => c.Name, StringComparer.Ordinal))
            LoanClubs.Add(new Choice(c.Id.Value, c.Name, world.Competition(c.Competition).Name));
        LoanClub = LoanClubs.FirstOrDefault(o => o.Value == keepClub)
                   ?? LoanClubs.FirstOrDefault(o => world.Tier(new ClubId(o.Value)) == world.Tier(clubId) + 1) ?? LoanClubs.FirstOrDefault();
        Filter();
    }

    /// <summary>The player's status in a few words: unavailable reasons first, then loans, the list and contracts.</summary>
    public static string StatusOf(World world, Player p)
    {
        var today = world.Date;
        var contract = world.ActiveContract(p.Id);
        return p.InjuredUntil is { } inj && inj > today ? $"Injured until {Format.ShortDate(inj)}"
            : p.BanMatches > 0 ? $"Banned for {p.BanMatches} match{(p.BanMatches == 1 ? "" : "es")}"
            : p.LoanId is { } l ? $"On loan from {world.Club(world.Loans[l].Parent).ShortName}"
            : p.Listed ? "Transfer-listed"
            : contract is not null && contract.End <= new DateOnly(world.SeasonYear + 1, 6, 30) ? "Contract ending"
            : "Available";
    }

    protected override void SubTabChanged(int value)
    {
        base.SubTabChanged(value);
        Filter();
    }

    partial void OnSelectedPlayerChanged(PlayerRow? value)
    {
        Card = value is null || _world is null ? null : CardFor(_world, value.Id);
        if (Card is null || _world?.Career?.Club is not { } club) return;
        Feedback = null;
        var p = _world.Player(new PersonId(Card.Id));
        RenewWage = Math.Max(_world.ActiveContract(p.Id)?.WeeklyWage ?? 0, Economics.MarketWage(_world, p.Ability, club));
    }

    [RelayCommand]
    async Task ToggleListed()
    {
        if (Card is { } card) await Act(new SetListed(card.Id, !card.Listed));
    }

    [RelayCommand]
    async Task Renew()
    {
        if (Card is { } card) await Act(new RenewContract(card.Id, (long)RenewWage, (int)RenewYears));
    }

    [RelayCommand]
    async Task LendOut()
    {
        if (Card is { } card && LoanClub is { } to) await Act(new LoanOut(card.Id, to.Value, (double)LoanShare / 100));
    }

    void Filter()
    {
        int? keep = SelectedPlayer?.Id;
        Players.Clear();
        foreach (var r in _all)
        {
            bool show = SelectedSubTab switch
            {
                1 => r.Position == "GK",
                2 => r.Position == "DF",
                3 => r.Position == "MF",
                4 => r.Position == "FW",
                5 => r.StatusKind == "bad",
                _ => true,
            };
            if (show) Players.Add(r);
        }
        SelectedPlayer = keep is { } id ? Players.FirstOrDefault(p => p.Id == id) : null;
        if (SelectedPlayer is { } sel && _world is not null) Card = CardFor(_world, sel.Id);
    }

    internal static PlayerCard CardFor(World w, int id)
    {
        var p = w.Player(new PersonId(id));
        var contract = w.ActiveContract(p.Id);
        string status = StatusOf(w, p);
        Rating[] attrs = p.Position == Position.GK
            ? [new("Goalkeeping", p.Goalkeeping), new("Positioning", p.Positioning), new("Passing", p.Passing), new("Stamina", p.Stamina), new("Pace", p.Pace), new("Aggression", p.Aggression)]
            : [new("Finishing", p.Finishing), new("Passing", p.Passing), new("Tackling", p.Tackling), new("Pace", p.Pace), new("Stamina", p.Stamina), new("Positioning", p.Positioning), new("Aggression", p.Aggression)];
        return new PlayerCard(id, p.FullName, p.Position.ToString(),
            $"Age {p.Age(w.Date)} · ability {p.Ability:0.0} · potential {Math.Max(p.Ability, p.Potential):0.0}",
            status, PlayerRow.KindOf(status),
            contract is null ? "No contract" : $"{Format.Money(contract.WeeklyWage)} a week until {Format.ShortDate(contract.End)}",
            Format.Money(Valuation.Value(w, p)),
            $"{p.Apps} appearances, {p.Goals} goals · fitness {p.Fitness:0} · morale {p.Morale:0}",
            attrs)
        {
            Yours = w.Career?.Club is { } mine && w.ContractClub(p) == mine && p.LoanId is null,
            Listed = p.Listed,
            WageDemand = w.Career?.Club is { } club ? $"He wants at least {Format.Money(Economics.MarketWage(w, p.Ability, club))} a week." : "",
        };
    }
}
