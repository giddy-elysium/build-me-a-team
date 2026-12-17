using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Simulation;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 4b: the youth academy.</summary>
public sealed class AcademyTests
{
    static readonly string[] Keys = ["academy-pitches", "academy-coaching", "academy-building", "youth-scouting", "education-welfare", "boarding"];

    static void SetAll(Club club, int level)
    {
        foreach (var k in Keys)
        {
            var f = club.Facilities.FirstOrDefault(f => f.Key == k);
            if (f is null) club.Facilities.Add(new Facility { Key = k, Level = level, Condition = 1 });
            else f.Level = level;
        }
    }

    static (World World, Club Club) Reference()
    {
        var (w, _) = TestWorlds.New();
        var club = w.Clubs.First(c => c.StaffIn(StaffRole.HeadOfYouth) is not null);
        club.Facilities = StadiumFacilities.Starting(ChannelCurve.ReferenceTier, 1.0);
        club.Buildings.Clear();
        return (w, club);
    }

    [Fact(DisplayName = "4b The catalogue has six academy facilities and four academy grades, the lowest needing nothing")]
    public void Catalogue_academy()
    {
        var cat = Catalogue.Current;
        Assert.Equal(Keys, cat.Facilities.Where(f => Catalogue.AcademyCategories.Any(c => c.Key == f.Category)).Select(f => f.Key));
        Assert.Equal([1, 2, 3, 4], cat.AcademyGrades.Select(g => g.Grade));
        Assert.Empty(cat.AcademyGrades[^1].Needs);
        Assert.Empty(cat.Check());
    }

    [Fact(DisplayName = "4b A typical second-division academy is neutral; better facilities raise quality, reach and retention")]
    public void Effects()
    {
        var (w, club) = Reference();
        Assert.Equal(0, ChannelCurve.Gain(w, club.Id, Academy.Quality), 9);
        Assert.Equal(Academy.GemChance, Academy.ExceptionalChance(w, club.Id), 9);
        Assert.Equal(Academy.LeaveChance, Academy.LoseBestChance(w, club.Id), 9);
        Assert.Equal(0, Academy.ExtraProspectChance(w, club.Id), 9);
        double before = Academy.LevelBonus(w, club.Id);
        int rating = Academy.Rating(w, club.Id);

        SetAll(club, 10);
        Assert.True(Academy.LevelBonus(w, club.Id) > before);
        Assert.True(Academy.ExceptionalChance(w, club.Id) > Academy.GemChance);
        Assert.True(Academy.LoseBestChance(w, club.Id) < Academy.LeaveChance);
        Assert.True(Academy.ExtraProspectChance(w, club.Id) > 0);
        Assert.True(Academy.Rating(w, club.Id) > rating);
        Assert.True(Academy.ReachMiles(w, club.Id) > 10);

        // without a head of youth, the facilities give less and the top grades are out of reach
        club.StaffByRole[(int)StaffRole.HeadOfYouth] = null;
        Assert.True(Academy.Rating(w, club.Id) < 100);
        Assert.False(Academy.Grade(w, club.Id)!.NeedsHead);
    }

    [Fact(DisplayName = "4b The academy's grade is the best standard it meets; each division starts at its own")]
    public void Grades()
    {
        var (w, club) = Reference();
        Assert.Equal(2, Academy.Grade(w, club.Id)!.Grade);
        SetAll(club, 10);
        Assert.Equal(1, Academy.Grade(w, club.Id)!.Grade);
        Assert.Equal(Catalogue.Current.AcademyGrades[0].Prospects, Academy.GradeProspects(w, club.Id));
        SetAll(club, 0);
        Assert.Equal(4, Academy.Grade(w, club.Id)!.Grade);
        var missing = Academy.Missing(club, Catalogue.Current.AcademyGrades[2]);
        Assert.NotEmpty(missing);
        Assert.All(missing, m => Assert.Equal(0, m.Have));

        foreach (var c in w.Clubs.Where(c => c != club && c.StaffIn(StaffRole.HeadOfYouth) is not null))
            Assert.Equal(w.Tier(c.Id), Academy.Grade(w, c.Id)!.Grade);
    }

    [Fact(DisplayName = "4b The intake grows with the academy: a top academy brings more and better prospects than a poor one")]
    public void Intake()
    {
        (int Count, double Level) Run(int level)
        {
            var (w, _) = TestWorlds.New();
            foreach (var c in w.Clubs) SetAll(c, level);
            var before = w.Players.Where(p => p is not null).Select(p => p!.Id).ToHashSet();
            w.Date = new DateOnly(w.Date.Year + 1, 3, 15);
            SquadLifecycle.YouthIntake(w);
            var fresh = w.Players.Where(p => p is not null && !before.Contains(p.Id)).Select(p => p!).ToList();
            return (fresh.Count, fresh.Average(p => p.Ability));
        }
        var poor = Run(0);
        var top = Run(10);
        Assert.True(top.Count > poor.Count, $"{top.Count} vs {poor.Count}");
        Assert.True(top.Level > poor.Level, $"{top.Level} vs {poor.Level}");
    }

    [Fact(DisplayName = "4b A club's best prospect may go to a better academy in a higher division, never a worse one")]
    public void Suitors()
    {
        var (w, _) = TestWorlds.New();
        var low = w.Clubs.First(c => w.Tier(c.Id) == 3);
        var ratings = w.Clubs.ToDictionary(c => c.Id, c => Academy.Rating(w, c.Id));
        if (Academy.Suitor(w, low.Id, ratings) is { } s)
        {
            Assert.True(w.Tier(s) < 3);
            Assert.True(ratings[s] > ratings[low.Id]);
        }
        var best = w.Clubs.MaxBy(c => ratings[c.Id])!;
        if (w.Tier(best.Id) == 1) Assert.Null(Academy.Suitor(w, best.Id, ratings));
    }

    [Fact(DisplayName = "4b The Youth academy page shows the rating, grade and reach, and what the next grade needs")]
    public async Task Academy_page()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var page = shell.Academy;
        Assert.Equal("Youth academy", page.Title);
        shell.NavigateTo("Youth academy");
        page.Refresh(shell.World);
        Assert.Equal(Catalogue.AcademyCategories.Select(c => c.Name), page.Groups.Select(g => g.Name));
        Assert.Equal(["Academy rating", "Standard", "Scouts look", "Being built"], page.Tiles.Select(t => t.Caption));
        Assert.Equal(4, page.Effects.Count);
        Assert.NotEqual("", page.Note);
        Assert.Null(page.Drawing);
    }
}
