using Clubhouse.App;
using Clubhouse.Core.Careers;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>The grounds Overview in each of its states: the headquarters panels, what to build, the money, and the history.</summary>
public sealed class OverviewPageTests
{
    static (World World, Club Club) Career()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        return (w, club);
    }

    static HqPanel Panel(InfrastructureViewModel o, string title) => o.Panels.Single(p => p.Title == title);

    static bool OnFacilitiesPage(FacilityDef d)
        => !Catalogue.AcademyCategories.Any(c => c.Key == d.Category) && !Catalogue.TrainingCategories.Any(c => c.Key == d.Category);

    [Fact(DisplayName = "Overview page: every panel and recommendation opens its own page, and the money opens Finances")]
    public async Task Links()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using (shell)
        {
            var o = shell.Infrastructure;
            shell.NavigateTo("Overview");
            o.Refresh(shell.World);
            foreach (var panel in o.Panels.Append(o.StadiumPanel!))
            {
                panel.Go.Execute(null);
                Assert.Equal(panel.Where, shell.SelectedNav.Title);
            }
            foreach (var r in o.Recommendations)
            {
                r.Go.Execute(null);
                Assert.Equal(r.Where, shell.SelectedNav.Title);
            }
            Assert.Same(o.OpenFinances, o.OpenFinances);
            o.OpenFinances.Execute(null);
            Assert.Equal("Finances", shell.SelectedNav.Title);
        }
    }

    [Fact(DisplayName = "Overview page: crowded pitches, worn facilities, a full ground, enforced rules and unpaid work each get a recommendation")]
    public void Recommendations_when_things_need_doing()
    {
        var (w, club) = Career();
        var id = club.Id;
        // the training pitches gone: the squad is crowded
        foreach (var f in club.Facilities.Where(f => f.Key == TrainingCentre.Pitches)) f.Level = 0;
        // a stadium facility worn out
        var worn = club.Facilities.First(f => f.Level > 0 && Catalogue.Current.Find(f.Key) is { } d && OnFacilitiesPage(d));
        worn.Condition = 0.2;
        // four home games sold out
        foreach (var f in w.Fixtures.Where(f => f.Home == id && f.SeasonYear == w.SeasonYear).Take(4))
        {
            f.Played = true;
            f.Attendance = club.TotalOpenCapacity;
        }
        // a ground rule already enforced
        club.GroundIssues.Add(new GroundIssue { Rule = Catalogue.Current.GroundRules[0].Key, Since = w.Date, Deadline = w.Date.AddDays(-1), Enforced = true });
        // no premium seats at all
        foreach (var s in club.Stands) s.Sections.RemoveAll(x => Catalogue.Current.Section(x.Kind).Market == "corporate");
        // work paid in stages, a proposal, and no money
        club.Stands[(int)StandSide.East].Roof = false;
        Assert.True(Stadium.Build(w, id, StandSide.East, StadiumWork.Roof, new ProjectTerms(Staged: true)).Ok);
        club.Stands[(int)StandSide.West].Roof = false;
        Assert.True(Stadium.Build(w, id, StandSide.West, StadiumWork.Roof, new ProjectTerms(Propose: true)).Ok);
        club.Balance = 0;

        var o = new InfrastructureViewModel(null!);
        o.Refresh(w);
        string[] titles = [.. o.Recommendations.Select(r => r.Title)];
        Assert.Contains("Meet the league's ground rules (1 enforced)", titles);
        Assert.EndsWith("the league is already enforcing them.", o.Recommendations.Single(r => r.Where == "Ground rules" && r.Title.StartsWith("Meet", StringComparison.Ordinal)).Why, StringComparison.Ordinal);
        Assert.Contains("Add seats", titles);
        Assert.Contains("Add premium seats", titles);
        Assert.Contains("More training pitches", titles);
        Assert.Contains($"Refurbish the {Catalogue.Current.Find(worn.Key)!.Name.ToLowerInvariant()}", titles);
        Assert.Contains("Decide on the masterplan", titles);
        Assert.Contains("Find the money for the building work", titles);

        Assert.Equal("4 home games this season", o.Tiles[1].Note);
        Assert.Equal("1 under way", o.Tiles[7].Value);
        Assert.Equal("warn", Panel(o, "Training centre").Kind);
        Assert.StartsWith("The squad of ", Panel(o, "Training centre").Detail, StringComparison.Ordinal);
        Assert.Equal("warn", Panel(o, "Facilities").Kind);
        Assert.EndsWith(" worn out.", Panel(o, "Facilities").Detail, StringComparison.Ordinal);
        var rules = Panel(o, "Ground rules");
        Assert.Equal(("Penalties", "bad"), (rules.Headline, rules.Kind));
        var projects = Panel(o, "Projects");
        Assert.Equal(("1 under way", "warn"), (projects.Headline, projects.Kind));
        Assert.StartsWith("Next ready: ", projects.Detail, StringComparison.Ordinal);
        Assert.Contains("0 planned, 1 proposed", projects.Facts);
        Assert.Contains(o.Money, m => m.Name == "Proposals, if all submitted");
        Assert.Contains(o.Money, m => m.Name == "Still to pay on projects" && m.Kind == "bad");
        Assert.Contains(o.Money, m => m.Name == "Building work" && m.Kind == "bad");
    }

    [Fact(DisplayName = "Overview page: planned work, a rule with a deadline, land and buildings read on their panels")]
    public void Panels_with_plans_and_land()
    {
        var (w, club) = Career();
        var id = club.Id;
        club.Stands[(int)StandSide.East].Roof = false;
        var next = new DateOnly(w.Date.Year, w.Date.Month, 1).AddMonths(1);
        Assert.True(Stadium.Build(w, id, StandSide.East, StadiumWork.Roof, new ProjectTerms(StartOn: next)).Ok);
        club.GroundIssues.Add(new GroundIssue { Rule = Catalogue.Current.GroundRules[0].Key, Since = w.Date, Deadline = w.Date.AddDays(90) });
        club.Land.Add(new LandHolding { Parcel = 0, Price = 1_000, Bought = w.Date });
        club.Buildings.Add(new EstateBuilding { Key = "club-shop", X = 1, Y = 1, Built = w.Date });
        club.Balance = -5;

        var o = new InfrastructureViewModel(null!);
        o.Refresh(w);
        var projects = Panel(o, "Projects");
        Assert.Equal(("Nothing under way", "1 planned to start later."), (projects.Headline, projects.Detail));
        Assert.Single(o.Projects);
        Assert.StartsWith("Starts ", o.Projects[0].Dates, StringComparison.Ordinal);
        Assert.Contains(o.Recommendations, r => r.Title == "Meet the league's ground rules" && r.Why.Contains("the first deadline is", StringComparison.Ordinal));
        var rules = Panel(o, "Ground rules");
        Assert.Equal(("On conditions", "warn"), (rules.Headline, rules.Kind));
        var estate = Panel(o, "Estate");
        Assert.Equal("1 plot", estate.Headline);
        Assert.Contains("1 building", estate.Facts);
        Assert.Contains(o.Money, m => m.Name == "Balance today" && m.Kind == "bad");

        club.Land.Add(new LandHolding { Parcel = 1, Price = 1_000, Bought = w.Date });
        club.Buildings.Add(new EstateBuilding { Key = "car-park", X = 5, Y = 5, Built = w.Date });
        o.Refresh(w);
        Assert.Equal("2 plots", Panel(o, "Estate").Headline);
        Assert.Contains("2 buildings", Panel(o, "Estate").Facts);
    }

    [Fact(DisplayName = "Overview page: a club in the top division has no division above to get ready for")]
    public void Top_division()
    {
        var (w, _) = TestWorlds.New();
        var top = w.Competitions.Single(c => c.Tier == 1);
        CareerCommands.Start(w, top.Clubs[0]);
        var club = w.Club(top.Clubs[0]);
        // no facilities of the ground's own
        club.Facilities.RemoveAll(f => Catalogue.Current.Find(f.Key) is { } d && OnFacilitiesPage(d));
        var o = new InfrastructureViewModel(null!);
        o.Refresh(w);
        var rules = Panel(o, "Ground rules");
        Assert.Contains("Top division", rules.Facts);
        Assert.DoesNotContain(o.Recommendations, r => r.Title.StartsWith("Get the ground ready for", StringComparison.Ordinal));
        Assert.Equal("The ground has no facilities of its own yet.", Panel(o, "Facilities").Detail);
        Assert.Equal("0 facilities", Panel(o, "Facilities").Headline);
    }

    [Fact(DisplayName = "Overview page: the history shows past seasons, honours, records, the ground as it was, and its charts")]
    public void History_from_records()
    {
        var (w, club) = Career();
        var id = club.Id;
        var comp = club.Competition;
        SeasonSnapshots.Take(w, 2024);
        SeasonSnapshots.Take(w, 2025);
        int i24 = w.SeasonSnapshots.FindIndex(s => s.Club == id && s.Season == 2024);
        w.SeasonSnapshots[i24] = w.SeasonSnapshots[i24] with { Capacity = w.SeasonSnapshots[i24].Capacity - 1_000 };

        static SeasonTableRow Row(ClubId c, int pos) => new(c, pos, 46, 20, 10, 16, 60, 50, 70);
        var other = w.Clubs.First(c => c.Id != id).Id;
        int[] positions = [2, 3, 11, 13, 21];
        for (int k = 0; k < positions.Length; k++)
            w.SeasonRecords.Add(new SeasonRecord(2018 + k, comp, [Row(id, positions[k]), Row(other, 1)], null, 0));
        w.SeasonRecords.Add(new SeasonRecord(2023, comp, [Row(other, 1)], null, 0));   // the club wasn't in it
        w.SeasonRecords.Add(new SeasonRecord(2024, comp, [Row(id, 1), Row(other, 2)], null, 0));
        w.SeasonRecords.Add(new SeasonRecord(2025, comp, [Row(other, 1), Row(id, 22)], null, 0));
        w.Honours.Add(new Honour(2024, comp, id, HonourKind.Champion));
        w.Honours.Add(new Honour(2024, comp, id, HonourKind.Promoted));
        w.Honours.Add(new Honour(2022, comp, id, HonourKind.Promoted));
        w.Honours.Add(new Honour(2025, comp, id, HonourKind.Relegated));
        foreach (var kind in Enum.GetValues<HeritageKind>())
            w.Heritage.Add(new HeritageItem(id, 1900 + (int)kind, kind, $"Heritage {kind}"));

        int seats = club.Stands.Sum(s => s.Capacity);
        var day = new DateOnly(2024, 9, 1);
        foreach (var kind in Enum.GetValues<InfraChangeKind>())
            w.InfraChanges.Add(new InfraChange(day.AddDays((int)kind), id, StandSide.NorthEast, kind, 0, kind == InfraChangeKind.Roof ? 0 : 100));

        var keeper = w.Squad(id).First(p => p.Position == Position.GK);
        var striker = w.Squad(id).First(p => p.Position != Position.GK);
        w.PlayerRecords.Add(new PlayerClubSeason { Player = keeper.Id, Club = id, Season = 2024, Apps = 300, CleanSheets = 90 });
        w.PlayerRecords.Add(new PlayerClubSeason { Player = striker.Id, Club = id, Season = 2024, Apps = 150, Goals = 60 });
        w.PlayerRecords.Add(new PlayerClubSeason { Player = striker.Id, Club = id, Season = 2025, Apps = 150, Goals = 60 });
        w.PlayerRecords.Add(new PlayerClubSeason { Player = new PersonId(9_999_999), Club = id, Season = 2025, Apps = 280 });

        var o = new InfrastructureViewModel(null!);
        o.Refresh(w);

        // the charts and what they are drawn from
        Assert.True(o.HasSnapshots);
        Assert.Equal(6, o.Charts.Count);
        Assert.Equal("Recorded at the end of each season, 2024/25 to 2025/26: 2 seasons.", o.SnapshotNote);
        var crowd = o.Charts[0];
        Assert.True(crowd.HasSecond);
        Assert.Equal(("2024/25", "2025/26", 2), (crowd.First, crowd.Last, crowd.Points));
        Assert.False(o.Charts[1].HasSecond);

        // the trophy cabinet: won in the game, newest first, then before it
        Assert.Equal(("2024/25", "good"), (o.Cabinet[0].Season, o.Cabinet[0].Kind));
        Assert.Contains(o.Cabinet, t => t.Kind == "info" && t.Title.StartsWith("Promoted from ", StringComparison.Ordinal));
        Assert.Contains(o.Cabinet, t => t.Kind == "neutral" && t.Title == "Heritage Honour");
        Assert.DoesNotContain(o.Cabinet, t => t.Season == "2025/26");

        // the seasons: champions and promoted, relegated, and ordinals
        var lines = o.Seasons.ToDictionary(s => s.Season);
        Assert.Equal(7, lines.Count);
        Assert.EndsWith(": champions and promoted", lines["2024/25"].Headline, StringComparison.Ordinal);
        Assert.StartsWith("1st of 2 in ", lines["2024/25"].Headline, StringComparison.Ordinal);
        Assert.Equal("good", lines["2024/25"].Kind);
        Assert.True(lines["2024/25"].HasDetail);
        Assert.Contains("Built: ", lines["2024/25"].Detail, StringComparison.Ordinal);
        Assert.Contains("a roof", lines["2024/25"].Detail, StringComparison.Ordinal);
        Assert.EndsWith(": relegated", lines["2025/26"].Headline, StringComparison.Ordinal);
        Assert.Equal("bad", lines["2025/26"].Kind);
        Assert.EndsWith(": promoted", lines["2022/23"].Headline, StringComparison.Ordinal);
        Assert.StartsWith("2nd ", lines["2018/19"].Headline, StringComparison.Ordinal);
        Assert.StartsWith("3rd ", lines["2019/20"].Headline, StringComparison.Ordinal);
        Assert.StartsWith("11th ", lines["2020/21"].Headline, StringComparison.Ordinal);
        Assert.StartsWith("13th ", lines["2021/22"].Headline, StringComparison.Ordinal);
        Assert.StartsWith("21st ", lines["2022/23"].Headline, StringComparison.Ordinal);
        Assert.False(lines["2018/19"].HasDetail);

        // heritage of every kind, and the ground's changes in words
        Assert.Equal(["Founded", "Honour", "Former ground", "Player", "Manager"], o.Heritage.Where(h => h.Text.StartsWith("Heritage ", StringComparison.Ordinal)).Select(h => h.Kind));
        Assert.Equal(Enum.GetValues<InfraChangeKind>().Length, o.Milestones.Count(m => !m.IsMilestone));
        Assert.Contains(o.Milestones, m => m.Text == "New floodlights" && m.Kind == "neutral");
        Assert.Contains(o.Milestones, m => m.Text == "The ground's exterior is rebuilt");
        Assert.Contains(o.Milestones, m => m.Text.EndsWith(": a video screen", StringComparison.Ordinal));
        Assert.Contains(o.Milestones, m => m.Text.EndsWith(" filled in: 100 seats", StringComparison.Ordinal));
        Assert.Contains(o.Milestones, m => m.Text.EndsWith(": a second tier of 100 seats", StringComparison.Ordinal));
        Assert.Contains(o.Milestones, m => m.Text.EndsWith(" expanded by 100 seats", StringComparison.Ordinal));

        // records: a keeper's clean sheets, a player over two seasons, and one no longer in the world
        var unknown = o.Records.Single(r => r.Name == "Unknown");
        Assert.Equal(("2025/26", "280 apps, 0 goals"), (unknown.Seasons, unknown.Figures));
        Assert.Equal("300 apps, 90 clean sheets", o.Records.Single(r => r.Name == keeper.Name).Figures);
        var two = o.Records.Single(r => r.Name == striker.Name);
        Assert.Equal(("2024/25 to 2025/26", "300 apps, 120 goals"), (two.Seasons, two.Figures));

        // the trend: recorded seasons from their snapshots, with no crowd shown as a dash
        Assert.Equal("2024/25", o.Trend[0].Season);
        Assert.Equal("-", o.Trend[0].CrowdText);
        Assert.Equal(w.SeasonSnapshots[i24].Capacity, o.Trend[0].Capacity);

        // the ground as it was: the newest season first, then an older one that held fewer
        Assert.Equal(["2025/26", "2024/25"], o.PastSeasons.Select(c => c.Name));
        Assert.EndsWith(", as it holds today.", o.PastNote, StringComparison.Ordinal);
        o.PastSeason = o.PastSeasons[1];
        Assert.NotNull(o.PastDrawing);
        Assert.EndsWith($"(it holds {seats.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} today).", o.PastNote, StringComparison.Ordinal);
        o.Refresh(w);   // the season chosen is kept
        Assert.Equal(2024, o.PastSeason!.Value);
        Assert.NotNull(o.PastDrawing);
        o.PastSeason = new Choice(1990, "1990/91");   // no snapshot
        Assert.Null(o.PastDrawing);
        Assert.Equal("", o.PastNote);
    }

    [Fact(DisplayName = "Overview page: a save from before season records says why the past isn't charted")]
    public void History_before_records()
    {
        var (w, club) = Career();
        w.SeasonRecords.Add(new SeasonRecord(w.SeasonYear, club.Competition, [new SeasonTableRow(club.Id, 4, 46, 20, 10, 16, 60, 50, 70)], null, 0));
        var o = new InfrastructureViewModel(null!);
        o.Refresh(w);
        Assert.False(o.HasSnapshots);
        Assert.Equal($"The club's figures are recorded at the end of each season, starting at the end of {w.SeasonYear + 1}/{(w.SeasonYear + 2) % 100:00}. "
                     + "This save was made before the game kept season records, so the seasons already played aren't charted.", o.SnapshotNote);
        Assert.Empty(o.PastSeasons);
        Assert.Null(o.PastDrawing);
        Assert.StartsWith("4th of 1 in ", Assert.Single(o.Seasons).Headline, StringComparison.Ordinal);

        SeasonSnapshots.Take(w, w.SeasonYear);
        o.Refresh(w);
        Assert.EndsWith(": 1 season.", o.SnapshotNote, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Overview page: out of work, the ground as it was is not drawn")]
    public void Unemployed_past()
    {
        var o = new InfrastructureViewModel(null!);
        o.PastSeason = new Choice(2024, "2024/25");   // nothing read yet
        Assert.Null(o.PastDrawing);
        var (w, _) = TestWorlds.New();
        o.Refresh(w);
        o.PastSeason = new Choice(2025, "2025/26");
        Assert.Null(o.PastDrawing);
        Assert.Null(o.StadiumPanel);
        Assert.Empty(o.Panels);
    }

    [Fact(DisplayName = "Overview page: rows read their figures: no crowd is a dash, a milestone is good, a chart with no seasons is blank")]
    public void Rows()
    {
        Assert.Equal("-", new TrendRow("2026/27", 10_000, 0, 0, 1, 0).CrowdText);
        Assert.Equal("8,000", new TrendRow("2026/27", 10_000, 8_000, 0, 1, 0.8).CrowdText);
        Assert.Equal("good", new MilestoneRow("1 Jul", "x", true).Kind);
        Assert.Equal("neutral", new MilestoneRow("1 Jul", "x", false).Kind);
        Assert.Equal("12 apps, 3 goals", new ClubRecordRow("A", "2026/27", 12, 3, 0).Figures);
        Assert.Equal("12 apps, 5 clean sheets", new ClubRecordRow("A", "2026/27", 12, 0, 5).Figures);
        var empty = new HistoryChart("x", "y", [], []);
        Assert.Equal(("", "", false, 0), (empty.First, empty.Last, empty.HasSecond, empty.Points));
        Assert.False(new HistoryChart("x", "y", [1], ["a"], []).HasSecond);
    }
}
