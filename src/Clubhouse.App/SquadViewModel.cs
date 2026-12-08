using System.Collections.ObjectModel;
using Clubhouse.Core.Domain;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Clubhouse.App;

/// <summary>One player in the squad grid. Numbers are numbers, so the grid sorts them properly.</summary>
public sealed record PlayerRow(
    int Id, string Name, string Position, int PositionOrder, int Age, double Ability, double Potential, int Fitness, int Morale,
    long WeeklyWage, string Wage, DateOnly? ContractEnd, string Contract, int Apps, int Goals, string Status);

/// <summary>The player's squad: everyone playing for the club, including loanees, with their contract and fitness.</summary>
public sealed partial class SquadViewModel : ViewModelBase, IPage
{
    public string Title => "Squad";
    public ObservableCollection<PlayerRow> Players { get; } = [];
    [ObservableProperty] public partial string? Empty { get; set; }
    [ObservableProperty] public partial string Summary { get; set; } = "";

    public void Refresh(World world)
    {
        Players.Clear();
        if (world.Career?.Club is not { } clubId)
        {
            Empty = "You are not managing a club. Apply for jobs from the inbox's vacancies.";
            Summary = "";
            return;
        }
        Empty = null;
        var today = world.Date;
        foreach (var p in world.Squad(clubId).OrderBy(p => p.Position).ThenByDescending(p => p.Ability).ThenBy(p => p.Id.Value))
        {
            var contract = world.ActiveContract(p.Id);
            string status = p.InjuredUntil is { } inj && inj > today ? $"Injured until {Format.ShortDate(inj)}"
                : p.BanMatches > 0 ? $"Banned for {p.BanMatches} match{(p.BanMatches == 1 ? "" : "es")}"
                : p.LoanId is { } l ? $"On loan from {world.Club(world.Loans[l].Parent).ShortName}"
                : p.Listed ? "Transfer-listed"
                : "Available";
            Players.Add(new PlayerRow(
                p.Id.Value, p.FullName, p.Position.ToString(), (int)p.Position, p.Age(today), Math.Round(p.Ability, 1),
                Math.Round(Math.Max(p.Ability, p.Potential), 1), (int)Math.Round(p.Fitness), (int)Math.Round(p.Morale),
                contract?.WeeklyWage ?? 0, contract is null ? "-" : Format.Money(contract.WeeklyWage) + "/wk",
                contract?.End, contract is null ? "-" : Format.ShortDate(contract.End), p.Apps, p.Goals, status));
        }
        int available = Players.Count(r => r.Status is "Available" or "Transfer-listed" || r.Status.StartsWith("On loan", StringComparison.Ordinal));
        Summary = $"{Players.Count} players, {available} available. Wage bill {Format.Money(Players.Sum(r => r.WeeklyWage))} a week.";
    }
}
