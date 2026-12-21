using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Grounds 2.0 slice G10a: the Overview as the grounds' headquarters.</summary>
public sealed class HeadquartersTests : IDisposable
{
    readonly TempDir _dir = new();
    readonly GameWorker _worker = new();

    public void Dispose()
    {
        _worker.Dispose();
        _dir.Dispose();
    }

    async Task<(ShellViewModel Shell, Club Club)> Career()
    {
        var (shell, _) = await AppTests.NewCareer(new CareerStore(_dir.Path), _worker);
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        return (shell, club);
    }

    static void SetLevel(Club club, string key, int level)
    {
        var f = club.Facilities.FirstOrDefault(x => x.Key == key);
        if (f is null) club.Facilities.Add(new Facility { Key = key, Level = level, Condition = 1 });
        else f.Level = level;
    }

    [Fact(DisplayName = "G10a The Overview is the grounds' headquarters: the ground drawn, a panel for each part linking to its page, and the season's money from the accounts")]
    public async Task Headquarters()
    {
        var (shell, club) = await Career();
        using var _shell = shell;
        var w = shell.World;
        var o = shell.Infrastructure;
        o.Refresh(w);

        Assert.NotNull(o.GroundNow);
        Assert.NotNull(o.StadiumPanel);
        Assert.StartsWith(club.TotalOpenCapacity.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), o.StadiumPanel.Headline, StringComparison.Ordinal);
        Assert.Equal(["Facilities", "Training centre", "Youth academy", "Estate", "Projects", "Ground rules"], o.Panels.Select(p => p.Title));
        Assert.Contains(TrainingCentre.Rating(w, club.Id).ToString(System.Globalization.CultureInfo.InvariantCulture), o.Panels[1].Headline, StringComparison.Ordinal);
        Assert.Contains(Academy.Rating(w, club.Id).ToString(System.Globalization.CultureInfo.InvariantCulture), o.Panels[2].Headline, StringComparison.Ordinal);
        Assert.Equal("Licensed", o.Panels[5].Headline);
        foreach (var p in o.Panels.Append(o.StadiumPanel))
        {
            p.Go.Execute(null);
            Assert.Equal(p.Where, shell.SelectedPage.Title);
        }
        o.OpenFinances.Execute(null);
        Assert.Equal("Finances", shell.SelectedPage.Title);

        // the money comes from the accounts: a gate taken shows, and work ordered shows what is still to pay
        long before = w.Finance.Where(t => t.Club == club.Id && t.Category == FinanceCategory.GateReceipts && (t.Date.Month >= 7 ? t.Date.Year : t.Date.Year - 1) == w.SeasonYear).Sum(t => t.Amount);
        w.Finance.Add(new FinanceTxn(w.Date, club.Id, FinanceCategory.GateReceipts, 123_000, null));
        club.Stands[(int)StandSide.East].Roof = false;
        Assert.True(Stadium.Build(w, club.Id, StandSide.East, StadiumWork.Roof).Ok);
        o.Refresh(w);
        Assert.Equal(Format.Money(before + 123_000), o.Money.Single(m => m.Name == "Gate receipts").Amount);
        Assert.Equal(Format.Money(club.Balance), o.Money.Single(m => m.Name == "Balance today").Amount);
        long owed = w.Projects.Where(p => p.Club == club.Id).Sum(p => p.Owed);
        Assert.Equal(Format.Money(owed), o.Money.Single(m => m.Name == "Still to pay on projects").Amount);
        Assert.Equal("1 under way", o.Panels[4].Headline);
    }

    [Fact(DisplayName = "G10a Recommendations say why and link to their page: the academy's next grade, a worn facility, the masterplan, payments beyond the balance")]
    public async Task Recommendations()
    {
        var (shell, club) = await Career();
        using var _shell = shell;
        var w = shell.World;
        var o = shell.Infrastructure;
        var cat = Catalogue.Current;

        // the academy one facility short of Category 3
        var three = cat.AcademyGrades.Single(g => g.Grade == 3);
        Assert.False(three.NeedsHead);
        foreach (var g in cat.AcademyGrades) foreach (var n in g.Needs) SetLevel(club, n.Key, 0);
        foreach (var n in three.Needs) SetLevel(club, n.Key, n.Level);
        SetLevel(club, three.Needs[0].Key, three.Needs[0].Level - 1);
        Assert.Equal(4, Academy.Grade(w, club.Id)!.Grade);

        // a worn facility
        var worn = club.Facilities.First(f => f.Level > 0 && cat.Find(f.Key) is { } d && d.Category is not null && !cat.AcademyGrades.Any(g => g.Needs.Any(n => n.Key == f.Key)));
        worn.Condition = 0.3;

        // a proposal, and approved work the club can't pay for
        Assert.True(Stadium.Expand(w, club.Id, StandSide.North, 2_000, terms: new ProjectTerms(Propose: true)).Ok);
        club.Stands[(int)StandSide.East].Roof = false;
        Assert.True(Stadium.Build(w, club.Id, StandSide.East, StadiumWork.Roof, new ProjectTerms(Staged: true)).Ok);
        Assert.True(w.Projects.Sum(p => p.Club == club.Id ? p.Owed : 0) > 0);
        club.Balance = 0;

        o.Refresh(w);
        var academy = o.Recommendations.Single(r => r.Title == "Raise the academy to Category 3");
        Assert.Equal("Youth academy", academy.Where);
        Assert.Contains($"level {three.Needs[0].Level}", academy.Why, StringComparison.Ordinal);
        var refurbish = o.Recommendations.Single(r => r.Title.StartsWith("Refurbish the", StringComparison.Ordinal));
        Assert.Contains("30%", refurbish.Why, StringComparison.Ordinal);
        Assert.Contains(o.Recommendations, r => r.Title == "Decide on the masterplan" && r.Where == "Projects");
        var money = o.Recommendations.Single(r => r.Title == "Find the money for the building work");
        Assert.Contains(Format.Money(w.Projects.Where(p => p.Club == club.Id).Sum(p => p.Owed)), money.Why, StringComparison.Ordinal);
        foreach (var r in o.Recommendations)
        {
            Assert.False(string.IsNullOrWhiteSpace(r.Why));
            r.Go.Execute(null);
            Assert.Equal(r.Where, shell.SelectedPage.Title);
        }
    }
}
