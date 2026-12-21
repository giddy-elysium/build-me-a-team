using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>
/// The Facilities, Training centre and Youth academy pages in every state: what each shows and what its buttons send,
/// with no money, a board that refuses, work planned or under way, worn facilities, the top level, plots and campuses.
/// </summary>
public sealed class FacilitiesPageTests
{
    static readonly FacilityPage[] Kinds = [FacilityPage.Stadium, FacilityPage.Training, FacilityPage.Academy];

    /// <summary>A career club with money and a willing board.</summary>
    static (World World, Club Club) Rich(bool trainingGround = true)
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        club.TrainingGround = trainingGround ? TrainingGround.Founded : null;
        foreach (var f in club.Facilities) f.Condition = 1;
        return (w, club);
    }

    static FacilitiesViewModel Page(World w, FacilityPage kind = FacilityPage.Stadium)
    {
        var page = new FacilitiesViewModel(null!, kind);
        page.Refresh(w);
        return page;
    }

    static IEnumerable<FacilityRow> Rows(FacilitiesViewModel page) => page.Groups.SelectMany(g => g.Rows);
    static FacilityRow Row(FacilitiesViewModel page, string key) => Rows(page).Single(r => r.Key == key);

    static IEnumerable<FacilityDef> DefsOf(FacilityPage kind)
    {
        var cats = (kind switch
        {
            FacilityPage.Training => Catalogue.TrainingCategories,
            FacilityPage.Academy => Catalogue.AcademyCategories,
            _ => Catalogue.Categories,
        }).Select(c => c.Key).ToHashSet();
        return Catalogue.Current.Facilities.Where(f => cats.Contains(f.Category));
    }

    static Facility Have(Club club, string key, int level, double condition = 1)
    {
        var f = club.Facilities.FirstOrDefault(x => x.Key == key);
        if (f is null) club.Facilities.Add(f = new Facility { Key = key });
        f.Level = level;
        f.Condition = condition;
        return f;
    }

    static FacilityProject Work(World w, Club club, string key, ProjectStatus status, int days = 60, string section = "seated")
    {
        var p = new FacilityProject
        {
            Id = w.Projects.Count, Club = club.Id, Stand = StandSide.West, Work = StadiumWork.Facility, Facility = key, Section = section,
            FacilityLevel = StadiumFacilities.LevelOf(club, key) + 1, Cost = 1_000, AddedSeats = 0, ClosedSeats = 0,
            Start = status == ProjectStatus.Scheduled ? w.Date.AddDays(30) : w.Date.AddDays(-days / 2),
            End = status == ProjectStatus.Scheduled ? w.Date.AddDays(30 + days) : w.Date.AddDays(days / 2), Status = status,
        };
        w.Projects.Add(p);
        return p;
    }

    // ---------------------------------------------------------------- no club

    [Fact(DisplayName = "Facilities page: without a club, every page says so, shows nothing and its buttons do nothing")]
    public async Task No_club()
    {
        var (w, _) = TestWorlds.New();
        Assert.Null(w.Career);
        foreach (var kind in Kinds)
        {
            var page = Page(w, kind);
            Assert.Equal("You are not managing a club.", page.Empty);
            Assert.Empty(page.Groups);
            Assert.Empty(page.Tiles);
            Assert.Null(page.Selected);
            Assert.Null(page.Drawing);
            Assert.Null(page.CampusDrawing);
            Assert.Empty(page.Pins);
            Assert.False(page.HasNext);
            Assert.Equal("", page.About);
            Assert.False(page.ShowCare);
            page.PickPlot("A1");
            Assert.Null(page.SelectedPlot);
            page.SelectFacility("gym");
            Assert.Null(page.Selected);
            page.SelectedSubTab = 1;
            Assert.Empty(page.Groups);
            // nothing to act on: the commands return before reaching the shell
            await page.BuildCommand.ExecuteAsync(null);
            await page.RepairCommand.ExecuteAsync(null);
            await page.RefurbishCommand.ExecuteAsync(null);
            await page.ApplyCareCommand.ExecuteAsync(null);
            Assert.Null(page.Feedback);
        }
    }

    [Fact(DisplayName = "Facilities page: a manager out of work sees no club on any page, and the care choice is blank")]
    public void Out_of_work()
    {
        var (w, _) = TestWorlds.New();
        Clubhouse.Core.Careers.CareerCommands.Start(w, null);
        Assert.NotNull(w.Career);
        Assert.Null(w.Career!.Club);
        foreach (var kind in Kinds)
        {
            var page = new FacilitiesViewModel(null!, kind);
            page.SelectedSubTab = 1;   // before the page has a world: nothing to show yet
            Assert.Empty(page.Groups);
            page.Refresh(w);
            Assert.Equal("You are not managing a club.", page.Empty);
            Assert.Null(page.CareLevel);
            Assert.Equal("", page.CareHint);
        }
    }

    [Fact(DisplayName = "Facilities page: choosing nothing, a facility the catalogue doesn't know, or one in another pill")]
    public void Odd_choices()
    {
        var (w, club) = Rich();
        // a facility the club has no record of at all
        var missing = Catalogue.Current.Facilities.First(d => Catalogue.Categories.Any(c => c.Key == d.Category) && d.Key != club.Facilities[0].Key);
        club.Facilities.RemoveAll(f => f.Key == missing.Key);
        var page = Page(w);
        var row = Row(page, missing.Key);
        Assert.Equal(("", "None", 0.0), (row.Condition, row.LevelText, row.LevelShare));

        // nothing chosen: the panel is blank
        var was = page.Selected!;
        page.Selected = null;
        Assert.False(was.IsSelected);
        Assert.Null(page.SelectedKey);
        Assert.False(page.HasNext);
        Assert.Equal(("", "", "", ""), (page.About, page.Now, page.NextTitle, page.Approval));
        Assert.Null(page.NoNext);
        Assert.Empty(page.NextFacts);

        // a row whose facility isn't in the catalogue: the panel stays blank too
        page.Selected = new FacilityRow("no-such-facility", "Nothing", 0, 0, "", "", "", "neutral");
        Assert.Equal(0.0, page.Selected.LevelShare);
        Assert.Equal("", page.About);
        Assert.False(page.CanRepair || page.CanRefurbish);

        // a facility in another pill: the page goes back to all of them
        page.SelectedSubTab = 1;
        var elsewhere = Catalogue.Current.Facilities.First(d => d.Category == Catalogue.Categories[^1].Key).Key;
        page.SelectFacility(elsewhere);
        Assert.Equal(0, page.SelectedSubTab);
        Assert.Equal(elsewhere, page.Selected!.Key);
        page.SelectFacility("no-such-facility");
        Assert.Equal(elsewhere, page.Selected!.Key);
    }

    [Fact(DisplayName = "Facilities page: in the top division a training ground is within the manager's authority")]
    public void Training_ground_within_authority()
    {
        var (w, _) = TestWorlds.New();
        var club = w.Club(w.Competitions[0].Clubs[0]);
        Clubhouse.Core.Careers.CareerCommands.Start(w, club.Id);
        club.Balance = 500_000_000;
        club.TrainingGround = null;
        long cost = TrainingGround.Cost(1);
        Assert.True(cost <= Stadium.Authority(1));
        var page = Page(w, FacilityPage.Training);
        Assert.True(page.CanBuildSite);
        Assert.Equal("neutral", page.SiteKind);
        Assert.DoesNotContain("the board decides", page.SiteText);
        Assert.Equal($"Buy a training ground: {Format.Money(cost)}", page.SiteLabel);
    }

    [Fact(DisplayName = "Facilities page: a campus building being refurbished keeps its look, without a building phase")]
    public void Refurbishing_a_campus_building()
    {
        var (w, club) = Rich();
        Have(club, "gym", Math.Max(2, StadiumFacilities.LevelOf(club, "gym")), 0.3);
        club.Campus.Clear();
        Campus.PlaceAll(w, club);
        Assert.True(FacilityMaintenance.Refurbish(w, club.Id, "gym").Ok);
        var page = Page(w, FacilityPage.Training);
        page.SelectFacility("gym");
        Assert.StartsWith("Refurbishing", page.Selected!.Status);
        Assert.StartsWith("Being refurbished", page.NoNext);
        Assert.DoesNotContain("Work:", page.LookText);
        Assert.StartsWith("Stands on plot", page.PlotText);

        // the roadmap's rows say whether each is met
        var academy = Page(w, FacilityPage.Academy);
        Assert.All(academy.Roadmap, r => Assert.Equal(r.Met ? ("good", "Met") : ("warn", "Missing"), (r.Kind, r.Status)));
    }

    [Fact(DisplayName = "Facilities page: before a page has a world, choosing a row or a plot draws nothing")]
    public void Before_a_world()
    {
        var page = new FacilitiesViewModel(null!, FacilityPage.Training);
        page.Selected = new FacilityRow("gym", "Gym", 1, 5, "Gym", "100%", "", "neutral");
        Assert.Equal(("", "", ""), (page.About, page.Now, page.NextTitle));
        Assert.Empty(page.NextFacts);
        page.ChosenPlot = new PlotChoice("S-B1", "Plot S-B1");
        Assert.Equal("S-B1", page.SelectedPlot);
        Assert.Null(page.CampusDrawing);

        // the stadium page has no campus to click
        var (w, _) = Rich();
        var stadium = Page(w);
        stadium.PickPlot("S-B1");
        Assert.Null(stadium.SelectedPlot);
        Assert.Null(stadium.CampusDrawing);
    }

    [Fact(DisplayName = "Facilities page: a building planned for later, clicked on the campus within its own pill, shows no work phase yet")]
    public void Planned_campus_building()
    {
        var (w, club) = Rich();
        Have(club, "gym", 1);
        club.Campus.Clear();
        Campus.PlaceAll(w, club);
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, "gym", terms: new ProjectTerms(StartOn: w.Date.AddMonths(2))).Ok);
        var page = Page(w, FacilityPage.Training);
        string category = Catalogue.Current.Facility("gym").Category;
        page.SelectedSubTab = 1 + Catalogue.TrainingCategories.Select(c => c.Key).ToList().IndexOf(category);
        page.PickPlot(Campus.PlacementOf(club, "gym")!.Plot);
        Assert.NotEqual(0, page.SelectedSubTab);
        Assert.Equal("gym", page.Selected!.Key);
        Assert.StartsWith("Planned, starts", page.Selected.Status);
        Assert.StartsWith("Level 2 is planned", page.NoNext);
        Assert.DoesNotContain("Work:", page.LookText);

        // with nothing chosen, picking a plot from the list draws no ghost
        var newcomers = Campus.Needs.Keys.Where(k => k != "gym" && Campus.KindOf(k) == CampusKind.Senior).ToList();
        foreach (var k in newcomers) Have(club, k, 0);
        club.Campus.RemoveAll(c => newcomers.Contains(c.Facility));
        page.Refresh(w);
        page.SelectFacility(newcomers.First(k => StadiumFacilities.Next(w, club.Id, k).Next is not null));
        Assert.True(page.ChoosesPlot);
        var choice = page.PlotChoices[^1];
        page.Selected = null;
        page.ChosenPlot = choice;
        Assert.False(page.CampusDrawing!.Piece(choice.Id)!.Preview);
    }

    [Fact(DisplayName = "Facilities page: each page has its own title, pills, cards and categories")]
    public void Page_kinds()
    {
        var (w, _) = Rich();
        var stadium = Page(w);
        var training = Page(w, FacilityPage.Training);
        var academy = Page(w, FacilityPage.Academy);
        Assert.Equal(("Facilities", "Training centre", "Youth academy"), (stadium.Title, training.Title, academy.Title));
        Assert.Equal(8, stadium.SubTabs.Count);
        Assert.Equal(["All", "Training", "Fitness and medical"], training.SubTabs);
        Assert.Equal(["All", "Academy", "Recruitment and welfare"], academy.SubTabs);
        Assert.Equal(("What the facilities do", "What the training centre does", "What the academy does"),
            (stadium.EffectsTitle, training.EffectsTitle, academy.EffectsTitle));
        Assert.Equal((false, true, true), (stadium.ShowSite, training.ShowSite, academy.ShowSite));
        Assert.Equal((false, true, true), (stadium.ShowCampus, training.ShowCampus, academy.ShowCampus));
        Assert.Equal((false, false, true), (stadium.ShowRoadmap, training.ShowRoadmap, academy.ShowRoadmap));
        Assert.Equal((CampusKind.Senior, CampusKind.Senior, CampusKind.Academy), (stadium.CampusKind, training.CampusKind, academy.CampusKind));
        Assert.NotNull(stadium.Drawing);
        Assert.Null(stadium.CampusDrawing);
        Assert.Null(training.Drawing);
        Assert.NotNull(training.CampusDrawing);
        Assert.Equal("", training.CampusStage);
        Assert.StartsWith("Stage ", academy.CampusStage);
        Assert.Equal("The training ground", training.CampusTitle);
        Assert.Contains("The first team's own grounds", training.CampusCaption);
        Assert.Contains("The academy's own grounds", academy.CampusCaption);
        Assert.Equal("", training.Later);

        // each pill shows its own category, and the first facility in it is chosen
        foreach (var page in new[] { stadium, training, academy })
            for (int tab = 1; tab < page.SubTabs.Count; tab++)
            {
                page.SelectedSubTab = tab;
                var group = Assert.Single(page.Groups);
                var categories = page.Kind switch
                {
                    FacilityPage.Training => Catalogue.TrainingCategories,
                    FacilityPage.Academy => Catalogue.AcademyCategories,
                    _ => Catalogue.Categories,
                };
                Assert.Equal(categories[tab - 1].Name, group.Name);
                Assert.Same(group.Rows[0], page.Selected);
                Assert.True(page.Selected!.IsSelected);
                Assert.Equal(group.Rows[0].Key, page.SelectedKey);
            }
    }

    // ---------------------------------------------------------------- the rows and the panel, level by level

    /// <summary>Every facility of a page at every level, alone (what it needs is missing) and with everything else at the top.</summary>
    [Theory(DisplayName = "Facilities page: every facility at every level shows its level, what it has and what the next level takes")]
    [InlineData(FacilityPage.Stadium, false)]
    [InlineData(FacilityPage.Stadium, true)]
    [InlineData(FacilityPage.Training, false)]
    [InlineData(FacilityPage.Training, true)]
    [InlineData(FacilityPage.Academy, false)]
    [InlineData(FacilityPage.Academy, true)]
    public void Every_level(FacilityPage kind, bool othersAtTop)
    {
        var (w, club) = Rich(trainingGround: !othersAtTop);
        var defs = DefsOf(kind).ToList();
        var page = new FacilitiesViewModel(null!, kind);
        foreach (var def in defs)
        {
            foreach (var other in defs) Have(club, other.Key, othersAtTop ? other.MaxLevel : 0);
            for (int level = 0; level <= def.MaxLevel; level++)
            {
                var mine = Have(club, def.Key, level);
                mine.Built = level % 2 == 1 ? w.Date.AddDays(-10) : null;
                club.Campus.Clear();
                if (othersAtTop) Campus.PlaceAll(w, club);
                page.Refresh(w);
                page.SelectFacility(def.Key);
                var row = page.Selected!;
                Assert.Equal(def.Key, row.Key);
                Assert.Equal(level == 0 ? "None" : $"Level {level} of {def.MaxLevel}", row.LevelText);
                Assert.Equal((double)level / def.MaxLevel, row.LevelShare, 6);
                Assert.Equal(level == 0 ? "" : def.Level(level).Name, row.LevelName);
                Assert.Equal("100%", row.Condition);
                Assert.Equal(def.About, page.About);
                if (level == 0)
                {
                    Assert.Equal("The club doesn't have one yet.", page.Now);
                    Assert.Equal("", page.NowGives);
                }
                else
                {
                    Assert.StartsWith($"Level {level} of {def.MaxLevel}: {def.Level(level).Name}. Condition 100%", page.Now);
                    Assert.Equal(mine.Built is not null, page.Now.Contains("finished", StringComparison.Ordinal));
                    Assert.NotEqual("", page.NowGives);
                }

                var (next, why) = StadiumFacilities.Next(w, club.Id, def.Key);
                Assert.Equal(next is not null, page.HasNext);
                if (level >= def.MaxLevel)
                {
                    Assert.Equal(("Top level", "good"), (row.Status, row.StatusKind));
                    Assert.StartsWith("Already at the top level", page.NoNext);
                    Assert.Equal(("", "", ""), (page.NextTitle, page.NextGives, page.Approval));
                }
                else if (next is null)
                {
                    Assert.Equal(why, page.NoNext);
                    Assert.Equal(why!.Contains("training ground", StringComparison.Ordinal) ? "Needs a training ground" : "Needs others first", row.Status);
                    Assert.Empty(page.NextFacts);
                }
                else
                {
                    Assert.Equal(level == 0 ? "Can be built" : "Can be upgraded", row.Status);
                    Assert.Equal($"Level {level + 1}: {next.Name}", page.NextTitle);
                    Assert.Equal((level == 0 ? "Build: " : "Upgrade: ") + Format.Money(next.Cost), page.BuildLabel);
                    Assert.Equal(Format.Money(next.Cost), page.NextFacts.Single(f => f.Label == "Cost").Value);
                    Assert.Equal(next.Capacity > 0, page.NextFacts.Any(f => f.Label == "Serves"));
                    Assert.Equal(next.Needs.Count > 0, page.NextFacts.Any(f => f.Label == "Needs"));
                    Assert.Equal(level > 0, page.NextFacts.Single(f => f.Label == "Upkeep a year").Value.Contains("(now", StringComparison.Ordinal));
                    Assert.NotEqual("", page.NextGives);
                    Assert.Equal("good", next.Cost <= Stadium.Authority(w.Tier(club.Id)) ? page.ApprovalKind : "good");
                }
                if (page.ShowCampus && Campus.Needs.ContainsKey(def.Key))
                {
                    if (Campus.PlacementOf(club, def.Key) is { } at) Assert.StartsWith($"Stands on plot {at.Plot}", page.PlotText);
                    else if (next is not null) Assert.Equal(page.PlotChoices.Count > 0, page.ChoosesPlot);
                    else Assert.StartsWith("It will go on a free", page.PlotText);
                }
            }
        }
    }

    [Fact(DisplayName = "Facilities page: the pitches say what they have at each level and what the next level adds")]
    public void Pitches_at_every_level()
    {
        foreach (var (key, kind) in new[] { ("training-pitches", FacilityPage.Training), ("academy-pitches", FacilityPage.Academy) })
        {
            var (w, club) = Rich();
            var art = ArtCatalogue.Current.PitchesOf(key)!;
            var def = Catalogue.Current.Facility(key);
            var page = new FacilitiesViewModel(null!, kind);
            for (int level = 0; level <= def.MaxLevel; level++)
            {
                Have(club, key, level);
                club.Campus.Clear();
                Campus.PlaceAll(w, club);
                page.Refresh(w);
                page.SelectFacility(key);
                Assert.Contains("pitch plots at the training ground are in use", page.PlotText);
                Assert.NotNull(page.SelectedPlot);
                Assert.Equal(art.PitchesAt(level) == 0 && !art.SchoolAt(level), page.LookText.StartsWith("No pitches of its own yet.", StringComparison.Ordinal));
                if (level < 10 && art.PitchesAt(level + 1) > art.PitchesAt(level)) Assert.Contains($"Level {level + 1} adds", page.LookText);
                if (art.HallAt(level)) Assert.Contains("a full-size indoor hall", page.LookText);
            }
        }
    }

    // ---------------------------------------------------------------- statuses

    [Fact(DisplayName = "Facilities page: a facility shows work planned, being built or being refurbished, and is worn out below 40%")]
    public void Statuses()
    {
        var (w, club) = Rich();
        var keys = club.Facilities.Where(f => f.Level > 0 && f.Level < Catalogue.Current.Find(f.Key)?.MaxLevel && Catalogue.Categories.Any(c => c.Key == Catalogue.Current.Find(f.Key)!.Category))
            .Select(f => f.Key).Take(4).ToList();
        Assert.Equal(4, keys.Count);
        var planned = Work(w, club, keys[0], ProjectStatus.Scheduled);
        var building = Work(w, club, keys[1], ProjectStatus.InProgress);
        Assert.True(FacilityMaintenance.Refurbish(w, club.Id, keys[2]) is { Ok: false });   // as new: nothing to refurbish yet
        club.Facilities.First(f => f.Key == keys[2]).Condition = 0.3;
        Assert.True(FacilityMaintenance.Refurbish(w, club.Id, keys[2]).Ok);
        var refurbishing = StadiumFacilities.Building(w, club.Id, keys[2])!;
        club.Facilities.First(f => f.Key == keys[3]).Condition = 0.2;

        var page = Page(w);
        Assert.Equal(($"Planned, starts {Format.ShortDate(planned.Start)}", "info"), (Row(page, keys[0]).Status, Row(page, keys[0]).StatusKind));
        Assert.Equal(($"Building, ready {Format.ShortDate(building.End)}", "info"), (Row(page, keys[1]).Status, Row(page, keys[1]).StatusKind));
        Assert.Equal(($"Refurbishing, ready {Format.ShortDate(refurbishing.End)}", "info"), (Row(page, keys[2]).Status, Row(page, keys[2]).StatusKind));
        Assert.Equal(("Worn out", "bad"), (Row(page, keys[3]).Status, Row(page, keys[3]).StatusKind));
        Assert.Equal("2", page.Tiles.Single(t => t.Caption == "Being built").Value);
        Assert.StartsWith("Next ready", page.Tiles.Single(t => t.Caption == "Being built").Note);
        Assert.Contains("worn out and giving less", page.Wearing);

        // work planned or under way: nothing more can be ordered, and there is nothing to repair
        page.SelectFacility(keys[0]);
        Assert.StartsWith($"Level {planned.FacilityLevel} is planned", page.NoNext);
        Assert.False(page.ShowCare);
        page.SelectFacility(keys[1]);
        Assert.Contains("is being built", page.NoNext);
        page.SelectFacility(keys[2]);
        Assert.StartsWith("Being refurbished", page.NoNext);
        Assert.False(page.CanRepair || page.CanRefurbish);

        // worn out: only refurbishing will do
        page.SelectFacility(keys[3]);
        Assert.False(page.CanRepair);
        Assert.True(page.CanRefurbish);
        Assert.StartsWith("Refurbish: ", page.RefurbishLabel);
        Assert.Equal("bad", page.CareKind);
        Assert.StartsWith("Worn out at 20%", page.CareNote);
        Assert.True(page.ShowCare);
    }

    [Fact(DisplayName = "Facilities page: a facility in fair repair can be repaired, and one as new needs nothing")]
    public void Care_states()
    {
        var (w, club) = Rich();
        var key = club.Facilities.First(f => f.Level > 0 && Catalogue.Categories.Any(c => c.Key == Catalogue.Current.Find(f.Key)?.Category)).Key;
        var page = Page(w);

        page.SelectFacility(key);
        Assert.False(page.CanRepair || page.CanRefurbish);
        Assert.Equal("", page.CareNote);
        Assert.False(page.ShowCare);

        club.Facilities.First(f => f.Key == key).Condition = 0.8;
        page.Refresh(w);
        Assert.True(page.CanRepair);
        Assert.False(page.CanRefurbish);
        Assert.StartsWith("In fair repair at 80%", page.CareNote);
        Assert.Equal("neutral", page.CareKind);
        Assert.StartsWith("Average condition", page.Wearing);
        Assert.DoesNotContain("due a repair", page.Wearing, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Facilities page: a club with no facilities has nothing to look after")]
    public void Nothing_to_look_after()
    {
        var (w, club) = Rich();
        foreach (var f in club.Facilities) f.Level = 0;
        var page = Page(w);
        Assert.Equal("The ground has no facilities to look after yet.", page.Wearing);
        Assert.Empty(page.Pins);
        Assert.Equal("None", page.Tiles.Single(t => t.Caption == "Being built").Value);
        Assert.Equal("", page.Later);
        Assert.Empty(page.Effects);
    }

    // ---------------------------------------------------------------- approval

    [Fact(DisplayName = "Facilities page: the next level is within authority, needs the board, is refused, or can't be paid for")]
    public void Approval()
    {
        var (w, club) = Rich();
        long authority = Stadium.Authority(w.Tier(club.Id));
        // the top levels cost the most: one short of the top everywhere
        foreach (var def in Catalogue.Current.Facilities) Have(club, def.Key, def.MaxLevel - 1);
        var page = Page(w);
        var priced = Rows(page).Where(r => StadiumFacilities.Next(w, club.Id, r.Key).Next is not null)
            .OrderBy(r => StadiumFacilities.Next(w, club.Id, r.Key).Next!.Cost).ToList();
        var cheap = priced[0];
        var dear = priced[^1];
        Assert.True(StadiumFacilities.Next(w, club.Id, cheap.Key).Next!.Cost <= authority);
        Assert.True(StadiumFacilities.Next(w, club.Id, dear.Key).Next!.Cost > authority);
        long dearCost = StadiumFacilities.Next(w, club.Id, dear.Key).Next!.Cost;

        page.SelectFacility(cheap.Key);
        Assert.Equal("good", page.ApprovalKind);
        Assert.StartsWith("Within your authority", page.Approval);

        page.SelectFacility(dear.Key);
        Assert.Equal("warn", page.ApprovalKind);
        Assert.Contains("The board approves", page.Approval);

        club.Board.Confidence = 10;
        page.Refresh(w);
        page.SelectFacility(dear.Key);
        Assert.Equal("bad", page.ApprovalKind);
        Assert.Contains("The board rejects it", page.Approval);

        club.Balance = dearCost - 1;
        page.Refresh(w);
        page.SelectFacility(dear.Key);
        Assert.Equal("bad", page.ApprovalKind);
        Assert.StartsWith($"The club has {Format.Money(club.Balance)}, not enough", page.Approval);
    }

    // ---------------------------------------------------------------- the stadium page

    [Fact(DisplayName = "Facilities page: the stadium page pins what it has, draws the ground once and picks from a pin")]
    public void Stadium_pins()
    {
        var (w, club) = Rich();
        var page = Page(w);
        Assert.Equal(club.Facilities.Count(f => f.Level > 0 && Catalogue.Categories.Any(c => c.Key == Catalogue.Current.Find(f.Key)?.Category)), page.Pins.Count);
        Assert.Equal(["Facilities", "Upkeep a year", "Worth a season", "Being built"], page.Tiles.Select(t => t.Caption));
        Assert.NotEmpty(page.Effects);
        var drawing = page.Drawing;
        page.SelectedSubTab = 2;
        Assert.Same(drawing, page.Drawing);
        page.SelectedSubTab = 0;
        var pin = page.Pins[^1];
        pin.Pick();
        Assert.Equal(pin.Key, page.Selected!.Key);
        Assert.Equal(pin.Key, page.SelectedKey);

        // something on the ground changes: drawn again
        club.Facilities.First(f => f.Key == pin.Key).Level -= 1;
        page.Refresh(w);
        Assert.NotSame(drawing, page.Drawing);
        Assert.Equal(pin.Key, page.Selected!.Key);
    }

    [Fact(DisplayName = "Facilities page: effects of facilities that wait for later updates are listed apart")]
    public void Later_effects()
    {
        var (w, club) = Rich();
        foreach (var def in Catalogue.Current.Facilities) Have(club, def.Key, def.MaxLevel);
        var page = Page(w);
        var sums = FacilityEffects.All(club);
        bool anyLater = Catalogue.Channels.Any(c => sums.TryGetValue(c.Key, out double v) && Math.Abs(v) > 1e-9 && !FacilityEffects.Live.Contains(c.Key));
        Assert.Equal(anyLater, page.Later.StartsWith("Also built up for later updates", StringComparison.Ordinal));
        Assert.All(page.Effects, e => Assert.NotEqual("", e.Value));
        Assert.All(Rows(page), r => Assert.Equal("Top level", r.Status));
    }

    // ---------------------------------------------------------------- the training centre

    [Fact(DisplayName = "Facilities page: the training centre warns of a department with nobody in charge, then of a crowded ground")]
    public void Training_notes()
    {
        var (w, club) = Rich();
        var coach = club.StaffByRole[(int)StaffRole.FirstTeamCoach];
        var physio = club.StaffByRole[(int)StaffRole.HeadPhysio];
        club.StaffByRole[(int)StaffRole.FirstTeamCoach] = null;
        club.StaffByRole[(int)StaffRole.HeadPhysio] = null;
        var page = Page(w, FacilityPage.Training);
        Assert.Equal("warn", page.NoteKind);
        Assert.StartsWith("Nobody is in charge as first-team coach or head physio", page.Note);

        club.StaffByRole[(int)StaffRole.FirstTeamCoach] = coach ?? w.Clubs.Select(c => c.StaffIn(StaffRole.FirstTeamCoach)).First(p => p is not null);
        club.StaffByRole[(int)StaffRole.HeadPhysio] = physio ?? w.Clubs.Select(c => c.StaffIn(StaffRole.HeadPhysio)).First(p => p is not null);
        Have(club, TrainingCentre.Pitches, 0);
        page.Refresh(w);
        Assert.Equal("warn", page.NoteKind);
        Assert.StartsWith($"The squad has {TrainingCentre.Players(w, club.Id)} players", page.Note);
        Assert.StartsWith("Crowded", page.Tiles.Single(t => t.Caption == "Players training").Note);

        Have(club, TrainingCentre.Pitches, Catalogue.Current.Facility(TrainingCentre.Pitches).MaxLevel);
        page.Refresh(w);
        Assert.Equal("neutral", page.NoteKind);
        Assert.StartsWith("Each effect only shifts the odds", page.Note);
        Assert.Equal("Room for the whole squad", page.Tiles.Single(t => t.Caption == "Players training").Note);
    }

    // ---------------------------------------------------------------- the training ground card

    [Fact(DisplayName = "Facilities page: the training ground card shows one owned, opened, planned, being built, unaffordable or for the board")]
    public void Training_ground_card()
    {
        var (w, club) = Rich();
        var page = Page(w, FacilityPage.Training);
        Assert.StartsWith("The club has its own training ground.", page.SiteText);
        Assert.Equal("good", page.SiteKind);
        Assert.False(page.CanBuildSite);

        club.TrainingGround = new DateOnly(2026, 9, 1);
        page.Refresh(w);
        Assert.StartsWith($"The club's own training ground opened on {Format.ShortDate(club.TrainingGround.Value)}", page.SiteText);

        // without one, it can be bought; the board decides above the manager's authority
        club.TrainingGround = null;
        long cost = TrainingGround.Cost(w.Tier(club.Id));
        page.Refresh(w);
        Assert.StartsWith("The club trains at the stadium", page.SiteText);
        Assert.StartsWith("Without a training ground of its own", page.CampusCaption);
        Assert.Equal("The training ground, beside the stadium", page.CampusTitle);
        Assert.True(page.CanBuildSite);
        Assert.Equal($"Buy a training ground: {Format.Money(cost)}", page.SiteLabel);
        bool aboveAuthority = cost > Stadium.Authority(w.Tier(club.Id));
        Assert.Equal(aboveAuthority, page.SiteText.Contains("the board decides", StringComparison.Ordinal));
        if (aboveAuthority)
        {
            Assert.Equal("neutral", page.SiteKind);
            club.Board.Confidence = 10;
            page.Refresh(w);
            Assert.Equal("bad", page.SiteKind);
            Assert.True(page.CanBuildSite);
            club.Board.Confidence = 80;
        }

        club.Balance = cost - 1;
        page.Refresh(w);
        Assert.Equal("warn", page.SiteKind);
        Assert.False(page.CanBuildSite);
        Assert.Contains("the club has", page.SiteText);

        club.Balance = 500_000_000;
        Assert.True(TrainingGround.Build(w, club.Id, terms: new ProjectTerms(StartOn: w.Date.AddMonths(2))).Ok);
        page.Refresh(w);
        Assert.Equal("info", page.SiteKind);
        Assert.StartsWith("The club's own training ground is planned", page.SiteText);

        TrainingGround.Building(w, club.Id)!.Status = ProjectStatus.InProgress;
        page.Refresh(w);
        Assert.StartsWith("The club's own training ground is being built", page.SiteText);
        Assert.False(page.CanBuildSite);
    }

    // ---------------------------------------------------------------- the youth academy

    [Fact(DisplayName = "Facilities page: the academy with nothing meets only the lowest standard, and without a head of youth says so")]
    public void Academy_lowest_grade_no_head()
    {
        var (w, club) = AcademyCampusTests.Bare(trainingGround: true);
        club.StaffByRole[(int)StaffRole.HeadOfYouth] = null;
        var page = Page(w, FacilityPage.Academy);
        var lowest = Catalogue.Current.AcademyGrades[^1];
        var above = Catalogue.Current.AcademyGrades[^2];
        Assert.Equal(lowest.Name, page.Tiles.Single(t => t.Caption == "Standard").Value);
        Assert.StartsWith($"{lowest.Name}: {lowest.About}", page.RoadmapNow);
        Assert.Contains(lowest.Prospects == 1 ? "one prospect" : $"{lowest.Prospects} prospects", page.RoadmapNow);
        Assert.Equal($"Next: {above.Name}", page.RoadmapNextTitle);
        Assert.StartsWith(above.About, page.RoadmapBenefits);
        Assert.Equal("warn", page.NoteKind);
        Assert.StartsWith("Nobody is in charge as head of youth development", page.Note);
        Assert.Equal(Catalogue.Current.AcademyGrades.Any(g => g.NeedsHead), page.Note.Contains("the top standards need one", StringComparison.Ordinal));
        Assert.NotEqual("good", page.RoadmapKind);
        Assert.Contains("short", page.RoadmapTotal);
    }

    [Fact(DisplayName = "Facilities page: the roadmap to a grade that needs a head of youth lists the post, and the Staff page opens from it")]
    public async Task Academy_needs_head()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var w = shell.World;
        var club = w.Club(w.Career!.Club!.Value);
        club.TrainingGround = TrainingGround.Founded;
        var top = Catalogue.Current.AcademyGrades.First(g => g.NeedsHead);
        foreach (var g in Catalogue.Current.AcademyGrades.Where(g => g.Grade >= top.Grade).Reverse())
            foreach (var n in g.Needs) Have(club, n.Key, Math.Max(StadiumFacilities.LevelOf(club, n.Key), n.Level));
        club.StaffByRole[(int)StaffRole.HeadOfYouth] = null;
        club.Campus.Clear();
        Campus.PlaceAll(w, club);
        var page = shell.Academy;
        shell.NavigateTo("Youth academy");
        page.Refresh(w);
        var head = page.Roadmap.Single(r => r.Key == "");
        Assert.False(head.Met);
        Assert.Equal(("warn", "Missing"), (head.Kind, head.Status));
        Assert.Equal("Hire one on the Staff page.", head.Detail);
        Assert.Contains("It also needs a head of youth development.", page.RoadmapTotal);
        head.Pick!.Execute(null);
        Assert.Equal("Staff", shell.SelectedPage?.Title);

        // with the head in post, everything is in place
        club.StaffByRole[(int)StaffRole.HeadOfYouth] = w.Clubs.Select(c => c.StaffIn(StaffRole.HeadOfYouth)).First(p => p is not null);
        page.Refresh(w);
        Assert.Equal(top.Grade, Academy.Grade(w, club.Id)!.Grade);
        Assert.StartsWith($"{top.Name}:", page.RoadmapNow);
        Assert.DoesNotContain(page.Roadmap, r => r.Key == "" && !r.Met);
    }

    [Fact(DisplayName = "Facilities page: the academy at the top standard has no higher grade")]
    public void Academy_top_grade()
    {
        var (w, club) = AcademyCampusTests.Bare(trainingGround: true);
        foreach (var g in Catalogue.Current.AcademyGrades.Reverse()) AcademyCampusTests.Meet(w, club, g.Grade);
        var page = Page(w, FacilityPage.Academy);
        Assert.Equal(1, Academy.Grade(w, club.Id)!.Grade);
        Assert.Equal("No higher grade", page.RoadmapNextTitle);
        Assert.Equal("The academy meets the top standard.", page.RoadmapBenefits);
        Assert.Equal(("", "good"), (page.RoadmapTotal, page.RoadmapKind));
        Assert.Empty(page.Roadmap);
        Assert.StartsWith("The academy meets the top standard.", page.Note);
        Assert.Contains("as complete as they get", page.CampusStage);
    }

    [Fact(DisplayName = "Facilities page: the roadmap counts one upgrade, work under way, levels blocked, and a grade within reach")]
    public void Academy_roadmap_states()
    {
        // one upgrade short, then that level under way: nothing more to pay for it
        var (w, club) = AcademyCampusTests.Bare(trainingGround: true);
        AcademyCampusTests.Meet(w, club, 3);
        AcademyCampusTests.Meet(w, club, 2);
        club.Facilities.First(f => f.Key == "academy-coaching").Level -= 1;
        var page = Page(w, FacilityPage.Academy);
        Assert.Contains("One upgrade short", page.RoadmapTotal);
        Assert.Equal("info", page.RoadmapKind);
        Assert.StartsWith("For Category 2: ", page.Note);
        Assert.Contains("more, ready by", page.Roadmap.Single(r => r.Key == "academy-coaching").Detail);

        Assert.True(StadiumFacilities.Upgrade(w, club.Id, "academy-coaching").Ok);
        page.Refresh(w);
        var coaching = page.Roadmap.Single(r => r.Key == "academy-coaching");
        Assert.Contains("being built", coaching.Detail);
        Assert.DoesNotContain("more,", coaching.Detail);

        // everything in place
        AcademyCampusTests.Meet(w, club, 2);
        var cat3 = Catalogue.Current.AcademyGrades.Single(g => g.Grade == 3);
        foreach (var p in w.Projects.Where(p => p.Club == club.Id)) p.Status = ProjectStatus.Complete;
        page.Refresh(w);
        Assert.Equal(2, Academy.Grade(w, club.Id)!.Grade);
        Assert.NotNull(cat3);

        // without a training ground the next grade's pitches are blocked
        var (w2, club2) = AcademyCampusTests.Bare(trainingGround: false);
        AcademyCampusTests.Meet(w2, club2, 3);
        var page2 = Page(w2, FacilityPage.Academy);
        Assert.Equal("warn", page2.RoadmapKind);
        Assert.Contains("Some of it can't be started yet", page2.RoadmapTotal);
        Assert.Contains(page2.Roadmap, r => r.Detail.Contains("training ground", StringComparison.Ordinal));
        Assert.StartsWith("Without a training ground of its own", page2.CampusCaption);

        // an empty academy with a head of youth: what the next grade lacks, then that grade once it is there
        var (w3, club3) = AcademyCampusTests.Bare(trainingGround: true);
        var lowest = Catalogue.Current.AcademyGrades[^1];
        var above = Catalogue.Current.AcademyGrades[^2];
        Assert.Equal(lowest.Grade, Academy.Grade(w3, club3.Id)!.Grade);
        var page3 = Page(w3, FacilityPage.Academy);
        Assert.Equal("neutral", page3.NoteKind);
        Assert.StartsWith($"For {above.Name}: ", page3.Note);
        Assert.Contains("(now 0)", page3.Note);
        AcademyCampusTests.Meet(w3, club3, above.Grade);
        page3.Refresh(w3);
        Assert.Equal(above.Grade, Academy.Grade(w3, club3.Id)!.Grade);
        Assert.StartsWith($"{above.Name}:", page3.RoadmapNow);
    }

    [Fact(DisplayName = "Facilities page: the academy's stage says what the next one adds at each grade")]
    public void Academy_stages()
    {
        var (w, club) = AcademyCampusTests.Bare(trainingGround: true);
        var page = Page(w, FacilityPage.Academy);
        var seen = new HashSet<string> { page.CampusStage };
        Assert.StartsWith("Stage 1 of 5", page.CampusStage);
        Assert.Contains("Next,", page.CampusStage);
        foreach (var g in Catalogue.Current.AcademyGrades.Reverse())
        {
            AcademyCampusTests.Meet(w, club, g.Grade);
            page.Refresh(w);
            seen.Add(page.CampusStage);
        }
        Assert.True(seen.Count >= 2);
        Assert.Contains(seen, s => s.Contains("as complete as they get", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------- the campus

    [Fact(DisplayName = "Facilities page: clicking the campus opens a building, a pitch, a free plot or anything else")]
    public void Campus_clicks()
    {
        var (w, club) = Rich(trainingGround: false);
        Have(club, "sports-science", 0);
        Have(club, "gym", Math.Max(2, StadiumFacilities.LevelOf(club, "gym")));
        club.Campus.Clear();
        Campus.PlaceAll(w, club);
        var page = Page(w, FacilityPage.Training);
        var scene = page.CampusDrawing!;

        // the gym's plot, from a pill that doesn't show it: the page goes back to all
        page.SelectedSubTab = Catalogue.TrainingCategories.Select(c => c.Key).ToList().IndexOf(Catalogue.Current.Facility("gym").Category) == 0 ? 2 : 1;
        string gymPlot = Campus.PlacementOf(club, "gym")!.Plot;
        page.PickPlot(gymPlot);
        Assert.Equal("gym", page.Selected!.Key);
        Assert.Equal(gymPlot, page.SelectedPlot);

        // a building of the academy's on the shared site opens nothing here, and only says what it is
        var other = scene.Pieces.FirstOrDefault(p => p.Facility is { } f && !p.Ours);
        if (other is not null)
        {
            page.PickPlot(other.Id);
            Assert.Equal(other.Tip, page.PlotText);
            Assert.Equal(other.Id, page.SelectedPlot);
        }

        // a free plot with a building chosen that has a plot already: it says what would fit there
        var free = scene.Pieces.First(p => p.Kind == PlotKind.Building && p.Facility is null);
        page.PickPlot(free.Id);
        Assert.StartsWith($"Plot {free.Id} is free: a {free.Plot.Size.ToString().ToLowerInvariant()} plot. ", page.PlotText);
        Assert.Contains(Catalogue.Current.Facility("sports-science").Name.ToLowerInvariant(), page.PlotText);

        // when every building that would fit has a plot, it says so
        Have(club, "sports-science", 1);
        foreach (var k in Campus.Needs.Keys) if (StadiumFacilities.LevelOf(club, k) == 0) Have(club, k, 1);
        club.Campus.Clear();
        Campus.PlaceAll(w, club);
        page.Refresh(w);
        var still = page.CampusDrawing!.Pieces.FirstOrDefault(p => p.Kind == PlotKind.Building && p.Facility is null);
        if (still is not null)
        {
            page.PickPlot(still.Id);
            Assert.Contains("Every building that would fit it already has a plot.", page.PlotText);
        }

        // something that is neither a building nor a free plot shows its tip
        var path = page.CampusDrawing!.Pieces.FirstOrDefault(p => p.Kind != PlotKind.Building && p.Facility is null);
        if (path is not null)
        {
            page.PickPlot(path.Id);
            Assert.Equal(path.Tip, page.PlotText);
        }

        // a plot that isn't on the picture does nothing
        string before = page.PlotText;
        page.PickPlot("no-such-plot");
        Assert.Equal(before, page.PlotText);
    }

    [Fact(DisplayName = "Facilities page: a new building with no free plot big enough says so, and can't be previewed")]
    public void No_free_plot()
    {
        var (w, club) = Rich(trainingGround: false);
        foreach (var k in Campus.Needs.Keys) Have(club, k, 0);
        club.Campus.Clear();
        var page = Page(w, FacilityPage.Training);
        var key = Campus.Needs.Keys.First(k => Campus.KindOf(k) == CampusKind.Senior && StadiumFacilities.Next(w, club.Id, k).Next is not null);
        page.SelectFacility(key);
        Assert.True(page.ChoosesPlot);
        Assert.Equal(page.PlotChoices[0], page.ChosenPlot);
        Assert.EndsWith("(closest fit)", page.PlotChoices[0].Label);
        Assert.Equal(page.PlotChoices[0].Label, page.PlotChoices[0].ToString());
        Assert.True(page.CampusDrawing!.Piece(page.ChosenPlot!.Id)!.Preview);

        // choosing a plot in the list moves the ghost
        var last = page.PlotChoices[^1];
        page.ChosenPlot = last;
        Assert.Equal(last.Id, page.SelectedPlot);
        Assert.True(page.CampusDrawing!.Piece(last.Id)!.Preview);
        page.ChosenPlot = null;

        // fill every building plot of the small site: nowhere left for it
        foreach (var plot in Campus.Small.Plots.Where(p => p.Kind == PlotKind.Building && Campus.FacilityOn(club, p.Id) is null))
            club.Campus.Add(new CampusPlacement { Site = CampusSite.Stadium, Plot = plot.Id, Facility = "boarding" });
        page.Refresh(w);
        page.SelectFacility(key);
        Assert.False(page.ChoosesPlot);
        Assert.Null(page.ChosenPlot);
        Assert.StartsWith("There is no free plot big enough for it on the site beside the stadium", page.PlotText);
    }

    // ---------------------------------------------------------------- the buttons

    [Fact(DisplayName = "Facilities page: the buttons build on the plot chosen, repair, refurbish, buy a training ground and set the care")]
    public async Task Buttons()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var w = shell.World;
        var club = w.Club(w.Career!.Club!.Value);
        club.Balance = 500_000_000;
        club.Board.Confidence = 80;
        club.TrainingGround = null;
        foreach (var f in club.Facilities) f.Condition = 1;

        // the training ground, planned for next month and paid in stages
        var page = shell.Training;
        shell.NavigateTo("Training centre");
        page.Refresh(w);
        Assert.Same(shell.ProjectTerms, page.Terms);
        page.Terms.Refresh(w.Date);
        page.Terms.Start = page.Terms.Starts[ProjectTermsChoice.NextMonth];
        page.Terms.Payment = page.Terms.Payments[1];
        Assert.True(page.CanBuildSite);
        await page.BuildSiteCommand.ExecuteAsync(null);
        Assert.Equal("good", page.FeedbackKind);
        var ground = TrainingGround.Building(w, club.Id)!;
        Assert.Equal((ProjectStatus.Scheduled, true), (ground.Status, ground.Staged));
        Assert.StartsWith("The club's own training ground is planned", page.SiteText);
        page.Terms.Start = page.Terms.Starts[ProjectTermsChoice.Now];
        page.Terms.Payment = page.Terms.Payments[0];

        // a new building on the last plot offered
        Have(club, "sports-science", 0);
        club.Campus.Clear();
        Campus.PlaceAll(w, club);
        page.Refresh(w);
        page.SelectFacility("sports-science");
        Assert.True(page.HasNext);
        string plot = page.PlotChoices[^1].Id;
        page.ChosenPlot = page.PlotChoices[^1];
        await page.BuildCommand.ExecuteAsync(null);
        Assert.Equal("good", page.FeedbackKind);
        Assert.Equal(plot, Campus.PlacementOf(club, "sports-science")!.Plot);
        Assert.Contains("is being built", page.NoNext);
        Assert.Contains("Work: clearing the site, 0% of the way.", page.LookText);

        // repair and refurbish on the stadium page
        var stadium = shell.Facilities;
        shell.NavigateTo("Facilities");
        var keys = club.Facilities.Where(f => f.Level > 0 && Catalogue.Categories.Any(c => c.Key == Catalogue.Current.Find(f.Key)?.Category)).Select(f => f.Key).Take(2).ToList();
        club.Facilities.First(f => f.Key == keys[0]).Condition = 0.6;
        club.Facilities.First(f => f.Key == keys[1]).Condition = 0.3;
        stadium.Refresh(w);
        stadium.SelectFacility(keys[0]);
        await stadium.RepairCommand.ExecuteAsync(null);
        Assert.Equal("good", stadium.FeedbackKind);
        Assert.Equal(1.0, club.Facilities.First(f => f.Key == keys[0]).Condition);
        stadium.SelectFacility(keys[1]);
        await stadium.RefurbishCommand.ExecuteAsync(null);
        Assert.Equal("good", stadium.FeedbackKind);
        Assert.NotNull(StadiumFacilities.Building(w, club.Id, keys[1]));
        Assert.StartsWith("Refurbishing", Row(stadium, keys[1]).Status);

        // the next level of a facility, proposed only
        var upgrade = Rows(stadium).First(r => StadiumFacilities.Next(w, club.Id, r.Key).Next is not null).Key;
        stadium.SelectFacility(upgrade);
        stadium.Terms.Propose = true;
        await stadium.BuildCommand.ExecuteAsync(null);
        stadium.Terms.Propose = false;
        Assert.Contains(w.Projects, p => p.Facility == upgrade && p.Status == ProjectStatus.Proposed);

        // the care of the facilities
        stadium.CareLevel = stadium.CareLevels.Single(c => c.Value == (int)MaintenanceLevel.Minimal);
        Assert.Equal(stadium.CareLevel!.Hint, stadium.CareHint);
        stadium.Delegated = false;
        await stadium.ApplyCareCommand.ExecuteAsync(null);
        Assert.Equal((MaintenanceLevel.Minimal, false), (club.Maintenance, club.MaintenanceDelegated));
    }
}
