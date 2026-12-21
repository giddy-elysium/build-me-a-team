using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Tests;

/// <summary>
/// The infrastructure catalogue's own checks: each kind of mistake in the data (a stand section, a facility and its
/// levels, a building, a ground rule, an academy grade, an alias) is refused with a message that names it.
/// </summary>
public sealed class CatalogueValidationTests
{
    static readonly StandSectionDef Seated = new("seated", "Seated", 1, 0.3, 1, 2);
    static readonly FacilityLevel Level = new("Basic", 1_000, 10, 100, 1, 10);

    static FacilityDef Fac(string key, string category = "pitch", int levels = 3, params int[] start)
        => new(key, key + " name", category, "What it is.", start.Length == 0 ? [1] : start, [.. Enumerable.Repeat(Level, levels)]);

    static BuildingDef Shop(string key = "shop")
        => new(key, key + " name", "Shop", "What it is.", 2, 2, 50_000, 30, 1_000, Revenue: new BuildingRevenue("retail", "tills", 4, 10_000, 0.3, 2));

    static GroundRule Rule(string key = "seats", string kind = "capacity", int value = 1_000)
        => new(key, 1, "A rule", kind, value, "fine", 30);

    static AcademyGrade Grade(int grade) => new(grade, $"Grade {grade}", "A standard.", 0, 0);

    /// <summary>A small catalogue that passes its checks, for each case to break one thing in.</summary>
    static Catalogue Valid(
        IReadOnlyList<StandSectionDef>? sections = null, IReadOnlyList<FacilityDef>? facilities = null, IReadOnlyList<BuildingDef>? buildings = null,
        IReadOnlyList<GroundRule>? rules = null, IReadOnlyList<AcademyGrade>? grades = null, Dictionary<string, string>? aliases = null, int version = 1)
        => new()
        {
            Version = version,
            Aliases = aliases ?? [],
            StandSections = sections ?? [Seated],
            Facilities = facilities ?? [Fac("pitch-care"), Fac("gym", "training", 3, 1) with { SiteLimit = 2 }],
            Buildings = buildings ?? [Shop()],
            GroundRules = rules ?? [Rule()],
            AcademyGrades = grades ?? [Grade(1), Grade(2)],
        };

    static readonly Dictionary<string, (Func<Catalogue> Make, string Problem)> Broken = new()
    {
        // stand sections
        ["no seated section"] = (() => Valid(sections: [Seated with { Key = "bench" }]), "no 'seated' stand section"),
        ["section without a name"] = (() => Valid(sections: [Seated, Seated with { Key = "x", Name = " " }]), "A stand section has no key or name"),
        ["section price of zero"] = (() => Valid(sections: [Seated with { PriceFactor = 0 }]), "cost, price or upkeep below zero"),
        ["section upkeep below zero"] = (() => Valid(sections: [Seated with { UpkeepPerSeat = -1 }]), "cost, price or upkeep below zero"),
        ["section atmosphere below zero"] = (() => Valid(sections: [Seated with { Atmosphere = -0.1 }]), "atmosphere outside 0 to 1"),
        ["section in an unknown market"] = (() => Valid(sections: [Seated with { Market = "tourists" }]), "market 'tourists'; it must be general or corporate"),

        // facilities
        ["facility listed twice"] = (() => Valid(facilities: [Fac("gym", "training"), Fac("gym", "training")]), "Facility 'gym' is listed 2 times"),
        ["facility sharing a section's key"] = (() => Valid(facilities: [Fac("seated")]), "'seated' is both a stand section and a facility"),
        ["facility without a key"] = (() => Valid(facilities: [Fac("")]), "A facility has no key, name or description"),
        ["facility without a name"] = (() => Valid(facilities: [Fac("gym") with { Name = "" }]), "A facility has no key, name or description"),
        ["facility without a description"] = (() => Valid(facilities: [Fac("gym") with { About = "\t" }]), "A facility has no key, name or description"),
        ["facility in an unknown category"] = (() => Valid(facilities: [Fac("gym", "moon")]), "category 'moon', which isn't a facility category"),
        ["facility with no levels"] = (() => Valid(facilities: [Fac("gym", levels: 0)]), "Facility 'gym' has no levels"),
        ["facility with null levels"] = (() => Valid(facilities: [Fac("gym") with { Levels = null! }]), "Facility 'gym' has no levels"),
        ["facility with no starting levels"] = (() => Valid(facilities: [Fac("gym") with { Start = [] }]), "has no starting levels"),
        ["facility with null starting levels"] = (() => Valid(facilities: [Fac("gym") with { Start = null! }]), "has no starting levels"),
        ["facility starting below zero"] = (() => Valid(facilities: [Fac("gym", "pitch", 3, 1, -1)]), "starts at a level it doesn't have"),
        ["facility starting above its top"] = (() => Valid(facilities: [Fac("gym", "pitch", 3, 1, 4)]), "starts at a level it doesn't have"),
        ["site limit below zero"] = (() => Valid(facilities: [Fac("gym", "training") with { SiteLimit = -1 }]), "room at the stadium for a level it doesn't have"),
        ["site limit above its top"] = (() => Valid(facilities: [Fac("gym", "training") with { SiteLimit = 4 }]), "room at the stadium for a level it doesn't have"),
        ["site limit at the stadium"] = (() => Valid(facilities: [Fac("gym", "media") with { SiteLimit = 2 }]), "is at the stadium, so it can't need a training ground"),
        ["level without a name"] = (() => Valid(facilities: [Fac("gym") with { Levels = [Level, Level with { Name = "" }] }]), "Facility 'gym' level 2 has no name"),
        ["level costing nothing"] = (() => Valid(facilities: [Fac("gym") with { Levels = [Level with { Cost = 0 }] }]), "level 1 needs a cost, a building time and a lifespan above zero"),
        ["level taking no time"] = (() => Valid(facilities: [Fac("gym") with { Levels = [Level with { Days = 0 }] }]), "level 1 needs a cost, a building time and a lifespan above zero"),
        ["level lasting no time"] = (() => Valid(facilities: [Fac("gym") with { Levels = [Level with { Lifespan = 0 }] }]), "level 1 needs a cost, a building time and a lifespan above zero"),
        ["level upkeep below zero"] = (() => Valid(facilities: [Fac("gym") with { Levels = [Level with { Upkeep = -1 }] }]), "has upkeep, staff or capacity below zero"),
        ["level staff below zero"] = (() => Valid(facilities: [Fac("gym") with { Levels = [Level with { Staff = -1 }] }]), "has upkeep, staff or capacity below zero"),
        ["level capacity below zero"] = (() => Valid(facilities: [Fac("gym") with { Levels = [Level with { Capacity = -1 }] }]), "has upkeep, staff or capacity below zero"),
        ["level feeding no channel"] = (() => Valid(facilities: [Fac("gym") with { Levels = [Level with { Effects = [new("luck", 0.1)] }] }]), "feeds 'luck', which isn't a channel"),
        ["level needing an unknown facility"] = (() => Valid(facilities: [Fac("gym") with { Levels = [Level with { Requires = [new("sauna", 1)] }] }]), "needs 'sauna', which isn't a facility"),
        ["level needing level 0"] = (() => Valid(facilities: [Fac("pool"), Fac("gym") with { Levels = [Level with { Requires = [new("pool", 0)] }] }]), "needs 'pool' at level 0, which it doesn't have"),
        ["level needing a level too high"] = (() => Valid(facilities: [Fac("pool"), Fac("gym") with { Levels = [Level with { Requires = [new("pool", 4)] }] }]), "needs 'pool' at level 4, which it doesn't have"),
        ["level needing itself"] = (() => Valid(facilities: [Fac("gym") with { Levels = [Level, Level with { Requires = [new("gym", 1)] }] }]), "Facility 'gym' level 2 needs itself"),
        ["start below a prerequisite"] = (() => Valid(facilities: [Fac("pool", "pitch", 3, 2, 1), Fac("gym", "pitch", 3, 2, 2) with { Levels = [Level, Level with { Requires = [new("pool", 2)] }, Level] }]),
            "In division 2, 'gym' starts at level 2 but 'pool' starts below level 2"),

        // buildings
        ["building listed twice"] = (() => Valid(buildings: [Shop(), Shop()]), "Building 'shop' is listed 2 times"),
        ["building without a key"] = (() => Valid(buildings: [Shop("")]), "A building has no key, name, label or description"),
        ["building without a name"] = (() => Valid(buildings: [Shop() with { Name = "" }]), "A building has no key, name, label or description"),
        ["building without a label"] = (() => Valid(buildings: [Shop() with { Label = "" }]), "A building has no key, name, label or description"),
        ["building without a description"] = (() => Valid(buildings: [Shop() with { About = "" }]), "A building has no key, name, label or description"),
        ["building sharing a facility's key"] = (() => Valid(buildings: [Shop("pitch-care")]), "Building 'pitch-care' has the same key as a stand section or facility"),
        ["building with no width"] = (() => Valid(buildings: [Shop() with { W = 0 }]), "must cover 1 to 6 squares each way"),
        ["building too wide"] = (() => Valid(buildings: [Shop() with { W = 7 }]), "must cover 1 to 6 squares each way"),
        ["building with no depth"] = (() => Valid(buildings: [Shop() with { H = 0 }]), "must cover 1 to 6 squares each way"),
        ["building too deep"] = (() => Valid(buildings: [Shop() with { H = 7 }]), "must cover 1 to 6 squares each way"),
        ["building costing nothing"] = (() => Valid(buildings: [Shop() with { Cost = 0 }]), "needs a cost and a building time above zero"),
        ["building taking no time"] = (() => Valid(buildings: [Shop() with { Days = 0 }]), "needs a cost and a building time above zero"),
        ["building upkeep below zero"] = (() => Valid(buildings: [Shop() with { Upkeep = -1 }]), "needs a cost and a building time above zero"),
        ["building a negative distance away"] = (() => Valid(buildings: [Shop() with { NearGround = -1 }]), "has a distance from the ground below zero"),
        ["building feeding no channel"] = (() => Valid(buildings: [Shop() with { Effects = [new("luck", 1)] }]), "Building 'shop' feeds 'luck', which isn't a channel"),
        ["building in an unknown market"] = (() => Valid(buildings: [Shop() with { Revenue = Shop().Revenue! with { Market = "casino" } }]), "trades in 'casino', which isn't a market"),
        ["building with no capacity"] = (() => Valid(buildings: [Shop() with { Revenue = Shop().Revenue! with { Capacity = 0 } }]), "needs a capacity, a unit and a price above zero"),
        ["building with no price"] = (() => Valid(buildings: [Shop() with { Revenue = Shop().Revenue! with { Price = 0 } }]), "needs a capacity, a unit and a price above zero"),
        ["building with no unit"] = (() => Valid(buildings: [Shop() with { Revenue = Shop().Revenue! with { Unit = " " } }]), "needs a capacity, a unit and a price above zero"),
        ["building operating below zero"] = (() => Valid(buildings: [Shop() with { Revenue = Shop().Revenue! with { Operating = -0.1 } }]), "running costs outside 0 to 1 of takings"),
        ["building operating at all its takings"] = (() => Valid(buildings: [Shop() with { Revenue = Shop().Revenue! with { Operating = 1 } }]), "running costs outside 0 to 1 of takings"),
        ["building staff below zero"] = (() => Valid(buildings: [Shop() with { Revenue = Shop().Revenue! with { Staff = -1 } }]), "running costs outside 0 to 1 of takings, or staff below zero"),
        ["building that does nothing"] = (() => Valid(buildings: [Shop() with { Revenue = null }]), "Building 'shop' neither earns nor gives anything"),
        ["two upgrades of one building"] = (() => Valid(buildings: [Shop(), Shop("big-shop") with { UpgradeOf = "shop" }, Shop("other-shop") with { UpgradeOf = "shop" }]), "'shop' has more than one upgrade"),
        ["an upgrade chain in a circle"] = (() => Valid(buildings: [Shop("a") with { UpgradeOf = "b" }, Shop("b") with { UpgradeOf = "a" }]), "is in an upgrade chain that goes round in a circle"),

        // ground rules
        ["ground rule listed twice"] = (() => Valid(rules: [Rule(), Rule()]), "Ground rule 'seats' is listed 2 times"),
        ["ground rule without a key"] = (() => Valid(rules: [Rule("")]), "A ground rule has no key or name"),
        ["ground rule without a name"] = (() => Valid(rules: [Rule() with { Name = "" }]), "A ground rule has no key or name"),
        ["ground rule for division 0"] = (() => Valid(rules: [Rule() with { Tier = 0 }]), "is for division 0; divisions start at 1"),
        ["ground rule with no grace"] = (() => Valid(rules: [Rule() with { GraceDays = 0 }]), "needs a grace period of a day or more"),
        ["ground rule with an unknown consequence"] = (() => Valid(rules: [Rule() with { Consequence = "relegation" }]), "consequence 'relegation'"),
        ["ground rule entry below zero"] = (() => Valid(rules: [Rule() with { Entry = -1 }]), "asks more for promotion than it does"),
        ["ground rule entry above its minimum"] = (() => Valid(rules: [Rule() with { Entry = 2_000 }]), "asks more for promotion than it does"),
        ["capacity rule for no seats"] = (() => Valid(rules: [Rule(value: 0)]), "needs a capacity above zero"),
        ["floodlight rule for none"] = (() => Valid(rules: [Rule("lights", "floodlights", 0)]), "asks for floodlights at level 0; there are levels 1 and 2"),
        ["floodlight rule above broadcast"] = (() => Valid(rules: [Rule("lights", "floodlights", 3)]), "asks for floodlights at level 3; there are levels 1 and 2"),
        ["facility rule for no facility"] = (() => Valid(rules: [Rule("pitch", "facility", 1)]), "is for facility '', which isn't a facility"),
        ["facility rule for an unknown facility"] = (() => Valid(rules: [Rule("pitch", "facility", 1) with { Facility = "moat" }]), "is for facility 'moat', which isn't a facility"),
        ["facility rule for level 0"] = (() => Valid(rules: [Rule("pitch", "facility", 0) with { Facility = "pitch-care" }]), "asks for level 0, which 'pitch-care' doesn't have"),
        ["facility rule above its top"] = (() => Valid(rules: [Rule("pitch", "facility", 4) with { Facility = "pitch-care" }]), "asks for level 4, which 'pitch-care' doesn't have"),
        ["facility rule above the start"] = (() => Valid(rules: [Rule("pitch", "facility", 2) with { Facility = "pitch-care" }]), "asks for level 2, but grounds in division 1 start at level 1"),
        ["ground rule of an unknown kind"] = (() => Valid(rules: [Rule("bar", "bar")]), "is of kind 'bar'; it must be capacity, floodlights or facility"),

        // academy grades
        ["academy grades with a gap"] = (() => Valid(grades: [Grade(1), Grade(3)]), "must be numbered 1, 2, 3 and so on, once each"),
        ["lowest grade needs a facility"] = (() => Valid(grades: [Grade(1), Grade(2) with { Requires = [new("gym", 1)] }]), "The lowest academy grade (Grade 2) must need nothing"),
        ["lowest grade needs a head"] = (() => Valid(grades: [Grade(1), Grade(2) with { NeedsHead = true }]), "The lowest academy grade (Grade 2) must need nothing"),
        ["grade without a name"] = (() => Valid(grades: [Grade(1) with { Name = "" }, Grade(2)]), "Academy grade 1 has no name or description"),
        ["grade without a description"] = (() => Valid(grades: [Grade(1) with { About = "" }, Grade(2)]), "Academy grade 1 has no name or description"),
        ["grade taking prospects away"] = (() => Valid(grades: [Grade(1) with { Prospects = -1 }, Grade(2)]), "Academy grade 1 takes prospects away"),
        ["grade needing an unknown facility"] = (() => Valid(grades: [Grade(1) with { Requires = [new("dorm", 1)] }, Grade(2)]), "Academy grade 1 needs 'dorm', which isn't a facility"),
        ["grade needing level 0"] = (() => Valid(grades: [Grade(1) with { Requires = [new("gym", 0)] }, Grade(2)]), "Academy grade 1 needs 'gym' at level 0, which it doesn't have"),
        ["grade needing a level too high"] = (() => Valid(grades: [Grade(1) with { Requires = [new("gym", 9)] }, Grade(2)]), "Academy grade 1 needs 'gym' at level 9, which it doesn't have"),

        // aliases
        ["aliases in a circle"] = (() => Valid(aliases: new() { ["a"] = "b", ["b"] = "a" }), "Alias 'a' leads to 'b', which isn't in the catalogue"),
    };

    public static TheoryData<string> BrokenCases()
    {
        var data = new TheoryData<string>();
        foreach (var name in Broken.Keys) data.Add(name);
        return data;
    }

    [Fact(DisplayName = "Catalogue: the small catalogue the cases start from passes its checks")]
    public void Valid_starting_point() => Assert.Empty(Valid().Check());

    [Theory(DisplayName = "Catalogue: a mistake in the data is named among its problems")]
    [MemberData(nameof(BrokenCases))]
    public void Broken_catalogue_is_named(string name)
    {
        var (make, problem) = Broken[name];
        var problems = make().Check();
        Assert.Contains(problems, p => p.Contains(problem, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "Catalogue: corporate seats, levels that need and feed what exists, and an upgrade chain with an end all pass")]
    public void Valid_variations()
    {
        var cat = Valid(
            sections: [Seated, Seated with { Key = "boxes", Name = "Boxes", Market = "corporate" }],
            facilities:
            [
                Fac("pool", "pitch", 3, 2, 1),
                Fac("gym", "training", 3, 2, 1) with { SiteLimit = 3, Levels = [Level with { Effects = [new("training.injury", -0.1)] }, Level with { Requires = [new("pool", 2)] }, Level] },
            ],
            buildings: [Shop(), Shop("megastore") with { UpgradeOf = "shop" }, Shop("garden") with { Revenue = null, Effects = [new("community.engagement", 0.1)], Category = "community" }],
            rules: [Rule(), Rule("lights", "floodlights", 2), Rule("pool", "facility", 1) with { Facility = "pool", Entry = 1 }],
            aliases: new() { ["swimming"] = "pool" });
        Assert.Empty(cat.Check());
        Assert.Equal("megastore", cat.UpgradeTo("shop")!.Key);
        Assert.Null(cat.UpgradeTo("megastore"));
        Assert.Null(cat.FindBuilding("castle"));
        Assert.Equal("pool", cat.Facility("swimming").Key);
        Assert.Null(cat.Find("sauna"));
        Assert.Throws<KeyNotFoundException>(() => cat.Facility("sauna"));
        Assert.Single(cat.RulesFor(1), r => r.Kind == "floodlights");
        Assert.Empty(cat.RulesFor(2));
    }

    static readonly int[] Tiers = [0, 1, 2, 3, 4, 9];

    [Fact(DisplayName = "Catalogue: a starting level follows the division, the last entry serving any lower, and none without entries")]
    public void Start_levels()
    {
        var f = Fac("pool", "pitch", 3, 3, 2, 1);
        Assert.Equal([3, 3, 2, 1, 1, 1], Tiers.Select(f.StartLevel));
        Assert.Equal(0, (f with { Start = [] }).StartLevel(1));
        Assert.Equal(3, f.MaxLevel);
        Assert.Same(Level, f.Level(1));
        Assert.Empty(Level.Needs);
        Assert.Empty(Level.Gives);
        Assert.Empty(Grade(1).Needs);
    }

    [Fact(DisplayName = "Catalogue: aliases that go round in a circle stop after a bounded number of hops")]
    public void Alias_circle_terminates()
    {
        var cat = Valid(aliases: new() { ["a"] = "b", ["b"] = "a" });
        Assert.True(cat.Resolve("a") is "a" or "b");
        Assert.Equal("seated", cat.Resolve("seated"));
    }

    [Fact(DisplayName = "Catalogue: parsed data with only stand sections takes empty lists for the rest, and sorts academy grades")]
    public void Parse_defaults()
    {
        var cat = Catalogue.Parse("""
            {
              // comments are allowed
              "version": 3,
              "standSections": [ { "key": "seated", "name": "Seated", "costFactor": 1, "atmosphere": 0.3, "priceFactor": 1, "upkeepPerSeat": 2 } ],
              "academyGrades": [
                { "grade": 2, "name": "Basic", "about": "The least.", "prospects": 0, "level": 0 },
                { "grade": 1, "name": "Elite", "about": "The best.", "prospects": 2, "level": 1.5, "needsHead": true }
              ]
            }
            """);
        Assert.Equal(3, cat.Version);
        Assert.Empty(cat.Aliases);
        Assert.Empty(cat.Facilities);
        Assert.Empty(cat.Buildings);
        Assert.Empty(cat.GroundRules);
        Assert.Equal([1, 2], cat.AcademyGrades.Select(g => g.Grade));
        Assert.True(cat.AcademyGrades[0].NeedsHead);
    }

    [Theory(DisplayName = "Catalogue: data that isn't a catalogue at all is refused as not valid")]
    [InlineData("{ \"version\": ")]
    [InlineData("[]")]
    [InlineData("{ \"version\": \"two\" }")]
    public void Not_json(string json)
    {
        var e = Assert.Throws<FormatException>(() => Catalogue.Parse(json));
        Assert.StartsWith("The catalogue is not valid", e.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Catalogue: a catalogue with several problems names every one of them")]
    public void Every_problem_named()
    {
        var e = Assert.Throws<FormatException>(() => Catalogue.Parse("""
            { "version": 0, "standSections": [ { "key": "bench", "name": "Bench", "costFactor": 1, "atmosphere": 3, "priceFactor": 1, "upkeepPerSeat": 2 } ] }
            """));
        Assert.Contains("version must be 1", e.Message, StringComparison.Ordinal);
        Assert.Contains("no 'seated' stand section", e.Message, StringComparison.Ordinal);
        Assert.Contains("outside 0 to 1", e.Message, StringComparison.Ordinal);
    }
}
