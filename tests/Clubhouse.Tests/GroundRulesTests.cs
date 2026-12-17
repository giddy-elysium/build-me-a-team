using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Competition;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Simulation;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 2d: the leagues' ground rules, deadlines, penalties and refused promotion.</summary>
public sealed class GroundRulesTests
{
    /// <summary>A career club (second division) with money.</summary>
    static (World World, GameSimulator Sim, Club Club) Career()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        return (w, sim, club);
    }

    static string Json(Func<string, string> change)
    {
        using var stream = typeof(Catalogue).Assembly.GetManifestResourceStream("Clubhouse.Core.Content.infrastructure.json")!;
        using var reader = new StreamReader(stream);
        return change(reader.ReadToEnd());
    }

    [Fact(DisplayName = "2d Every division has ground rules, and a new world's grounds meet their own")]
    public void New_grounds_meet_their_rules()
    {
        var cat = Catalogue.Current;
        for (int tier = 1; tier <= 3; tier++) Assert.NotEmpty(cat.RulesFor(tier));
        Assert.Contains(cat.RulesFor(1), r => r.Entry > 0);
        Assert.Contains(cat.RulesFor(2), r => r.Entry > 0);

        var (w, _) = TestWorlds.New();
        GroundRules.Monthly(w);
        Assert.All(w.Clubs, c => Assert.Empty(c.GroundIssues));
        Assert.All(w.Clubs, c => Assert.Equal(1.0, GroundRules.CapacityShare(c)));
    }

    [Fact(DisplayName = "2d A catalogue whose rule a new ground of the division couldn't meet is refused")]
    public void Bad_rules_refused()
    {
        var e = Assert.Throws<FormatException>(() => Catalogue.Parse(Json(j => j.Replace(
            "\"key\": \"t3-first-aid\", \"tier\": 3, \"name\": \"First aid for the crowd\", \"kind\": \"facility\", \"value\": 2",
            "\"key\": \"t3-first-aid\", \"tier\": 3, \"name\": \"First aid for the crowd\", \"kind\": \"facility\", \"value\": 9"))));
        Assert.Contains("grounds in division 3 start at level", e.Message);
        e = Assert.Throws<FormatException>(() => Catalogue.Parse(Json(j => j.Replace("\"consequence\": \"fine\"", "\"consequence\": \"jail\""))));
        Assert.Contains("must be capacityCut, fine or groundShare", e.Message);
    }

    [Fact(DisplayName = "2d A rule the ground fails gets a deadline; past it the crowd is cut, until work to fix it starts")]
    public void Deadline_then_capacity_cut()
    {
        var (w, _, club) = Career();
        var stewarding = club.Facilities.Single(f => f.Key == "stewarding");
        stewarding.Level = 3;
        var rule = GroundRules.Rule("t2-stewarding")!;

        GroundRules.Monthly(w);
        var issue = Assert.Single(club.GroundIssues);
        Assert.Equal((rule.Key, w.Date.AddDays(rule.GraceDays), false), (issue.Rule, issue.Deadline, issue.Enforced));
        Assert.Contains(w.Career!.Inbox, i => i.Title == "Ground rules: work needed");

        club.Reputation = 10_000;
        var comp = w.Competition(club.Competition);
        int before = Economics.Gate(club, comp, 1.0).Attendance;
        issue.Deadline = w.Date;
        GroundRules.Monthly(w);
        Assert.True(issue.Enforced);
        Assert.Contains(w.Career!.Inbox, i => i.Title == "Ground rules enforced");
        Assert.Equal(1 - GroundRules.CutPerRule, GroundRules.CapacityShare(club), 9);
        Assert.True(Economics.Gate(club, comp, 1.0).Attendance < before);

        // work under way waives it; once finished, the rule is met and the issue goes
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, "stewarding").Ok);
        GroundRules.Monthly(w);
        Assert.False(issue.Enforced);
        Assert.Equal(1.0, GroundRules.CapacityShare(club));
        stewarding.Level = 4;
        w.Projects.Single(p => p.Facility == "stewarding").Status = ProjectStatus.Complete;
        GroundRules.Monthly(w);
        Assert.Empty(club.GroundIssues);
        Assert.Contains(w.Career!.Inbox, i => i.Title == "Ground rules met");
    }

    [Fact(DisplayName = "2d An enforced media or pitch rule is fined monthly; a worn-out facility counts a level lower")]
    public void Fines_and_wear()
    {
        var (w, _, club) = Career();
        var heating = club.Facilities.Single(f => f.Key == "undersoil-heating");
        heating.Level = 3;
        heating.Condition = 0.3;
        Assert.Equal(2, GroundRules.RuleLevel(club, "undersoil-heating"));
        GroundRules.Monthly(w);
        var issue = Assert.Single(club.GroundIssues);
        Assert.Equal("t2-undersoil-heating", issue.Rule);
        issue.Deadline = w.Date;
        long before = club.Balance;
        GroundRules.Monthly(w);
        Assert.Equal(before - GroundRules.Fine(2), club.Balance);
    }

    [Fact(DisplayName = "2d A ground too small or unlit past its deadline means a shared ground: rent from the gate, no home atmosphere")]
    public void Ground_share()
    {
        var (w, _, club) = Career();
        var comp = w.Competition(club.Competition);
        var gate = Economics.Gate(club, comp, 1.0);
        double edge = Stadium.HomeEdge(club);
        club.GroundIssues.Add(new GroundIssue { Rule = "t2-capacity", Since = w.Date, Deadline = w.Date, Enforced = true });
        Assert.True(GroundRules.SharingGround(club));
        Assert.Equal(0.01, Stadium.HomeEdge(club));
        Assert.True(edge > 0.01);
        var shared = Economics.Gate(club, comp, 1.0);
        Assert.Equal(0, shared.Spending);
        Assert.InRange(shared.Receipts, (long)(gate.Receipts * 0.6) - 1, (long)(gate.Receipts * 0.6) + 1);
    }

    [Fact(DisplayName = "2d A club whose ground misses the higher division's minimums is refused promotion; the next club goes up")]
    public void Promotion_refused()
    {
        var (w, sim) = TestWorlds.New();
        int year = w.SeasonYear;
        var last = w.Fixtures.Where(f => f.SeasonYear == year).Max(f => f.Date);
        sim.AdvanceTo(last.AddDays(1));
        Assert.True(SeasonRollover.IsSeasonComplete(w, year));

        var lower = w.Competitions.Single(c => c.Tier == 3);
        var upper = w.Competitions.Single(c => c.Tier == 2);
        var table = LeagueTable.Build(lower, w.Fixtures.Where(f => f.SeasonYear == year && f.Competition == lower.Id), w.Seed, year);
        var top = w.Club(table[0].Club);
        foreach (var s in top.Stands)
            foreach (var x in s.Sections) x.Seats /= 10;
        // building work would count towards the minimum, so call it off
        foreach (var p in w.Projects.Where(p => p.Club == top.Id && p.Status == ProjectStatus.InProgress)) p.Status = ProjectStatus.Rejected;
        Assert.Contains(GroundRules.FailsEntry(w, top.Id, 2), r => r.Kind == "capacity");
        int promoted = w.Movements.Single(m => m.Lower == lower.Id).Promoted;

        SeasonRollover.Run(w);
        Assert.Equal(lower.Id, top.Competition);
        Assert.Contains(w.News, n => n.Contains($"{top.Name} are refused promotion"));
        Assert.Equal(promoted, table.Skip(1).Take(promoted).Count(r => w.Club(r.Club).Competition == upper.Id));
    }

    [Fact(DisplayName = "2d Ground rule issues are saved and read back; older saves start with none")]
    public void Saved()
    {
        using var dir = new TempDir();
        var (w, _, club) = Career();
        club.Facilities.Single(f => f.Key == "first-aid").Level = 1;
        GroundRules.Monthly(w);
        Assert.NotEmpty(club.GroundIssues);
        club.GroundIssues[0].Enforced = true;
        var meta = SaveFile.Write(w, dir.File("g.db"), "test", new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc));
        var (back, _) = SaveFile.Read(dir.File("g.db"));
        Assert.Equal(meta.WorldHash, back.ComputeHash());
        Assert.Null(WorldComparer.FirstDifference(w, back));
        var b = back.Club(club.Id).GroundIssues[0];
        var a = club.GroundIssues[0];
        Assert.Equal((a.Rule, a.Since, a.Deadline, a.Enforced), (b.Rule, b.Since, b.Deadline, b.Enforced));

        string old = dir.File("old.db");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "golden", "v2-infra-1a.db"), old);
        var (migrated, _) = SaveFile.Read(old);
        Assert.All(migrated.Clubs, c => Assert.Empty(c.GroundIssues));
    }

    [Fact(DisplayName = "2d The Ground rules page lists the division's rules against the ground, and the minimums for promotion")]
    public async Task Ground_rules_page()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        int tier = shell.World.Tier(club.Id);
        shell.NavigateTo("Ground rules");
        Assert.Equal("Grounds › Ground rules", shell.Breadcrumb);
        var page = shell.GroundRules;
        page.Refresh(shell.World);
        Assert.Equal(Catalogue.Current.RulesFor(tier).Count(), page.Rules.Count);
        Assert.All(page.Rules, r => Assert.Equal("Met", r.Status));
        Assert.Equal(4, page.Tiles.Count);
        if (tier > 1) Assert.Equal(Catalogue.Current.RulesFor(tier - 1).Count(r => r.Entry > 0), page.Entry.Count);

        club.Facilities.Single(f => f.Key == "first-aid").Level = 1;
        GroundRules.Monthly(shell.World);
        page.Refresh(shell.World);
        var row = page.Rules.Single(r => r.Status.StartsWith("Fix by", StringComparison.Ordinal));
        Assert.True(row.HasGo);
        Assert.Equal("Facilities", row.Where);
        shell.Infrastructure.Refresh(shell.World);
        Assert.Contains(shell.Infrastructure.Recommendations, r => r.Where == "Ground rules");
    }
}
