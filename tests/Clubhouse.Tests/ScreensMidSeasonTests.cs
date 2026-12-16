using Clubhouse.App;
using Clubhouse.Core.Domain;

namespace Clubhouse.Tests;

/// <summary>The read-only screens five weeks into a season: results, form, rounds, zones and the calendar's kinds.</summary>
public sealed class ScreensMidSeasonTests
{
    static readonly string[] Outcomes = ["W", "D", "L"];

    [Fact(DisplayName = "Fixtures, tables, Home and calendar show results once matches are played")]
    public void Screens_after_matches()
    {
        var (w, sim, club) = TestWorlds.WithCareer(77);
        sim.AdvanceDays(40);
        Assert.Contains(w.Fixtures, f => f.Played && (f.Home == club.Id || f.Away == club.Id));

        // Fixtures: played rows carry a score and W, D or L; the latest and next rounds list the division's games
        var fixtures = new FixturesViewModel();
        fixtures.Refresh(w);
        var played = fixtures.Fixtures.Where(f => f.Played).ToList();
        Assert.NotEmpty(played);
        Assert.All(played, f =>
        {
            Assert.Contains(f.Outcome, Outcomes);
            Assert.Matches(@"^\d+-\d+$", f.Score);
            Assert.Equal(f.Outcome switch { "W" => "good", "L" => "bad", _ => "neutral" }, f.OutcomeKind);
        });
        var future = fixtures.Fixtures.First(f => !f.Played);
        Assert.Equal("", future.Outcome);
        Assert.Equal("", future.Score);
        Assert.Equal("neutral", future.OutcomeKind);
        fixtures.SelectedSubTab = 1;
        Assert.Equal(w.Competition(club.Competition).Clubs.Count / 2, fixtures.Round.Count);
        Assert.All(fixtures.Round, r => Assert.Matches(@"^\d+ - \d+$", r.Score));
        Assert.Single(fixtures.Round, r => r.InvolvesYou);
        Assert.Matches(@", round \d+, \d", fixtures.RoundTitle);
        fixtures.SelectedSubTab = 2;
        Assert.All(fixtures.Round, r => Assert.Equal("v", r.Score));

        // Tables: zones have their colours, and a club's card counts its results
        var tables = new TablesViewModel();
        tables.Refresh(w);
        Assert.Contains(tables.Standings, s => s.ZoneKind == "good");
        Assert.Contains(tables.Standings, s => s.ZoneKind == "bad");
        Assert.Contains(tables.Standings, s => s.ZoneKind == "neutral");
        tables.SelectedRow = tables.Standings.Single(s => s.IsYours);
        Assert.NotEqual("No matches yet", tables.Card!.Form);
        Assert.Matches("^[WDL]( [WDL]){0,4}$", tables.Card.Form);
        tables.SelectedSubTab = 0;   // another division: the picked club is no longer in view
        Assert.Null(tables.SelectedRow);
        tables.SelectedRow = tables.Standings[^1];
        Assert.Equal(tables.Standings[^1].Club, tables.Card!.Name);
        tables.SelectedRow = null;
        Assert.Null(tables.Card);

        // Calendar events name their kind and chip for every kind
        var events = CalendarEvents.Between(w, new DateOnly(w.SeasonYear, 7, 1), new DateOnly(w.SeasonYear + 1, 6, 30));
        foreach (var kind in new[] { CalendarKind.Match, CalendarKind.Deadline, CalendarKind.Club, CalendarKind.Season })
        {
            var e = events.First(x => x.Kind == kind);
            Assert.False(string.IsNullOrEmpty(e.Chip));
            Assert.False(string.IsNullOrEmpty(e.KindText));
        }
        Assert.Contains(events, e => e.Kind == CalendarKind.Match && e.Date < w.Date && e.Detail?.Contains('-', StringComparison.Ordinal) == true);

        // The form guide's colours, and the board's mood across its range
        Assert.Equal("good", new FormResult("W", "").Kind);
        Assert.Equal("bad", new FormResult("L", "").Kind);
        Assert.Equal("neutral", new FormResult("D", "").Kind);
        var words = new[] { 90.0, 60, 45, 30, 10 }.Select(HomeViewModel.BoardWord).ToList();
        Assert.Equal(words.Count, words.Distinct().Count());

        // Squad statuses map to their chip colours
        Assert.Equal("bad", PlayerRow.KindOf("Injured until 1 Sep 2026"));
        Assert.Equal("bad", PlayerRow.KindOf("Banned for 1 match"));
        Assert.Equal("warn", PlayerRow.KindOf("Contract ending"));
        Assert.Equal("good", PlayerRow.KindOf("Available"));
        Assert.Equal("info", PlayerRow.KindOf("Transfer-listed"));
    }
}
