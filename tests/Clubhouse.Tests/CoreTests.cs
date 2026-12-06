using Clubhouse.Core.Competition;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Match;
using Clubhouse.Core.Random;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Tests;

public class RngTests
{
    [Fact]
    public void Same_seed_and_scope_give_the_same_stream()
    {
        var a = Rng.For(99, "match", 5); var b = Rng.For(99, "match", 5);
        for (int i = 0; i < 1000; i++) Assert.Equal(a.NextULong(), b.NextULong());
    }

    [Fact]
    public void Different_scopes_are_independent()
        => Assert.NotEqual(Rng.For(99, "match", 5).NextULong(), Rng.For(99, "match", 6).NextULong());

    [Fact]
    public void NextDouble_is_in_unit_interval_and_roughly_uniform()
    {
        var r = new Rng(1);
        var xs = Enumerable.Range(0, 100_000).Select(_ => r.NextDouble()).ToList();
        Assert.All(xs, x => Assert.InRange(x, 0, 0.9999999999));
        Assert.InRange(xs.Average(), 0.49, 0.51);
    }
}

public class FixtureTests
{
    [Theory]
    [InlineData(20)]
    [InlineData(24)]
    public void Double_round_robin_is_complete_and_valid(int size)
    {
        var comp = new LeagueCompetition
        {
            Id = new CompetitionId(0), Name = "Test", Tier = 1, Rules = new CompetitionRules { Size = size },
            Economics = Economics.ForTier(1), Clubs = Enumerable.Range(0, size).Select(i => new ClubId(i)).ToList(),
        };
        int next = 0;
        var fixtures = FixtureGenerator.Generate(comp, 2026, 7, () => new FixtureId(next++));

        Assert.Equal(size * (size - 1), fixtures.Count);
        // Every ordered pair (home, away) exactly once => each pair meets home and away.
        Assert.Equal(fixtures.Count, fixtures.Select(f => (f.Home, f.Away)).Distinct().Count());
        Assert.DoesNotContain(fixtures, f => f.Home == f.Away);
        // Each club plays exactly once per round.
        foreach (var round in fixtures.GroupBy(f => f.Round))
            Assert.Equal(size, round.SelectMany(f => new[] { f.Home, f.Away }).Distinct().Count());
        // Rounds are in date order inside the season window.
        var dates = fixtures.GroupBy(f => f.Round).OrderBy(g => g.Key).Select(g => g.First().Date).ToList();
        Assert.True(dates.SequenceEqual(dates.Order()));
        Assert.True(dates[0] >= new DateOnly(2026, 8, 8) && dates[^1] <= new DateOnly(2027, 5, 9));
        Assert.Equal(dates.Count, dates.Distinct().Count());
    }

    [Fact]
    public void Generation_is_deterministic_for_same_seed()
    {
        var comp = new LeagueCompetition
        {
            Id = new CompetitionId(1), Name = "T", Tier = 2, Rules = new CompetitionRules(), Economics = Economics.ForTier(2),
            Clubs = Enumerable.Range(0, 24).Select(i => new ClubId(i)).ToList(),
        };
        int n1 = 0, n2 = 0;
        var a = FixtureGenerator.Generate(comp, 2030, 5, () => new FixtureId(n1++));
        var b = FixtureGenerator.Generate(comp, 2030, 5, () => new FixtureId(n2++));
        Assert.Equal(a.Select(f => (f.Home, f.Away, f.Date)), b.Select(f => (f.Home, f.Away, f.Date)));
    }
}

public class LeagueTableTests
{
    private static LeagueCompetition Comp(int n) => new()
    {
        Id = new CompetitionId(0), Name = "T", Tier = 1, Rules = new CompetitionRules { Size = n }, Economics = Economics.ForTier(1),
        Clubs = Enumerable.Range(0, n).Select(i => new ClubId(i)).ToList(),
    };

    private static int _id;
    private static Fixture Result(int home, int away, int hg, int ag) => new()
    {
        Id = new FixtureId(_id++), Competition = new CompetitionId(0), SeasonYear = 2026, Round = 1, Date = new DateOnly(2026, 9, 1),
        Home = new ClubId(home), Away = new ClubId(away), Played = true, HomeGoals = hg, AwayGoals = ag,
    };

    [Fact]
    public void Points_then_goal_difference_then_goals_for()
    {
        var table = LeagueTable.Build(Comp(4), [Result(0, 1, 3, 0), Result(2, 3, 1, 0), Result(0, 2, 0, 0), Result(1, 3, 2, 2)], 1, 2026);
        // Club 0: 4 pts GD+3; club 2: 4 pts GD+1; club 1: 1 pt; club 3: 1 pt
        Assert.Equal([0, 2], table.Take(2).Select(r => r.Club.Value));
        Assert.Equal(4, table[0].Points);
    }

    [Fact]
    public void Head_to_head_breaks_tie_when_points_gd_and_goals_equal()
    {
        // A(0) and B(1) both finish on 3 pts, GF 2, GA 2; A beat B head-to-head, so A ranks above B.
        var fixtures = new List<Fixture>
        {
            Result(0, 1, 1, 0), // A 1-0 B
            Result(2, 0, 2, 1), // C 2-1 A
            Result(1, 2, 2, 0), // B 2-0 C
            Result(3, 1, 1, 0), // D 1-0 B
            Result(3, 2, 3, 0), // D 3-0 C
            Result(2, 3, 1, 1), // C 1-1 D
        };
        var table = LeagueTable.Build(Comp(4), fixtures, 1, 2026);
        var a = table.Single(r => r.Club.Value == 0); var b = table.Single(r => r.Club.Value == 1);
        Assert.Equal((3, 0, 2), (a.Points, a.GoalDifference, a.GoalsFor));
        Assert.Equal((3, 0, 2), (b.Points, b.GoalDifference, b.GoalsFor));
        Assert.True(table.IndexOf(a) < table.IndexOf(b), "A won the head-to-head and should rank above B");
        // Mirror A and B: now B won the head-to-head and the order flips.
        static int Swap(int c) => c switch { 0 => 1, 1 => 0, _ => c };
        var mirrored = fixtures.Select(f => Result(Swap(f.Home.Value), Swap(f.Away.Value), f.HomeGoals, f.AwayGoals)).ToList();
        table = LeagueTable.Build(Comp(4), mirrored, 1, 2026);
        a = table.Single(r => r.Club.Value == 0); b = table.Single(r => r.Club.Value == 1);
        Assert.Equal((a.Points, a.GoalDifference, a.GoalsFor), (b.Points, b.GoalDifference, b.GoalsFor));
        Assert.True(table.IndexOf(b) < table.IndexOf(a));
    }

    [Fact]
    public void Drawing_of_lots_is_stable_across_rebuilds()
    {
        var a = LeagueTable.Build(Comp(6), [], 77, 2026).Select(r => r.Club).ToList();
        var b = LeagueTable.Build(Comp(6), [], 77, 2026).Select(r => r.Club).ToList();
        Assert.Equal(a, b);
    }
}

public class MatchEngineTests
{
    [Fact]
    public void Same_seed_gives_identical_event_stream()
    {
        var (w, _) = TestWorlds.New();
        TeamSheet H() => Selection.Pick(w, w.Clubs[0], w.Date);
        TeamSheet A() => Selection.Pick(w, w.Clubs[1], w.Date);
        var r1 = new MatchEngine(H(), A(), Rng.For(1, "m", 1)).SimulateInstant();
        var r2 = new MatchEngine(H(), A(), Rng.For(1, "m", 1)).SimulateInstant();
        Assert.Equal(r1.Events, r2.Events);
    }

    [Fact]
    public void Score_stats_and_commentary_all_derive_from_the_same_events()
    {
        var (w, _) = TestWorlds.New();
        for (int i = 0; i < 50; i++)
        {
            var r = new MatchEngine(Selection.Pick(w, w.Clubs[2], w.Date), Selection.Pick(w, w.Clubs[3], w.Date), Rng.For(5, "m", i)).SimulateInstant();
            var (h, a) = MatchStats.From(r.Events);
            Assert.Equal(r.HomeGoals, h.Goals);
            Assert.Equal(r.AwayGoals, a.Goals);
            Assert.True(h.OnTarget <= h.Shots && h.Goals <= h.OnTarget);
            var lines = Commentary.Render(r, w.PersonName, c => w.Club(c).ShortName).ToList();
            Assert.Equal(r.HomeGoals + r.AwayGoals, lines.Count(l => l.Contains("GOAL!")));
            Assert.Equal(h.Yellows + a.Yellows, lines.Count(l => l.Contains("Yellow card") || l.Contains("Second yellow")));
            Assert.Contains($"Full-time: {w.Clubs[2].ShortName} {r.HomeGoals}-{r.AwayGoals}", lines[^1]);
        }
    }

    [Fact]
    public void Goal_rate_is_plausible_for_evenly_matched_teams()
    {
        var (w, _) = TestWorlds.New();
        var home = Selection.Pick(w, w.Clubs[5], w.Date) with { Tactic = Tactic.Default };
        var away = Selection.Pick(w, w.Clubs[6], w.Date) with { Tactic = Tactic.Default };
        double goals = Enumerable.Range(0, 1000).Average(i =>
        {
            var r = new MatchEngine(home, away, Rng.For(9, "m", i)).SimulateInstant();
            return r.HomeGoals + r.AwayGoals;
        });
        Assert.InRange(goals, 1.8, 3.6);
    }

    [Fact]
    public void High_pressing_creates_more_shots_but_tires_players_faster()
    {
        var (w, _) = TestWorlds.New();
        var club = w.Clubs[0]; var opp = Selection.Pick(w, w.Clubs[1], w.Date);
        var baseSheet = Selection.Pick(w, club, w.Date);
        (double Shots, double Fitness, double Fouls) Run(Pressing p)
        {
            var sheet = baseSheet with { Tactic = baseSheet.Tactic with { Pressing = p } };
            double shots = 0, fit = 0, fouls = 0; const int n = 400;
            for (int i = 0; i < n; i++)
            {
                var r = new MatchEngine(sheet, opp, Rng.For(3, "press", i), homeAutoSubs: false).SimulateInstant();
                var (h, a) = MatchStats.From(r.Events);
                shots += h.Shots; fouls += h.Fouls;
                fit += sheet.Starters.Where(s => r.FinalFitness.ContainsKey(s.Id)).Average(s => r.FinalFitness[s.Id]);
            }
            return (shots / n, fit / n, fouls / n);
        }
        var high = Run(Pressing.High); var low = Run(Pressing.Low);
        Assert.True(high.Shots > low.Shots, $"high {high.Shots:0.0} vs low {low.Shots:0.0} shots");
        Assert.True(high.Fitness < low.Fitness - 3, $"high {high.Fitness:0.0} vs low {low.Fitness:0.0} end fitness");
        Assert.True(high.Fouls > low.Fouls, $"high {high.Fouls:0.0} vs low {low.Fouls:0.0} fouls");
    }

    [Fact]
    public void Live_substitution_is_applied_and_recorded_as_an_event()
    {
        var (w, _) = TestWorlds.New();
        var home = Selection.Pick(w, w.Clubs[0], w.Date);
        var engine = new MatchEngine(home, Selection.Pick(w, w.Clubs[1], w.Date), Rng.For(1, "live"), homeAutoSubs: false);
        var events = new List<MatchEvent>();
        var off = home.Starters[10].Id; var on = home.Bench.First(p => p.Position != Position.GK).Id;
        foreach (var e in engine.Run())
        {
            events.Add(e);
            if (e.Kind == MatchEventKind.HalfTime) Assert.True(engine.Substitute(0, off, on));
        }
        var sub = Assert.Single(events, e => e.Kind == MatchEventKind.Substitution && e.Side == 0 && e.Detail == "manager's decision");
        Assert.Equal(on, sub.Player); Assert.Equal(off, sub.Other);
        Assert.True(sub.Minute >= 46);
    }

    [Fact]
    public void Cards_from_events_produce_suspensions()
    {
        var (w, _) = TestWorlds.New();
        var p1 = w.Squad(w.Clubs[0].Id)[0]; var p2 = w.Squad(w.Clubs[0].Id)[1]; var p3 = w.Squad(w.Clubs[0].Id)[2];
        p3.SeasonYellows = 4;
        var events = new List<MatchEvent>
        {
            new(30, 0, MatchEventKind.RedCard, 0, p1.Id, null, 0, "violent conduct"),
            new(40, 0, MatchEventKind.YellowCard, 0, p2.Id, null, 0, null),
            new(70, 0, MatchEventKind.SecondYellow, 0, p2.Id, null, 0, null),
            new(80, 0, MatchEventKind.YellowCard, 0, p3.Id, null, 0, null),
        };
        var sheet = new TeamSheet(w.Clubs[0].Id, Tactic.Default, [], []);
        var result = new MatchResult { Home = w.Clubs[0].Id, Away = w.Clubs[1].Id, Events = events, HomeSheet = sheet, AwaySheet = sheet, FinalFitness = new Dictionary<PersonId, double>() };
        MatchApplication.Discipline(w, new CompetitionRules(), result);
        Assert.Equal(3, p1.BanMatches);  // violent conduct
        Assert.Equal(1, p2.BanMatches);  // two yellows
        Assert.Equal(1, p3.BanMatches);  // fifth yellow of the season
        Assert.False(p1.IsAvailable(w.Date));
    }
}
