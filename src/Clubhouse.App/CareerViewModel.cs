using System.Collections.ObjectModel;
using Clubhouse.Core.Careers;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Sessions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Clubhouse.App;

/// <summary>One of your spells as a manager.</summary>
public sealed record StintRow(string Club, string Division, string Dates, string Record, string Ppg, string Ended, string EndedKind);

/// <summary>A club looking for a manager, and whether you can apply.</summary>
public sealed record VacancyRow(string Club, string Division, string Reputation, string Wanted, string Since, string Chance, string ChanceKind,
                                bool CanApply, string ApplyText, System.Windows.Input.ICommand Apply);

/// <summary>A job offer waiting for your answer in the inbox.</summary>
public sealed record OfferRow(string Club, string Expires, System.Windows.Input.ICommand Open);

/// <summary>Career and jobs: you, your record at every club, vacancies to apply for, and offers to answer.</summary>
public sealed partial class CareerViewModel(ShellViewModel shell) : ActionPage(shell)
{
    public override string Title => "Career and jobs";
    public override IReadOnlyList<string> SubTabs { get; } = ["Record", "Vacancies", "Offers"];
    public bool ShowRecord => SelectedSubTab == 0;
    public bool ShowVacancies => SelectedSubTab == 1;
    public bool ShowOffers => SelectedSubTab == 2;

    public ObservableCollection<StatTile> Tiles { get; } = [];
    public ObservableCollection<StintRow> Stints { get; } = [];
    public ObservableCollection<VacancyRow> Vacancies { get; } = [];
    public ObservableCollection<OfferRow> Offers { get; } = [];
    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Situation { get; set; } = "";
    [ObservableProperty] public partial string VacancyNote { get; set; } = "";
    [ObservableProperty] public partial string? NoOffers { get; set; }
    [ObservableProperty] public partial string? NoVacancies { get; set; }

    protected override void SubTabChanged(int value)
    {
        base.SubTabChanged(value);
        OnPropertyChanged(nameof(ShowRecord));
        OnPropertyChanged(nameof(ShowVacancies));
        OnPropertyChanged(nameof(ShowOffers));
    }

    public override void Refresh(World world)
    {
        Tiles.Clear();
        Stints.Clear();
        Vacancies.Clear();
        Offers.Clear();
        if (world.Career is not { } career) return;
        var w = world;
        var me = w.Manager(career.Manager);
        Name = me.Name;
        var contract = w.ActiveContract(me.Id);
        Situation = career.Club is { } c
            ? $"Manager of {w.Club(c).Name}" + (contract is null ? "." : $", on {Format.Money(contract.WeeklyWage)} a week until {Format.ShortDate(contract.End)}.")
            : me.UnemployedSince is { } since ? $"Out of work since {Format.ShortDate(since)}." : "Out of work.";

        var mine = w.Stints.Where(s => s.Manager == me.Id).ToList();
        int played = mine.Sum(s => s.Played), points = mine.Sum(s => s.Points);
        Tiles.Add(new StatTile("Reputation", me.Reputation.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), "Out of 10,000: boards shortlist on it"));
        Tiles.Add(new StatTile("Age", me.Age(w.Date).ToString(System.Globalization.CultureInfo.InvariantCulture), $"Born {Format.ShortDate(me.BirthDate)}"));
        Tiles.Add(new StatTile("Matches", played.ToString(System.Globalization.CultureInfo.InvariantCulture), $"At {mine.Count} club{(mine.Count == 1 ? "" : "s")}"));
        Tiles.Add(new StatTile("Points a game", played == 0 ? "-" : (points / (double)played).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), "League matches"));

        foreach (var s in mine.AsEnumerable().Reverse())
        {
            var club = w.Club(s.Club);
            string ended = s.EndReason switch { StintEnd.Current => "Current", StintEnd.Dismissed => "Dismissed", StintEnd.Resigned => "Left", _ => "Retired" };
            Stints.Add(new StintRow(club.Name, $"Tier {s.Tier}", s.End is { } e ? $"{Format.ShortDate(s.Start)} to {Format.ShortDate(e)}" : $"Since {Format.ShortDate(s.Start)}",
                $"P{s.Played} W{s.Won} D{s.Drawn} L{s.Lost}", s.Played == 0 ? "-" : s.Ppg.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                s.EndDetail is { } why ? $"{ended}: {why}" : ended, s.EndReason switch { StintEnd.Current => "good", StintEnd.Dismissed => "bad", _ => "neutral" }));
        }

        bool employed = career.Club is not null;
        VacancyNote = employed ? "You can apply for jobs only while you are out of work." : "Apply, and the board considers you on its decision day with the other candidates.";
        foreach (var v in ManagerMarket.Vacancies(w).OrderBy(v => v.Tier).ThenByDescending(v => v.ClubReputation))
        {
            bool applied = career.Applications.Contains(v.Club.Value);
            bool offered = career.Offers.Any(o => o.Club == v.Club);
            bool fits = me.Reputation >= v.RequiredReputation;
            int clubId = v.Club.Value;
            Vacancies.Add(new VacancyRow(v.ClubName, v.Division, v.ClubReputation.ToString("N0", System.Globalization.CultureInfo.InvariantCulture),
                v.RequiredReputation.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), Format.ShortDate(v.Since),
                offered ? "Offered" : fits ? "In reach" : "A long shot", offered ? "good" : fits ? "info" : "warn",
                !employed && !applied && !offered, offered ? "Offered" : applied ? "Applied" : "Apply",
                new AsyncRelayCommand(() => Act(new ApplyForJob(clubId)))));
        }
        NoVacancies = Vacancies.Count == 0 ? "No club is looking for a manager right now." : null;

        foreach (var o in career.Offers)
        {
            int inbox = o.InboxId;
            Offers.Add(new OfferRow(w.Club(o.Club).Name, $"Answer by {Format.ShortDate(o.Expires)}", new RelayCommand(() => Shell.OpenInbox(inbox))));
        }
        NoOffers = Offers.Count == 0 ? "No offers. Boards make them on their decision day, through the inbox." : null;
    }
}
