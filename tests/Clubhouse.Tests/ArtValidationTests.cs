using System.Text.Json.Nodes;
using Clubhouse.App;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Tests;

/// <summary>
/// The campus art data's checks (Content/art.json): each kind of mistake, made in a copy of the shipped data, is refused
/// with a message that names it. Also how the art answers for levels, grades, progress and wear outside the usual range.
/// </summary>
public sealed class ArtValidationTests
{
    static string Shipped()
    {
        using var stream = typeof(ArtCatalogue).Assembly.GetManifestResourceStream("Clubhouse.App.Content.art.json")!;
        return new StreamReader(stream).ReadToEnd();
    }

    static JsonObject Building(JsonObject json, string facility)
        => json["buildings"]!.AsArray().Select(b => b!.AsObject()).Single(b => (string)b["facility"]! == facility);

    static JsonObject Stage(JsonObject json, string facility, int index) => Building(json, facility)["stages"]![index]!.AsObject();

    static JsonObject Pitches(JsonObject json, string facility)
        => json["pitches"]!.AsArray().Select(b => b!.AsObject()).Single(b => (string)b["facility"]! == facility);

    static JsonObject Academy(JsonObject json, int index) => json["academy"]![index]!.AsObject();

    static JsonArray Strings(params string[] items) => [.. items.Select(i => (JsonNode)JsonValue.Create(i))];

    /// <summary>A stadium facility: art for it is refused, as it isn't on a campus.</summary>
    static string StadiumFacility() => Catalogue.Current.Facilities.First(f => Catalogue.Categories.Any(c => c.Key == f.Category)).Key;

    static readonly Dictionary<string, (Action<JsonObject> Change, string Problem)> Broken = new()
    {
        ["version 0"] = (j => j["version"] = 0, "Its version must be 1 or more."),
        ["a facility drawn twice"] = (j => j["people"]!.AsArray().Add("gym"), "The gym facility has art twice."),
        ["art for an unknown facility"] = (j => j["people"]!.AsArray().Add("moat"), "Art for 'moat', which the catalogue doesn't have."),
        ["art for a stadium facility"] = (j => j["people"]!.AsArray().Add(StadiumFacility()), "which isn't on a campus."),
        ["a building for an unknown facility"] = (j => Building(j, "gym")["facility"] = "sauna", "Art for 'sauna', which the catalogue doesn't have."),

        // buildings
        ["an unknown plot size"] = (j => Building(j, "gym")["plot"] = "huge", "gym: unknown plot size 'huge'."),
        ["a stage that ends before it starts"] = (j => Stage(j, "gym", 0)["to"] = 0, "gym, stage 'Makeshift' ends before it starts."),
        ["a stage with no width"] = (j => Stage(j, "gym", 0)["w"] = 0, "gym, stage 'Makeshift' needs a width, depth and height."),
        ["a stage with no depth"] = (j => Stage(j, "gym", 0)["d"] = 0, "needs a width, depth and height."),
        ["a stage with no height"] = (j => Stage(j, "gym", 0)["h"] = 0, "needs a width, depth and height."),
        ["a stage of no buildings"] = (j => Stage(j, "gym", 0)["count"] = 0, "gym, stage 'Makeshift' needs at least one building."),
        ["too many houses for the plot"] = (j => Stage(j, "boarding", 2)["count"] = 3, "boarding, stage 'Boarding house' (31 by 10) doesn't fit a medium plot"),
        ["a building too deep for its track"] = (j => Stage(j, "gym", 2)["details"]!.AsArray().Add(new JsonObject { ["part"] = "track", ["from"] = 5 }), "(22 by 12 and a track or pool) doesn't fit"),
        ["a stage too deep for the plot"] = (j => Stage(j, "gym", 0)["d"] = 15, "(12 by 15) doesn't fit a medium plot (26 by 14)"),
        ["details on an empty plot"] = (j => Stage(j, "boarding", 0)["details"] = new JsonArray(new JsonObject { ["part"] = "sign", ["from"] = 1 }),
            "boarding, stage 'Host families' has nothing built, so it can't have details."),
        ["a detail before its stage"] = (j => Stage(j, "gym", 1)["details"]![0]!["from"] = 2, "gym, stage 'Basic': its glazing starts at level 2, outside the stage."),
        ["a detail after its stage"] = (j => Stage(j, "gym", 1)["details"]![0]!["from"] = 5, "its glazing starts at level 5, outside the stage."),
        ["glazing showing nothing"] = (j => Stage(j, "gym", 0)["details"]![0]!.AsObject().Remove("inside"), "its glazing must show one of gym, medical, science, coaching, classroom."),
        ["glazing showing a cinema"] = (j => Stage(j, "gym", 0)["details"]![0]!["inside"] = "cinema", "its glazing must show one of"),
        ["stages that stop short"] = (j => Building(j, "gym")["stages"]!.AsArray().RemoveAt(4), "gym: the stages cover levels 1 to 8, but it has 10."),
        ["a top stage with nothing built"] = (j => Stage(j, "boarding", 4)["body"] = "none", "boarding: its top stage must be a building."),

        // the academy's stages
        ["four academy stages"] = (j => j["academy"]!.AsArray().RemoveAt(2), "The academy needs five stages; the art has 4."),
        ["no academy stages"] = (j => j["academy"] = new JsonArray(), "The academy needs five stages; the art has 0."),
        ["an academy grade the catalogue lacks"] = (j => Academy(j, 0)["grade"] = 9, "Academy stage 'Borrowed': the catalogue has no grade 9."),
        ["an academy stage with too many pitches"] = (j => Academy(j, 4)["pitches"] = 7, "Academy stage 'Elite' needs 7 pitches; the academy shows 0 to 6."),
        ["an academy stage with pitches below zero"] = (j => Academy(j, 0)["pitches"] = -1, "Academy stage 'Borrowed' needs -1 pitches"),
        ["three small-sided areas"] = (j => Academy(j, 4)["smallSided"] = 3, "Academy stage 'Elite': an academy has room for 0 to 2 small-sided areas."),
        ["small-sided areas below zero"] = (j => Academy(j, 0)["smallSided"] = -1, "Academy stage 'Borrowed': an academy has room for 0 to 2"),
        ["an unknown academy detail"] = (j => Academy(j, 1)["details"]!.AsArray().Add("moat"), "Academy stage 'Grassroots': unknown detail 'moat'."),
        ["an academy stage at a worse grade"] = (j => Academy(j, 3)["grade"] = 4, "Academy stage 'Full-time' must come after 'Part-time': a better grade or more pitches."),
        ["an academy stage adding nothing"] = (j => Academy(j, 1)["pitches"] = 0, "Academy stage 'Grassroots' must come after 'Borrowed'"),
        ["an academy stage with fewer pitches"] = (j => Academy(j, 2)["pitches"] = 0, "Academy stage 'Part-time' must come after 'Grassroots'"),
        ["fewer small-sided areas later"] = (j => Academy(j, 4)["smallSided"] = 1, "Academy stage 'Elite' takes away something 'Full-time' had."),
        ["a detail taken away later"] = (j => Academy(j, 3)["details"] = Strings("sign"), "Academy stage 'Full-time' takes away something 'Part-time' had."),
        ["a first stage with pitches"] = (j => { Academy(j, 0)["pitches"] = 1; Academy(j, 1)["pitches"] = 2; },
            "The first academy stage must be the lowest grade, with no pitches of its own."),
        ["a first stage above the lowest grade"] = (j => { Academy(j, 0)["grade"] = 3; Academy(j, 1)["grade"] = 3; },
            "The first academy stage must be the lowest grade"),
        ["a last stage below the top grade"] = (j => Academy(j, 4)["grade"] = 2, "The last academy stage must be the top grade, with the mini-stadium."),
        ["a last stage without the mini-stadium"] = (j => Academy(j, 4)["details"] = Strings("sign", "fence", "planters", "flags"), "The last academy stage must be the top grade"),
        ["the mini-stadium too early"] = (j => Academy(j, 3)["details"]!.AsArray().Add("mini-stadium"),
            "Only the top academy stage has the mini-stadium."),

        // construction and wear
        ["no construction phases"] = (j => j["construction"] = new JsonArray(), "It has no construction phases."),
        ["construction phases out of order"] = (j => { j["construction"]![1]!["phase"] = "frame"; j["construction"]![2]!["phase"] = "foundations"; },
            "The construction phases must be site, foundations, frame, cladding, finishing, in that order."),
        ["construction phases that end out of order"] = (j => j["construction"]![1]!["until"] = 0.1, "Construction phases must end in order."),
        ["construction that stops short"] = (j => j["construction"]![4]!["until"] = 0.95, "The last construction phase must run to the end of the work."),
        ["wear from zero"] = (j => j["condition"]![0]!["below"] = 0, "Condition look 'worn-out' must start between 0 and 1."),
        ["wear from one"] = (j => j["condition"]![1]!["below"] = 1, "Condition look 'worn' must start between 0 and 1."),
        ["an unknown wear look"] = (j => j["condition"]![0]!["look"] = "rusty", "Unknown condition look 'rusty'."),

        // pitches
        ["an unknown pitch size"] = (j => Pitches(j, "training-pitches")["size"] = "huge", "training-pitches: pitch size must be full or youth."),
        ["pitches for an unknown facility"] = (j => Pitches(j, "training-pitches")["facility"] = "beach", "Art for 'beach', which the catalogue doesn't have."),
        ["too few pitch counts"] = (j => Pitches(j, "training-pitches")["count"]!.AsArray().RemoveAt(9), "training-pitches: pitch counts need one entry for each of its 10 levels."),
        ["too few floodlight counts"] = (j => Pitches(j, "training-pitches")["floodlit"]!.AsArray().RemoveAt(9), "pitch counts need one entry for each of its 10 levels."),
        ["pitches below zero"] = (j => { Pitches(j, "academy-pitches")["count"]![0] = -1; }, "academy-pitches: level 1 shows -1 pitches; a campus has room for 0 to 8."),
        ["fewer pitches at a higher level"] = (j => Pitches(j, "training-pitches")["count"]![2] = 1, "training-pitches: level 3 shows fewer pitches than level 2."),
        ["more floodlit pitches than pitches"] = (j => Pitches(j, "training-pitches")["floodlit"]![0] = 2, "training-pitches: level 1 floodlights more pitches than it has."),
        ["floodlit pitches below zero"] = (j => Pitches(j, "training-pitches")["floodlit"]![0] = -1, "training-pitches: level 1 floodlights more pitches than it has."),
        ["a goalkeepers' area at the wrong level"] = (j => Pitches(j, "training-pitches")["keepersFrom"] = 2, "training-pitches: level 2 adds a goalkeepers' area in the art"),
        ["an indoor pitch above the top level"] = (j => Pitches(j, "training-pitches")["indoorFrom"] = 11, "training-pitches: its an indoor pitch starts above its top level."),
        ["an indoor hall before the indoor pitch"] = (j => Pitches(j, "academy-pitches")["indoorFrom"] = 10, "academy-pitches: the indoor hall comes before the indoor pitch."),
        ["no academy pitches"] = (j => j["pitches"]!.AsArray().RemoveAt(1), "needs 1 pitches; the academy shows 0 to 0."),
    };

    public static TheoryData<string> BrokenCases()
    {
        var data = new TheoryData<string>();
        foreach (var name in Broken.Keys) data.Add(name);
        return data;
    }

    [Theory(DisplayName = "Art: a mistake in the art data is refused, naming it")]
    [MemberData(nameof(BrokenCases))]
    public void Broken_art_is_named(string name)
    {
        var (change, problem) = Broken[name];
        var json = JsonNode.Parse(Shipped())!.AsObject();
        change(json);
        var e = Assert.Throws<FormatException>(() => ArtCatalogue.Parse(json.ToJsonString()));
        Assert.StartsWith("The art data has problems: ", e.Message, StringComparison.Ordinal);
        Assert.Contains(problem, e.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "Art: data that isn't art data at all is refused as not valid or empty")]
    [InlineData("{ \"version\": ", "The art data is not valid")]
    [InlineData("{ \"version\": 1, \"moat\": true }", "The art data is not valid")]
    [InlineData("null", "The art data is empty.")]
    public void Not_art(string json, string problem)
    {
        var e = Assert.Throws<FormatException>(() => ArtCatalogue.Parse(json));
        Assert.StartsWith(problem, e.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Art: the shipped art against a catalogue without academy grades or campus facilities names what doesn't match")]
    public void Against_another_catalogue()
    {
        var cat = Catalogue.Current;
        var bare = new Catalogue { Version = 1, Aliases = cat.Aliases, StandSections = cat.StandSections, Facilities = [] };
        var problems = ArtCatalogue.Current.Check(bare);
        Assert.Contains(problems, p => p.Contains("Art for 'gym', which the catalogue doesn't have.", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("the catalogue has no grade 1", StringComparison.Ordinal));
        Assert.Contains("The first academy stage must be the lowest grade, with no pitches of its own.", problems);
        Assert.Contains("The last academy stage must be the top grade, with the mini-stadium.", problems);
    }

    [Fact(DisplayName = "Art: a building answers nothing for level 0 or above its top, and pitches hold at their top count above it")]
    public void Levels_outside_the_range()
    {
        var art = ArtCatalogue.Current;
        var gym = art.Building("gym")!;
        Assert.Null(gym.StageAt(0));
        Assert.Null(gym.StageAt(-1));
        Assert.Null(gym.StageAt(11));
        Assert.Equal(0, gym.StageIndex(0));
        Assert.Equal(0, gym.StageIndex(11));
        Assert.Empty(gym.DetailsAt(0));
        Assert.Empty(gym.DetailsAt(11));
        Assert.Equal(5, gym.StageIndex(10));
        Assert.Null(art.Building("training-pitches"));
        Assert.Null(art.PitchesOf("gym"));
        Assert.Null(BuildingLook.Of(art, "gym", 0));
        Assert.Null(BuildingLook.Of(art, "academy-coaching", 3));

        var pitches = art.PitchesOf("training-pitches")!;
        Assert.Equal((0, 0), (pitches.PitchesAt(0), pitches.FloodlitAt(-2)));
        Assert.Equal((8, 8), (pitches.PitchesAt(15), pitches.FloodlitAt(15)));
        Assert.False(pitches.SchoolAt(1));
        Assert.False(pitches.KeepersAt(2));
        Assert.True(pitches.KeepersAt(3));
        var youth = art.PitchesOf("academy-pitches")!;
        Assert.False(youth.KeepersAt(10));
        Assert.True(youth.SchoolAt(1));
        Assert.False(youth.SchoolAt(0));
        Assert.False(youth.SchoolAt(2));
        Assert.Equal((false, true), (youth.HallAt(8), youth.HallAt(9)));
        Assert.Equal((false, true), (youth.IndoorAt(7), youth.IndoorAt(8)));
        Assert.Equal((false, true), (youth.AllWeatherAt(5), youth.AllWeatherAt(6)));
    }

    [Fact(DisplayName = "Art: the academy's stage follows its grade and pitches, and the first stage serves an academy that meets none")]
    public void Academy_stages()
    {
        var art = ArtCatalogue.Current;
        Assert.Equal(0, art.AcademyStageAt(4, 0).Index);
        Assert.Equal(0, art.AcademyStageAt(9, 9).Index);
        Assert.Equal("Grassroots", art.AcademyStageAt(4, 1).Stage.Name);
        Assert.Equal("Part-time", art.AcademyStageAt(3, 2).Stage.Name);
        Assert.Equal("Part-time", art.AcademyStageAt(1, 1).Stage.Name);
        var elite = art.AcademyStageAt(1, 6);
        Assert.Equal((4, true, false), (elite.Index, elite.Stage.Has("mini-stadium"), elite.Stage.Has("moat")));
    }

    [Fact(DisplayName = "Art: work past its end shows the last phase, and wear is new at full condition and worn out at none")]
    public void Phases_and_wear_at_the_ends()
    {
        var art = ArtCatalogue.Current;
        Assert.Equal("site", art.PhaseAt(-0.5).Phase);
        Assert.Equal("finishing", art.PhaseAt(1).Phase);
        Assert.Equal("finishing", art.PhaseAt(7).Phase);
        Assert.Equal("new", art.LookFor(1));
        Assert.Equal("new", art.LookFor(0.7));
        Assert.Equal("worn", art.LookFor(0.69));
        Assert.Equal("worn-out", art.LookFor(0));
        var look = BuildingLook.Of(art, "gym", 4, condition: 0.1, progress: 0.5)!;
        Assert.Equal(("new", "frame"), (look.Condition, look.Phase));
        Assert.True(look.Built);
        Assert.True(look.Has("planters"));
        Assert.False(look.Has("solar"));
        Assert.StartsWith("brick ", look.Outline, StringComparison.Ordinal);
        var empty = BuildingLook.Of(art, "boarding", 1)!;
        Assert.False(empty.Built);
        Assert.Null(empty.Phase);
    }
}
