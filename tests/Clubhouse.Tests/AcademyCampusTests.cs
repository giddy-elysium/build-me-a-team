using System.Text.Json.Nodes;
using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Grounds 2.0 slices G5a and G5b: the academy's campus, its five stages, and the grade roadmap.</summary>
public sealed class AcademyCampusTests
{
    static readonly string[] AcademyKeys = [.. Catalogue.Current.Facilities
        .Where(f => Catalogue.AcademyCategories.Any(c => c.Key == f.Category)).Select(f => f.Key)];

    /// <summary>A career club with nothing in its academy, a head of youth, and its own training ground or not.</summary>
    internal static (World World, Club Club) Bare(bool trainingGround)
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        club.TrainingGround = trainingGround ? TrainingGround.Founded : null;
        foreach (var key in AcademyKeys)
        {
            var f = club.Facilities.FirstOrDefault(x => x.Key == key);
            if (f is null) club.Facilities.Add(f = new Facility { Key = key });
            f.Level = 0;
        }
        club.StaffByRole[(int)StaffRole.HeadOfYouth] ??= w.Clubs.Select(c => c.StaffIn(StaffRole.HeadOfYouth)).First(p => p is not null);
        club.Campus.Clear();
        Campus.PlaceAll(w, club);
        return (w, club);
    }

    static void Set(World w, Club club, string key, int level)
    {
        club.Facilities.First(f => f.Key == key).Level = level;
        Campus.PlaceAll(w, club);
    }

    /// <summary>Raise the academy to exactly what a grade needs.</summary>
    internal static void Meet(World w, Club club, int grade)
    {
        foreach (var n in Catalogue.Current.AcademyGrades.Single(g => g.Grade == grade).Needs)
            if (StadiumFacilities.LevelOf(club, n.Key) < n.Level) Set(w, club, n.Key, n.Level);
    }

    [Fact(DisplayName = "G5a The academy's five stages follow its grade and its pitches, with small-sided areas and, at the top grade, the mini-stadium")]
    public void Five_stages()
    {
        var art = ArtCatalogue.Current;
        Assert.Equal(5, art.Academy.Count);
        var (w, club) = Bare(trainingGround: true);
        var versions = new List<string>();
        void Expect(int index, int grade)
        {
            Assert.Equal(grade, Academy.Grade(w, club.Id)!.Grade);
            var scene = CampusScene.Of(w, club.Id, CampusKind.Academy);
            Assert.Equal(index, scene.AcademyIndex);
            Assert.Equal(art.Academy[index], scene.AcademyLook);
            Assert.Equal(art.Academy[index].SmallSided, scene.Pieces.Count(p => p.Kind == PlotKind.SmallSided && p.InUse));
            Assert.Equal(index == 4, scene.Pieces.Single(p => p.Kind == PlotKind.MiniStadium).InUse);
            versions.Add(scene.Version);
        }

        // a borrowed school field
        Set(w, club, "academy-pitches", 1);
        Expect(0, 4);
        var field = Assert.Single(CampusScene.Of(w, club.Id, CampusKind.Academy).Pieces, p => p.Kind == PlotKind.Pitch && p.InUse);
        Assert.Equal("school", field.Surface);
        // a pitch of its own, still Category 4
        Set(w, club, "academy-pitches", 2);
        Expect(1, 4);
        Meet(w, club, 3);
        Expect(2, 3);
        Meet(w, club, 2);
        Expect(3, 2);
        Meet(w, club, 1);
        Expect(4, 1);
        Assert.Equal(versions.Count, versions.Distinct().Count());
    }

    [Fact(DisplayName = "G5a The academy has its own grounds at the training ground, and shares the small site beside the stadium without one")]
    public void Own_or_shared_layout()
    {
        var (w, club) = Bare(trainingGround: false);
        Meet(w, club, 3);
        var academy = CampusScene.Of(w, club.Id, CampusKind.Academy);
        var senior = CampusScene.Of(w, club.Id, CampusKind.Senior);
        Assert.Same(Campus.Small, academy.Layout);
        Assert.Same(Campus.Small, senior.Layout);
        Assert.True(academy.Shared);
        // one site, split: each campus's plots are its own on its page, and the other's are drawn but not picked
        foreach (var piece in academy.Pieces.Where(p => p.Kind == PlotKind.Pitch))
            Assert.Equal(piece.Plot.For == CampusKind.Academy, piece.Ours);
        foreach (var piece in senior.Pieces.Where(p => p.Kind == PlotKind.Pitch))
            Assert.Equal(piece.Plot.For == CampusKind.Senior, piece.Ours);
        Assert.Equal(academy.Pieces.Select(p => (p.Id, p.Facility)), senior.Pieces.Select(p => (p.Id, p.Facility)));

        var (w2, club2) = Bare(trainingGround: true);
        Meet(w2, club2, 2);
        var own = CampusScene.Of(w2, club2.Id, CampusKind.Academy);
        Assert.Same(Campus.Standard, own.Layout);
        Assert.False(own.Shared);
        Assert.Equal(6, own.Pieces.Count(p => p.Kind == PlotKind.Pitch));
        Assert.Equal(2, own.Pieces.Count(p => p.Kind == PlotKind.SmallSided));
        Assert.Single(own.Pieces, p => p.Kind == PlotKind.MiniStadium);
        Assert.Single(own.Pieces, p => p.Kind == PlotKind.Hall);
        Assert.Equal("academy-building", own.Piece(Campus.PlacementOf(club2, "academy-building")!.Plot)!.Facility);
        Assert.StartsWith("A-", Campus.PlacementOf(club2, "academy-building")!.Plot);
        Assert.DoesNotContain(CampusScene.Of(w2, club2.Id, CampusKind.Senior).Pieces, p => p.Facility == "academy-building");
    }

    static string Shipped()
    {
        using var stream = typeof(ArtCatalogue).Assembly.GetManifestResourceStream("Clubhouse.App.Content.art.json")!;
        return new StreamReader(stream).ReadToEnd();
    }

    static string ProblemsWith(Action<JsonArray> change)
    {
        var json = JsonNode.Parse(Shipped())!.AsObject();
        change(json["academy"]!.AsArray());
        return Assert.Throws<FormatException>(() => ArtCatalogue.Parse(json.ToJsonString())).Message;
    }

    [Fact(DisplayName = "G5a Broken academy stages are refused: five stages, in order, from the lowest grade to the top one with the mini-stadium")]
    public void Broken_stages_refused()
    {
        Assert.Contains("five stages", ProblemsWith(a => a.RemoveAt(2)));
        Assert.Contains("unknown detail 'moat'", ProblemsWith(a => a[1]!["details"]!.AsArray().Add("moat")));
        Assert.Contains("must come after", ProblemsWith(a => a[3]!["grade"] = 4));
        Assert.Contains("takes away", ProblemsWith(a => a[4]!["details"]!.AsArray().RemoveAt(0)));
        Assert.Contains("Only the top academy stage has the mini-stadium", ProblemsWith(a => a[3]!["details"]!.AsArray().Add("mini-stadium")));
        Assert.Contains("no grade 7", ProblemsWith(a => a[0]!["grade"] = 7));
    }

    [Fact(DisplayName = "G5a The Youth academy page draws the academy's grounds and says which of the five stages it is at and what the next brings")]
    public async Task Page_draws_academy()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        club.TrainingGround = TrainingGround.Founded;
        foreach (var key in AcademyKeys) club.Facilities.First(f => f.Key == key).Level = 0;
        club.StaffByRole[(int)StaffRole.HeadOfYouth] ??= shell.World.Clubs.Select(c => c.StaffIn(StaffRole.HeadOfYouth)).First(p => p is not null);
        club.Campus.Clear();
        Meet(shell.World, club, 3);
        var page = shell.Academy;
        shell.NavigateTo("Youth academy");
        page.Refresh(shell.World);
        Assert.True(page.ShowCampus);
        Assert.Equal(CampusKind.Academy, page.CampusDrawing!.Kind);
        Assert.Equal("The academy's grounds", page.CampusTitle);
        Assert.StartsWith("Stage 3 of 5: Part-time.", page.CampusStage);
        Assert.Contains("Next, Full-time, comes with reaching Category 2", page.CampusStage);
        // clicking a youth pitch opens the academy's pitches
        page.PickPlot(page.CampusDrawing.Pieces.First(p => p.Kind == PlotKind.Pitch && p.InUse).Id);
        Assert.Equal("academy-pitches", page.Selected!.Key);
        Assert.Equal("", shell.Training.CampusStage);
    }

    // ---------------------------------------------------------------- G5b: the grade roadmap

    /// <summary>A Category 3 academy two upgrades short of Category 2: the coaching and the scouting one level each.</summary>
    static void TwoShort(World w, Club club)
    {
        Meet(w, club, 3);
        Meet(w, club, 2);
        club.Facilities.First(f => f.Key == "academy-coaching").Level -= 1;
        club.Facilities.First(f => f.Key == "youth-scouting").Level -= 1;
    }

    [Fact(DisplayName = "G5b The gap to a grade lists each requirement met or missing, what the missing levels cost and when they'd be ready")]
    public void Gap_to_a_grade()
    {
        var (w, club) = Bare(trainingGround: true);
        TwoShort(w, club);
        Assert.Equal(3, Academy.Grade(w, club.Id)!.Grade);
        var cat2 = Catalogue.Current.AcademyGrades.Single(g => g.Grade == 2);
        var gap = Academy.Gap(w, club.Id, cat2);
        Assert.Equal(cat2.Needs.Select(n => n.Key), gap.Select(g => g.Def.Key));
        var missing = gap.Where(g => !g.Met).ToList();
        Assert.Equal(["academy-coaching", "youth-scouting"], missing.Select(m => m.Def.Key));
        Assert.All(missing, m => Assert.Equal(1, m.Upgrades));
        foreach (var m in missing)
        {
            Assert.Equal(m.Def.Level(m.Need).Cost, m.Cost);
            Assert.Equal(w.Date.AddDays(m.Def.Level(m.Need).Days), m.Ready);
            Assert.Null(m.Blocked);
        }
        Assert.All(gap.Where(g => g.Met), g => Assert.Equal((0L, (DateOnly?)null), (g.Cost, g.Ready)));

        // work under way counts: its level is on the way, and the rest follows it
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, "youth-scouting").Ok);
        var scouting = Academy.Gap(w, club.Id, cat2).Single(g => g.Def.Key == "youth-scouting");
        Assert.Equal((0L, StadiumFacilities.Building(w, club.Id, "youth-scouting")!.End), (scouting.Cost, scouting.Ready!.Value));

        // without a training ground, levels the stadium has no room for are blocked
        var (w2, club2) = Bare(trainingGround: false);
        Meet(w2, club2, 3);
        var pitches = Academy.Gap(w2, club2.Id, cat2).Single(g => g.Def.Key == "academy-pitches");
        Assert.Contains("training ground", pitches.Blocked);
    }

    [Fact(DisplayName = "G5b AC-127 Given a Category 3 academy two upgrades short of Category 2, the roadmap lists exactly those two, with their combined cost and the latest completion date, and clicking one selects that building")]
    public async Task Roadmap_lists_the_gap()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var w = shell.World;
        var club = w.Club(w.Career!.Club!.Value);
        club.TrainingGround = TrainingGround.Founded;
        foreach (var key in AcademyKeys) club.Facilities.First(f => f.Key == key).Level = 0;
        club.StaffByRole[(int)StaffRole.HeadOfYouth] ??= w.Clubs.Select(c => c.StaffIn(StaffRole.HeadOfYouth)).First(p => p is not null);
        club.Campus.Clear();
        TwoShort(w, club);
        var page = shell.Academy;
        shell.NavigateTo("Youth academy");
        page.SelectedSubTab = 1;
        page.Refresh(w);
        Assert.True(page.ShowRoadmap);
        Assert.False(shell.Training.ShowRoadmap);
        Assert.StartsWith("Category 3:", page.RoadmapNow);
        Assert.Equal("Next: Category 2", page.RoadmapNextTitle);

        var missing = page.Roadmap.Where(r => !r.Met).ToList();
        Assert.Equal(["academy-coaching", "youth-scouting"], missing.Select(r => r.Key));
        var defs = missing.Select(r => Catalogue.Current.Facility(r.Key)).ToList();
        long cost = defs.Sum(d => d.Level(StadiumFacilities.LevelOf(club, d.Key) + 1).Cost);
        var latest = defs.Max(d => w.Date.AddDays(d.Level(StadiumFacilities.LevelOf(club, d.Key) + 1).Days));
        Assert.Contains("2 upgrades short", page.RoadmapTotal);
        Assert.Contains(Format.Money(cost), page.RoadmapTotal);
        Assert.Contains(Format.ShortDate(latest), page.RoadmapTotal);
        Assert.All(page.Roadmap.Where(r => r.Met), r => Assert.Equal("Met", r.Status));

        // clicking the missing scouting opens it, even from a category the page isn't showing
        missing[1].Pick!.Execute(null);
        Assert.Equal("youth-scouting", page.Selected!.Key);
        missing[0].Pick!.Execute(null);
        Assert.Equal("academy-coaching", page.Selected!.Key);
    }
}
