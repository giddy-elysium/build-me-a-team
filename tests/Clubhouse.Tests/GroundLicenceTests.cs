using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Grounds 2.0 slice G10c: Ground rules as a licensing dashboard.</summary>
public sealed class GroundLicenceTests
{
    [Fact(DisplayName = "G10c The league inspects on the 1st of next month, and a quote is given for what a rule needs")]
    public void Inspection_dates_and_remedies()
    {
        Assert.Equal(new DateOnly(2027, 1, 1), GroundRules.NextInspection(new DateOnly(2026, 12, 19)));
        Assert.Equal(new DateOnly(2027, 2, 1), GroundRules.NextInspection(new DateOnly(2027, 1, 1)));

        var (w, _, club) = TestWorlds.WithCareer();
        club.Balance = 200_000_000;
        var capacity = Catalogue.Current.RulesFor(w.Tier(club.Id)).First(r => r.Kind == "capacity");
        int has = club.Stands.Sum(s => s.Capacity);
        Assert.Null(GroundRules.RemedyFor(w, club.Id, capacity, Math.Min(has, capacity.Value)));
        var more = GroundRules.RemedyFor(w, club.Id, capacity, has + 1_000);
        Assert.NotNull(more);
        Assert.Equal("Stadium", more.Page);
        Assert.True(more.Cost > 0 && more.Days > 0);
        Assert.Null(more.Why);

        var firstAid = Catalogue.Current.RulesFor(w.Tier(club.Id)).Single(r => r.Facility == "first-aid");
        club.Facilities.Single(f => f.Key == "first-aid").Level = 1;
        var fix = GroundRules.RemedyFor(w, club.Id, firstAid, firstAid.Value);
        Assert.NotNull(fix);
        Assert.Equal("Facilities", fix.Page);
        Assert.Equal(StadiumFacilities.Next(w, club.Id, "first-aid").Next!.Cost, fix.Cost);
        Assert.Equal(firstAid.Value > 2, fix.More);
    }

    [Fact(DisplayName = "G10c The Ground rules page shows the licence, the inspections, the division now against the next, and what to do with links")]
    public async Task Licensing_dashboard()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var w = shell.World;
        var club = w.Club(w.Career!.Club!.Value);
        club.Balance = 200_000_000;
        int tier = w.Tier(club.Id);
        var page = shell.GroundRules;
        page.Refresh(w);

        // a ground that meets its rules is licensed, and the next inspection is the 1st of next month
        Assert.Equal("good", page.LicenceKind);
        Assert.StartsWith("Licensed:", page.Licence, StringComparison.Ordinal);
        Assert.Equal("Monthly inspection", page.Inspections[0].Title);
        Assert.Equal(Format.ShortDate(GroundRules.NextInspection(w.Date)), page.Inspections[0].Date);
        Assert.DoesNotContain(page.Actions, a => a.When == "Now");

        if (tier > 1)
        {
            // every requirement in either division, with the division above's figure beside this one's
            var above = w.Competitions.First(c => c.Tier == tier - 1);
            Assert.True(page.HasCompare);
            Assert.Contains(above.Name, page.CompareTitle, StringComparison.Ordinal);
            var keys = Catalogue.Current.RulesFor(tier).Concat(Catalogue.Current.RulesFor(tier - 1))
                .Select(r => r.Kind == "facility" ? r.Facility : r.Kind).Distinct().Count();
            Assert.Equal(keys, page.Compare.Count);
            var aid = page.Compare.Single(c => c.Name == Catalogue.Current.Find("first-aid")!.Name);
            Assert.NotEqual(aid.Now, aid.Next);
            Assert.Contains(page.Inspections, i => i.Title == "Promotion check");
            // the promotion check is in date order after the monthly inspection
            Assert.True(page.Inspections.ToList().FindIndex(i => i.Title == "Promotion check") > 0);
        }
        else
        {
            Assert.False(page.HasCompare);
            Assert.Contains("top division", page.CompareNote, StringComparison.Ordinal);
        }

        // a rule broken: the licence has conditions, the deadline is listed, and the fix is quoted with a link
        club.Facilities.Single(f => f.Key == "first-aid").Level = 1;
        GroundRules.Monthly(w);
        page.Refresh(w);
        var issue = club.GroundIssues.Single();
        Assert.Equal("warn", page.LicenceKind);
        Assert.Contains(Format.ShortDate(issue.Deadline), page.Licence, StringComparison.Ordinal);
        var deadline = page.Inspections.Single(i => i.Title.StartsWith("Deadline:", StringComparison.Ordinal));
        Assert.Equal(Format.ShortDate(issue.Deadline), deadline.Date);
        Assert.Equal("warn", deadline.Kind);
        var now = page.Actions.First(a => a.When == "Now");
        Assert.Equal("Facilities", now.Where);
        var quote = GroundRules.RemedyFor(w, club.Id, GroundRules.Rule(issue.Rule)!, GroundRules.Rule(issue.Rule)!.Value)!;
        Assert.Contains(Format.Money(quote.Cost), now.Detail, StringComparison.Ordinal);
        Assert.Contains("in time for", now.Detail, StringComparison.Ordinal);
        now.Go.Execute(null);
        Assert.EndsWith("Facilities", shell.Breadcrumb, StringComparison.Ordinal);

        // work under way: the deadline holds off, and the action points at Projects
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, "first-aid").Ok);
        page.Refresh(w);
        Assert.Equal("info", page.Inspections.Single(i => i.Title.StartsWith("Deadline:", StringComparison.Ordinal)).Kind);
        var building = page.Actions.First(a => a.When == "Now");
        Assert.Equal("Projects", building.Where);
        Assert.Contains("being built", building.Title, StringComparison.Ordinal);
        building.Go.Execute(null);
        Assert.EndsWith("Projects", shell.Breadcrumb, StringComparison.Ordinal);
    }
}
