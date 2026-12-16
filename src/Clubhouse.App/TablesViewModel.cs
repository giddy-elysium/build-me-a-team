using System.Collections.ObjectModel;
using Clubhouse.Core.Boards;
using Clubhouse.Core.Domain;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Clubhouse.App;

public sealed record StandingRow(int Position, string Club, int Played, int Won, int Drawn, int Lost, int GoalsFor, int GoalsAgainst,
                                 int GoalDifference, int Points, bool IsYours, string Zone, int ClubId = -1)
{
    public bool HasZone => Zone.Length > 0;
    public string ZoneKind => Zone switch { "Promotion" or "Title" => "good", "Relegation" => "bad", _ => "neutral" };
}

/// <summary>A club picked in a table: who runs it, where it plays, and how it is doing.</summary>
public sealed record ClubCard(string Name, string Division, string Manager, string Ground, string Reputation, string Form,
                              string KitPrimary, string KitSecondary, string Record);

/// <summary>League tables, one pill per division, built from results like everywhere else. Picking a club shows its card.</summary>
public sealed partial class TablesViewModel : PageViewModel
{
    World? _world;
    IReadOnlyList<string> _divisions = [];

    public override string Title => "Tables";
    public override IReadOnlyList<string> SubTabs => _divisions;
    public ObservableCollection<StandingRow> Standings { get; } = [];
    [ObservableProperty] public partial StandingRow? SelectedRow { get; set; }
    [ObservableProperty] public partial ClubCard? Card { get; set; }

    public override void Refresh(World world)
    {
        bool first = _world is null;
        _world = world;
        if (_divisions.Count != world.Competitions.Count)
        {
            _divisions = [.. world.Competitions.Select(c => c.Name)];
            OnPropertyChanged(nameof(SubTabs));
            OnPropertyChanged(nameof(HasSubTabs));
        }
        int mine = world.Career?.Club is { } id ? world.Club(id).Competition.Value : 0;
        if (first) SelectedSubTab = mine;
        BuildTable();
    }

    protected override void SubTabChanged(int value) => BuildTable();

    partial void OnSelectedRowChanged(StandingRow? value) => Card = value is null || _world is null ? null : CardFor(_world, new ClubId(value.ClubId));

    void BuildTable()
    {
        int? keep = SelectedRow?.ClubId;
        Standings.Clear();
        if (_world is not { } w || SelectedSubTab < 0 || SelectedSubTab >= w.Competitions.Count) return;
        var comp = w.Competitions[SelectedSubTab];
        var yours = w.Career?.Club;
        var up = w.Movements.FirstOrDefault(m => m.Lower == comp.Id);
        var down = w.Movements.FirstOrDefault(m => m.Upper == comp.Id);
        var table = BoardRoom.CurrentTable(w, comp);
        for (int i = 0; i < table.Count; i++)
        {
            var r = table[i];
            int pos = i + 1;
            string zone = up is not null && pos <= up.Promoted ? (comp.Tier == 1 ? "" : "Promotion")
                : down is not null && pos > table.Count - down.Relegated ? "Relegation" : "";
            if (pos == 1 && comp.Tier == 1) zone = "Title";
            Standings.Add(new StandingRow(pos, w.Club(r.Club).Name, r.Played, r.Won, r.Drawn, r.Lost, r.GoalsFor, r.GoalsAgainst,
                                          r.GoalDifference, r.Points, r.Club == yours, zone, r.Club.Value));
        }
        SelectedRow = keep is { } k ? Standings.FirstOrDefault(s => s.ClubId == k) : null;
        if (SelectedRow is { } sel) Card = CardFor(w, new ClubId(sel.ClubId));
    }

    internal static ClubCard CardFor(World w, ClubId id)
    {
        var c = w.Club(id);
        string manager = c.Manager is { } m ? w.Manager(m).Name : c.Caretaker is { } ct ? $"{w.PersonName(ct)} (caretaker)" : "Vacant";
        var played = w.Fixtures.Where(f => f.Played && f.SeasonYear == w.SeasonYear && (f.Home == id || f.Away == id)).OrderBy(f => f.Date).ToList();
        int won = 0, drawn = 0, lost = 0;
        var form = new List<char>();
        foreach (var f in played)
        {
            int us = f.Home == id ? f.HomeGoals : f.AwayGoals, them = f.Home == id ? f.AwayGoals : f.HomeGoals;
            char r = us > them ? 'W' : us == them ? 'D' : 'L';
            if (r == 'W') won++; else if (r == 'D') drawn++; else lost++;
            form.Add(r);
        }
        string recent = form.Count == 0 ? "No matches yet" : string.Join(" ", form.TakeLast(5));
        return new ClubCard(c.Name, w.Competition(c.Competition).Name, manager, $"{c.Stands.Sum(s => s.Capacity):N0} seats",
                            $"{c.Reputation:N0}", recent, Format.Hex(c.KitPrimary), Format.Hex(c.KitSecondary),
                            $"Won {won}, drawn {drawn}, lost {lost}");
    }
}

public sealed record FixtureRow(string Date, string Venue, string Opponent, string Result, bool Played)
{
    /// <summary>W, D or L for a played match; empty otherwise.</summary>
    public string Outcome => Played && Result.Length > 0 ? Result[^1..] : "";
    public string OutcomeKind => Outcome switch { "W" => "good", "L" => "bad", _ => "neutral" };
    public string Score => Played && Result.Length > 2 ? Result[..^2] : "";
}

public sealed record RoundRow(string Home, string Away, string Score, bool InvolvesYou);

/// <summary>Fixtures: the player's club's season, and the latest and next round of its division.</summary>
public sealed partial class FixturesViewModel : PageViewModel
{
    World? _world;

    public override string Title => "Fixtures";
    public override IReadOnlyList<string> SubTabs { get; } = ["Your fixtures", "Latest round", "Next round"];
    public ObservableCollection<FixtureRow> Fixtures { get; } = [];
    public ObservableCollection<RoundRow> Round { get; } = [];
    [ObservableProperty] public partial string FixturesTitle { get; set; } = "";
    [ObservableProperty] public partial string RoundTitle { get; set; } = "";
    [ObservableProperty] public partial string? Empty { get; set; }

    public override void Refresh(World world)
    {
        _world = world;
        Build();
    }

    protected override void SubTabChanged(int value) => Build();

    void Build()
    {
        Fixtures.Clear();
        Round.Clear();
        FixturesTitle = RoundTitle = "";
        if (_world is not { } w || w.Career?.Club is not { } club)
        {
            Empty = "You are not managing a club, so there are no fixtures to show. The tables show every division.";
            return;
        }
        Empty = null;
        if (SelectedSubTab == 0)
        {
            FixturesTitle = $"{w.Club(club).Name}, {w.SeasonYear}/{(w.SeasonYear + 1) % 100:00}";
            foreach (var f in w.Fixtures.Where(f => f.SeasonYear == w.SeasonYear && (f.Home == club || f.Away == club)).OrderBy(f => f.Date))
            {
                bool home = f.Home == club;
                string result = !f.Played ? "" : $"{(home ? f.HomeGoals : f.AwayGoals)}-{(home ? f.AwayGoals : f.HomeGoals)} " +
                    ((home ? f.HomeGoals - f.AwayGoals : f.AwayGoals - f.HomeGoals) switch { > 0 => "W", 0 => "D", _ => "L" });
                Fixtures.Add(new FixtureRow(Format.ShortDate(f.Date), home ? "Home" : "Away", w.Club(home ? f.Away : f.Home).Name, result, f.Played));
            }
            return;
        }
        var comp = w.Club(club).Competition;
        var season = w.Fixtures.Where(f => f.Competition == comp && f.SeasonYear == w.SeasonYear).ToList();
        bool latest = SelectedSubTab == 1;
        var round = latest ? season.Where(f => f.Played).Select(f => f.Round).DefaultIfEmpty(-1).Max()
                           : season.Where(f => !f.Played).Select(f => f.Round).DefaultIfEmpty(-1).Min();
        if (round < 0)
        {
            RoundTitle = latest ? "No round has been played yet this season." : "Every round has been played.";
            return;
        }
        var games = season.Where(f => f.Round == round).OrderBy(f => f.Date).ThenBy(f => f.Id.Value).ToList();
        RoundTitle = $"{w.Competition(comp).Name}, round {round}, {Format.ShortDate(games[0].Date)}";
        foreach (var f in games)
            Round.Add(new RoundRow(w.Club(f.Home).Name, w.Club(f.Away).Name, f.Played ? $"{f.HomeGoals} - {f.AwayGoals}" : "v",
                                   f.Home == club || f.Away == club));
    }
}
