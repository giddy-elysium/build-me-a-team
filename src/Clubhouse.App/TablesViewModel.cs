using System.Collections.ObjectModel;
using Clubhouse.Core.Boards;
using Clubhouse.Core.Domain;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Clubhouse.App;

public sealed record StandingRow(int Position, string Club, int Played, int Won, int Drawn, int Lost, int GoalsFor, int GoalsAgainst,
                                 int GoalDifference, int Points, bool IsYours, string Zone);

public sealed record FixtureRow(string Date, string Venue, string Opponent, string Result, bool Played);

/// <summary>League tables (built from results, like everywhere else) and the player's fixtures and results.</summary>
public sealed partial class TablesViewModel : ViewModelBase, IPage
{
    World? _world;

    public string Title => "Tables";
    public ObservableCollection<StandingRow> Standings { get; } = [];
    public ObservableCollection<FixtureRow> Fixtures { get; } = [];
    [ObservableProperty] public partial IReadOnlyList<string> Divisions { get; set; } = [];
    [ObservableProperty] public partial int SelectedDivision { get; set; } = -1;
    [ObservableProperty] public partial string FixturesTitle { get; set; } = "";

    public void Refresh(World world)
    {
        bool first = _world is null;
        _world = world;
        Divisions = [.. world.Competitions.Select(c => c.Name)];
        int mine = world.Career?.Club is { } id ? world.Club(id).Competition.Value : 0;
        if (first || SelectedDivision < 0 || SelectedDivision >= Divisions.Count) SelectedDivision = mine;
        else BuildTable();
        BuildFixtures();
    }

    partial void OnSelectedDivisionChanged(int value) => BuildTable();

    void BuildTable()
    {
        Standings.Clear();
        if (_world is not { } w || SelectedDivision < 0 || SelectedDivision >= w.Competitions.Count) return;
        var comp = w.Competitions[SelectedDivision];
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
                                          r.GoalDifference, r.Points, r.Club == yours, zone));
        }
    }

    void BuildFixtures()
    {
        Fixtures.Clear();
        if (_world is not { } w || w.Career?.Club is not { } club)
        {
            FixturesTitle = "";
            return;
        }
        FixturesTitle = $"{w.Club(club).Name}: fixtures and results";
        foreach (var f in w.Fixtures.Where(f => f.SeasonYear == w.SeasonYear && (f.Home == club || f.Away == club)).OrderBy(f => f.Date))
        {
            bool home = f.Home == club;
            string result = !f.Played ? "" : $"{(home ? f.HomeGoals : f.AwayGoals)}-{(home ? f.AwayGoals : f.HomeGoals)} " +
                ((home ? f.HomeGoals - f.AwayGoals : f.AwayGoals - f.HomeGoals) switch { > 0 => "W", 0 => "D", _ => "L" });
            Fixtures.Add(new FixtureRow(Format.ShortDate(f.Date), home ? "Home" : "Away", w.Club(home ? f.Away : f.Home).Name, result, f.Played));
        }
    }
}
