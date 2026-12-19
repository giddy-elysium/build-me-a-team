using System.Text.Json.Nodes;
using Clubhouse.App;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Tests;

/// <summary>Grounds 2.0 slice G3b: the campuses' art data (Content/art.json), its checks, and how a building's look follows its level, its work and its wear.</summary>
public sealed class ArtCatalogueTests
{
    static string Shipped()
    {
        using var stream = typeof(ArtCatalogue).Assembly.GetManifestResourceStream("Clubhouse.App.Content.art.json")!;
        return new StreamReader(stream).ReadToEnd();
    }

    static List<string> ProblemsWith(Action<JsonObject> change)
    {
        var json = JsonNode.Parse(Shipped())!.AsObject();
        change(json);
        var e = Assert.Throws<FormatException>(() => ArtCatalogue.Parse(json.ToJsonString()));
        return [e.Message];
    }

    static JsonObject Building(JsonObject json, string facility)
        => json["buildings"]!.AsArray().Select(b => b!.AsObject()).Single(b => (string)b["facility"]! == facility);

    [Fact(DisplayName = "G3b The shipped art passes its checks: every campus facility is drawn, its stages cover every level, and each building fits its plot")]
    public void Shipped_art_is_sound()
    {
        var art = ArtCatalogue.Current;
        Assert.Empty(art.Check(Catalogue.Current));
        var campus = Catalogue.TrainingCategories.Concat(Catalogue.AcademyCategories).Select(c => c.Key).ToHashSet();
        foreach (var def in Catalogue.Current.Facilities.Where(f => campus.Contains(f.Category)))
            Assert.True(art.Building(def.Key) is not null || art.PitchesOf(def.Key) is not null || art.People.Contains(def.Key), def.Key);
        foreach (var b in art.Buildings)
        {
            var def = Catalogue.Current.Facility(b.Facility);
            for (int level = 1; level <= def.MaxLevel; level++) Assert.NotNull(b.StageAt(level));
            Assert.Null(b.StageAt(0));
            // A building at the top level is always something to see.
            Assert.True(b.StageAt(def.MaxLevel)!.Built, b.Facility);
        }
    }

    [Fact(DisplayName = "G3b Art with problems is refused, naming each: a gap in the levels, an unknown body or detail, a building too big for its plot, nine pitches, an all-weather pitch at the wrong level")]
    public void Broken_art_is_refused()
    {
        Assert.Contains("starts at level 4", ProblemsWith(j => Building(j, "gym")["stages"]![1]!["from"] = 4)[0]);
        Assert.Contains("unknown body 'castle'", ProblemsWith(j => Building(j, "gym")["stages"]![0]!["body"] = "castle")[0]);
        Assert.Contains("unknown detail 'moat'", ProblemsWith(j => Building(j, "gym")["stages"]![0]!["details"]![0]!["part"] = "moat")[0]);
        Assert.Contains("doesn't fit a medium plot", ProblemsWith(j => Building(j, "gym")["stages"]![4]!["w"] = 40)[0]);
        Assert.Contains("a campus has room for 0 to 8", ProblemsWith(j => j["pitches"]![0]!["count"]![9] = 9)[0]);
        Assert.Contains("the catalogue's level 5 is", ProblemsWith(j => j["pitches"]![0]!["allWeatherFrom"] = 5)[0]);
        Assert.Contains("has no art", ProblemsWith(j => j["people"] = new JsonArray("youth-scouting"))[0]);
        Assert.Contains("the Projects page says", ProblemsWith(j => j["construction"]![0]!["until"] = 0.3)[0]);
    }

    [Fact(DisplayName = "G3b Building work is drawn in phases that follow the project's progress, and they name the same stage the Projects page does")]
    public void Construction_phases_follow_progress()
    {
        var art = ArtCatalogue.Current;
        Assert.Equal(ArtCatalogue.Phases, art.Construction.Select(c => c.Phase));
        string? last = null;
        int changes = 0;
        for (double t = 0; t <= 1; t += 0.01)
        {
            var phase = art.PhaseAt(t);
            Assert.Equal(ProjectsViewModel.StageOf(t), phase.Name);
            if (phase.Phase != last) { changes++; last = phase.Phase; }
        }
        Assert.Equal(5, changes);
        var gym = BuildingLook.Of(art, "gym", 5, progress: 0.5)!;
        Assert.Equal("frame", gym.Phase);
        Assert.Null(BuildingLook.Of(art, "gym", 5)!.Phase);
    }

    [Fact(DisplayName = "G3b Wear shows: a building is new above 70%, worn below it and worn out below 40%")]
    public void Wear_shows()
    {
        var art = ArtCatalogue.Current;
        Assert.Equal("new", BuildingLook.Of(art, "player-hub", 5, condition: 0.95)!.Condition);
        Assert.Equal("worn", BuildingLook.Of(art, "player-hub", 5, condition: 0.6)!.Condition);
        Assert.Equal("worn-out", BuildingLook.Of(art, "player-hub", 5, condition: 0.3)!.Condition);
        Assert.Null(BuildingLook.Of(art, "training-pitches", 5));
        Assert.Null(BuildingLook.Of(art, "gym", 0));
    }
}
