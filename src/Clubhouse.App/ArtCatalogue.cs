using System.Text.Json;
using System.Text.Json.Serialization;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.App;

/// <summary>A touch added to a building from a level on: a sign, glass showing what is inside, a canopy, solar panels.</summary>
/// <param name="Part">sign, glazing, canopy, flags, solar, track, pool, extension or planters.</param>
/// <param name="From">The first level it shows at.</param>
/// <param name="Inside">For glazing: what the glass shows (gym, medical, science, coaching, classroom).</param>
public sealed record ArtDetail(string Part, int From, string? Inside = null);

/// <summary>
/// How a building looks over a run of its facility's levels. A new stage changes the outside of the building; a level
/// within a stage adds a detail.
/// </summary>
/// <param name="Body">none (nothing built on the plot yet), cabin, brick, block, modern, glass or houses.</param>
/// <param name="W">Width along the plot's front, metres.</param>
/// <param name="D">Depth back from the front, metres.</param>
/// <param name="H">Height to the roof, metres.</param>
/// <param name="Count">For houses: how many.</param>
public sealed record ArtStage(string Name, int From, int To, string Body, double W = 0, double D = 0, double H = 0, int Count = 1,
                              IReadOnlyList<ArtDetail>? Details = null)
{
    public IReadOnlyList<ArtDetail> AllDetails => Details ?? [];
    /// <summary>Whether anything stands on the plot at this stage.</summary>
    public bool Built => Body != "none";
}

/// <summary>A facility drawn as a building on a campus plot: the plot size it needs, its sign, and its stages.</summary>
public sealed record BuildingArt(string Facility, string Plot, string Sign, IReadOnlyList<ArtStage> Stages)
{
    /// <summary>The stage a level is drawn at, or null for level 0.</summary>
    public ArtStage? StageAt(int level) => level < 1 ? null : Stages.FirstOrDefault(s => level >= s.From && level <= s.To);

    /// <summary>The stage's position, 1 for the first; 0 for level 0.</summary>
    public int StageIndex(int level) => StageAt(level) is { } s ? Stages.ToList().IndexOf(s) + 1 : 0;

    /// <summary>The details a level shows: those of its stage that start at or below it.</summary>
    public IReadOnlyList<ArtDetail> DetailsAt(int level) => StageAt(level) is { } s ? [.. s.AllDetails.Where(d => d.From <= level)] : [];
}

/// <summary>
/// How many pitches a pitch facility shows at each level, and from which level it adds a goalkeepers' area, an
/// all-weather pitch, an indoor pitch and a full indoor hall. The facility's level is the only state: nothing is saved.
/// </summary>
/// <param name="Size">full (senior pitches) or youth.</param>
/// <param name="Count">Pitches at levels 1, 2, ...</param>
/// <param name="Floodlit">How many of them are floodlit, level by level.</param>
/// <param name="SchoolUntil">Up to this level the pitches are borrowed school fields, not the club's own.</param>
public sealed record PitchArt(string Facility, string Size, IReadOnlyList<int> Count, IReadOnlyList<int> Floodlit,
                              int KeepersFrom = 0, int AllWeatherFrom = 0, int IndoorFrom = 0, int HallFrom = 0, int SchoolUntil = 0)
{
    public int PitchesAt(int level) => level < 1 ? 0 : Count[Math.Min(level, Count.Count) - 1];
    public int FloodlitAt(int level) => level < 1 ? 0 : Floodlit[Math.Min(level, Floodlit.Count) - 1];
    static bool From(int from, int level) => from > 0 && level >= from;
    public bool KeepersAt(int level) => From(KeepersFrom, level);
    public bool AllWeatherAt(int level) => From(AllWeatherFrom, level);
    public bool IndoorAt(int level) => From(IndoorFrom, level);
    public bool HallAt(int level) => From(HallFrom, level);
    public bool SchoolAt(int level) => level >= 1 && level <= SchoolUntil;
}

/// <summary>
/// One of the academy's five visual stages: reached at <see cref="Grade"/> or better (1 is the best) with at least
/// <see cref="Pitches"/> youth pitches of its own. It sets how many small-sided areas are in use and how the academy's
/// grounds are dressed: a sign at the gate, a fence round the pitches, planters, flags, and the mini-stadium.
/// </summary>
public sealed record AcademyStage(string Name, int Grade, int Pitches, int SmallSided, IReadOnlyList<string> Details)
{
    public bool Has(string part) => Details.Contains(part);
}

/// <summary>What a building under construction shows while its project is <see cref="Until"/> of the way through.</summary>
/// <param name="Phase">site (fenced and cleared), foundations, frame (steel and scaffolding), cladding (walls up, scaffolding), finishing.</param>
/// <param name="Name">The stage's name, as the Projects page says it.</param>
public sealed record ConstructionArt(double Until, string Phase, string Name);

/// <summary>How a building looks once its condition falls below <see cref="Below"/>: worn (faded paint) or worn-out (patched roofs, stains).</summary>
public sealed record ConditionArt(double Below, string Look);

/// <summary>
/// The art data for the campuses (Content/art.json): each facility's building by stage, how pitches grow with level, how
/// building work and wear show. It is data, checked like the infrastructure catalogue, so adding a building doesn't mean
/// new drawing code: the illustration kit draws every body and detail named here in each of the four looks.
/// </summary>
public sealed class ArtCatalogue
{
    /// <summary>The bodies the kit can draw.</summary>
    public static readonly IReadOnlyList<string> Bodies = ["none", "cabin", "brick", "block", "modern", "glass", "houses"];
    /// <summary>The details the kit can draw.</summary>
    public static readonly IReadOnlyList<string> Parts = ["sign", "glazing", "canopy", "flags", "solar", "track", "pool", "extension", "planters"];
    /// <summary>What glazing can show inside.</summary>
    public static readonly IReadOnlyList<string> Insides = ["gym", "medical", "science", "coaching", "classroom"];
    /// <summary>How the academy's grounds can be dressed at a stage.</summary>
    public static readonly IReadOnlyList<string> AcademyParts = ["sign", "fence", "planters", "flags", "mini-stadium"];
    /// <summary>The construction phases, in order.</summary>
    public static readonly IReadOnlyList<string> Phases = ["site", "foundations", "frame", "cladding", "finishing"];
    /// <summary>Plot sizes: width along the front and depth, metres.</summary>
    public static readonly IReadOnlyDictionary<string, (double W, double D)> PlotSizes = new Dictionary<string, (double, double)>
    {
        ["small"] = (18, 12), ["medium"] = (26, 14), ["large"] = (50, 22),
    };
    /// <summary>Room left in front of a building for a running track or a pool.</summary>
    public const double FrontStrip = 3;

    public int Version { get; private init; }
    public IReadOnlyList<BuildingArt> Buildings { get; private init; } = [];
    public IReadOnlyList<PitchArt> Pitches { get; private init; } = [];
    /// <summary>The academy's five visual stages, from borrowed pitches to an elite academy.</summary>
    public IReadOnlyList<AcademyStage> Academy { get; private init; } = [];
    public IReadOnlyList<ConstructionArt> Construction { get; private init; } = [];
    public IReadOnlyList<ConditionArt> Condition { get; private init; } = [];
    /// <summary>Facilities that are people rather than buildings (coaches, scouts): they have no art.</summary>
    public IReadOnlyList<string> People { get; private init; } = [];

    static readonly Lazy<ArtCatalogue> Shipped = new(() =>
    {
        using var stream = typeof(ArtCatalogue).Assembly.GetManifestResourceStream("Clubhouse.App.Content.art.json")
                           ?? throw new InvalidOperationException("The art data is missing from the build.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    });

    /// <summary>The art this build ships with.</summary>
    public static ArtCatalogue Current => Shipped.Value;

    public BuildingArt? Building(string facility) => Buildings.FirstOrDefault(b => b.Facility == facility);
    public PitchArt? PitchesOf(string facility) => Pitches.FirstOrDefault(p => p.Facility == facility);

    /// <summary>
    /// The academy's stage (its index, 0..4, and the stage) for its grade (1 is the best) and the youth pitches it has:
    /// the last stage whose grade and pitches it meets.
    /// </summary>
    public (int Index, AcademyStage Stage) AcademyStageAt(int grade, int pitches)
    {
        int at = 0;
        for (int i = 0; i < Academy.Count; i++)
            if (grade <= Academy[i].Grade && pitches >= Academy[i].Pitches) at = i;
        return (at, Academy[at]);
    }

    /// <summary>What a project that far through shows (0..1).</summary>
    public ConstructionArt PhaseAt(double progress) => Construction.FirstOrDefault(c => progress < c.Until) ?? Construction[^1];

    /// <summary>"new", "worn" or "worn-out", for a condition 0..1.</summary>
    public string LookFor(double condition) => Condition.OrderBy(c => c.Below).FirstOrDefault(c => condition < c.Below)?.Look ?? "new";

    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    sealed record Dto(int Version, string? About, List<ConstructionArt>? Construction, List<ConditionArt>? Condition, List<string>? People,
                      List<BuildingArt>? Buildings, List<AcademyStage>? Academy, List<PitchArt>? Pitches);

    /// <summary>Read and check art data. Throws <see cref="FormatException"/> naming every problem found.</summary>
    public static ArtCatalogue Parse(string json)
    {
        Dto dto;
        try
        {
            dto = JsonSerializer.Deserialize<Dto>(json, Options) ?? throw new FormatException("The art data is empty.");
        }
        catch (JsonException e)
        {
            throw new FormatException($"The art data is not valid: {e.Message}", e);
        }
        var art = new ArtCatalogue
        {
            Version = dto.Version,
            Buildings = dto.Buildings ?? [],
            Pitches = dto.Pitches ?? [],
            Academy = dto.Academy ?? [],
            Construction = dto.Construction ?? [],
            Condition = dto.Condition ?? [],
            People = dto.People ?? [],
        };
        var problems = art.Check(Catalogue.Current);
        if (problems.Count > 0) throw new FormatException("The art data has problems: " + string.Join(" ", problems));
        return art;
    }

    /// <summary>Every problem with the art data, against a catalogue, in words.</summary>
    public List<string> Check(Catalogue catalogue)
    {
        var problems = new List<string>();
        if (Version < 1) problems.Add("Its version must be 1 or more.");

        // Every facility of the training centre and academy is drawn: as a building, as pitches, or it is people.
        var campus = Catalogue.TrainingCategories.Concat(Catalogue.AcademyCategories).Select(c => c.Key).ToHashSet();
        var drawn = Buildings.Select(b => b.Facility).Concat(Pitches.Select(p => p.Facility)).Concat(People).ToList();
        foreach (var def in catalogue.Facilities.Where(f => campus.Contains(f.Category)))
            if (!drawn.Contains(def.Key)) problems.Add($"The {def.Key} facility has no art and isn't listed as people.");
        foreach (var dup in drawn.GroupBy(k => k).Where(g => g.Count() > 1)) problems.Add($"The {dup.Key} facility has art twice.");
        foreach (var key in drawn)
            if (catalogue.Find(key) is not { } def) problems.Add($"Art for '{key}', which the catalogue doesn't have.");
            else if (!campus.Contains(def.Category)) problems.Add($"Art for {key}, which isn't on a campus.");

        foreach (var b in Buildings) CheckBuilding(b, catalogue.Find(b.Facility), problems);
        foreach (var p in Pitches) CheckPitches(p, catalogue.Find(p.Facility), problems);

        CheckAcademy(catalogue, problems);

        if (Construction.Count == 0) problems.Add("It has no construction phases.");
        else
        {
            if (!Construction.Select(c => c.Phase).SequenceEqual(Phases)) problems.Add($"The construction phases must be {string.Join(", ", Phases)}, in that order.");
            for (int i = 1; i < Construction.Count; i++)
                if (Construction[i].Until <= Construction[i - 1].Until) problems.Add("Construction phases must end in order.");
            if (Math.Abs(Construction[^1].Until - 1) > 1e-9) problems.Add("The last construction phase must run to the end of the work.");
            // The picture and the Projects page must name the same stage at every point of the work.
            for (double t = 0; t < 1; t += 0.01)
                if (PhaseAt(t).Name != ProjectsViewModel.StageOf(t)) { problems.Add($"At {t:0%} of the work the picture shows '{PhaseAt(t).Name}' but the Projects page says '{ProjectsViewModel.StageOf(t)}'."); break; }
        }
        foreach (var c in Condition)
        {
            if (c.Below <= 0 || c.Below >= 1) problems.Add($"Condition look '{c.Look}' must start between 0 and 1.");
            if (c.Look is not ("worn" or "worn-out")) problems.Add($"Unknown condition look '{c.Look}'.");
        }
        return problems;
    }

    static void CheckBuilding(BuildingArt b, FacilityDef? def, List<string> problems)
    {
        if (!PlotSizes.TryGetValue(b.Plot, out var plot)) { problems.Add($"{b.Facility}: unknown plot size '{b.Plot}'."); plot = (0, 0); }
        if (def is null) return;
        int next = 1;
        foreach (var s in b.Stages)
        {
            string at = $"{b.Facility}, stage '{s.Name}'";
            if (s.From != next) problems.Add($"{at} starts at level {s.From}; the stage before ends at level {next - 1}.");
            if (s.To < s.From) problems.Add($"{at} ends before it starts.");
            next = s.To + 1;
            if (!Bodies.Contains(s.Body)) problems.Add($"{at}: unknown body '{s.Body}'.");
            if (s.Built)
            {
                if (s.W <= 0 || s.D <= 0 || s.H <= 0) problems.Add($"{at} needs a width, depth and height.");
                if (s.Count < 1) problems.Add($"{at} needs at least one building.");
                double width = s.Body == "houses" ? s.Count * s.W + (s.Count - 1) * 2 : s.W;
                bool strip = s.AllDetails.Any(d => d.Part is "track" or "pool");
                if (width > plot.W || s.D + (strip ? FrontStrip : 0) > plot.D)
                    problems.Add($"{at} ({width} by {s.D}{(strip ? " and a track or pool" : "")}) doesn't fit a {b.Plot} plot ({plot.W} by {plot.D}).");
            }
            else if (s.AllDetails.Count > 0) problems.Add($"{at} has nothing built, so it can't have details.");
            foreach (var d in s.AllDetails)
            {
                if (!Parts.Contains(d.Part)) problems.Add($"{at}: unknown detail '{d.Part}'.");
                if (d.From < s.From || d.From > s.To) problems.Add($"{at}: its {d.Part} starts at level {d.From}, outside the stage.");
                if (d.Part == "glazing" && (d.Inside is null || !Insides.Contains(d.Inside))) problems.Add($"{at}: its glazing must show one of {string.Join(", ", Insides)}.");
            }
        }
        if (next - 1 != def.MaxLevel) problems.Add($"{b.Facility}: the stages cover levels 1 to {next - 1}, but it has {def.MaxLevel}.");
        if (b.Stages.Count > 0 && b.Stages[^1].Built == false) problems.Add($"{b.Facility}: its top stage must be a building.");
    }

    void CheckAcademy(Catalogue catalogue, List<string> problems)
    {
        if (Academy.Count != 5) { problems.Add($"The academy needs five stages; the art has {Academy.Count}."); if (Academy.Count == 0) return; }
        var grades = catalogue.AcademyGrades.Select(g => g.Grade).ToHashSet();
        int max = PitchesOf("academy-pitches")?.Count.Max() ?? 0;
        for (int i = 0; i < Academy.Count; i++)
        {
            var a = Academy[i];
            string at = $"Academy stage '{a.Name}'";
            if (!grades.Contains(a.Grade)) problems.Add($"{at}: the catalogue has no grade {a.Grade}.");
            if (a.Pitches < 0 || a.Pitches > max) problems.Add($"{at} needs {a.Pitches} pitches; the academy shows 0 to {max}.");
            if (a.SmallSided is < 0 or > 2) problems.Add($"{at}: an academy has room for 0 to 2 small-sided areas.");
            foreach (var d in a.Details)
                if (!AcademyParts.Contains(d)) problems.Add($"{at}: unknown detail '{d}'.");
            if (i > 0)
            {
                var b = Academy[i - 1];
                if (a.Grade > b.Grade || (a.Grade == b.Grade && a.Pitches <= b.Pitches) || a.Pitches < b.Pitches)
                    problems.Add($"{at} must come after '{b.Name}': a better grade or more pitches.");
                if (a.SmallSided < b.SmallSided || b.Details.Except(a.Details).Any()) problems.Add($"{at} takes away something '{b.Name}' had.");
            }
        }
        if (Academy[0].Pitches != 0 || Academy[0].Grade != catalogue.AcademyGrades.Select(g => g.Grade).DefaultIfEmpty(0).Max())
            problems.Add("The first academy stage must be the lowest grade, with no pitches of its own.");
        if (Academy[^1].Grade != catalogue.AcademyGrades.Select(g => g.Grade).DefaultIfEmpty(0).Min() || !Academy[^1].Has("mini-stadium"))
            problems.Add("The last academy stage must be the top grade, with the mini-stadium.");
        if (Academy.Take(Academy.Count - 1).Any(a => a.Has("mini-stadium"))) problems.Add("Only the top academy stage has the mini-stadium.");
    }

    static void CheckPitches(PitchArt p, FacilityDef? def, List<string> problems)
    {
        if (p.Size is not ("full" or "youth")) problems.Add($"{p.Facility}: pitch size must be full or youth.");
        if (def is null) return;
        if (p.Count.Count != def.MaxLevel || p.Floodlit.Count != def.MaxLevel)
            problems.Add($"{p.Facility}: pitch counts need one entry for each of its {def.MaxLevel} levels.");
        for (int i = 0; i < p.Count.Count; i++)
        {
            if (p.Count[i] < 0 || p.Count[i] > 8) problems.Add($"{p.Facility}: level {i + 1} shows {p.Count[i]} pitches; a campus has room for 0 to 8.");
            if (i > 0 && p.Count[i] < p.Count[i - 1]) problems.Add($"{p.Facility}: level {i + 1} shows fewer pitches than level {i}.");
            if (i < p.Floodlit.Count && (p.Floodlit[i] < 0 || p.Floodlit[i] > p.Count[i])) problems.Add($"{p.Facility}: level {i + 1} floodlights more pitches than it has.");
        }
        // The levels that add an all-weather pitch or an indoor one must be the catalogue's levels that say so.
        void Named(int from, string word, string what)
        {
            if (from < 1) return;
            if (from > def.MaxLevel) { problems.Add($"{p.Facility}: its {what} starts above its top level."); return; }
            if (!def.Level(from).Name.Contains(word, StringComparison.OrdinalIgnoreCase))
                problems.Add($"{p.Facility}: level {from} adds {what} in the art, but the catalogue's level {from} is '{def.Level(from).Name}'.");
        }
        Named(p.KeepersFrom, "keeper", "a goalkeepers' area");
        Named(p.AllWeatherFrom, "all-weather", "an all-weather pitch");
        Named(p.IndoorFrom, "indoor", "an indoor pitch");
        Named(p.HallFrom, "indoor", "an indoor hall");
        if (p.HallFrom > 0 && p.IndoorFrom > p.HallFrom) problems.Add($"{p.Facility}: the indoor hall comes before the indoor pitch.");
    }
}

/// <summary>
/// One building as it is to be drawn: its facility's art at a level (stage, body, size, the details that level shows),
/// its wear, and the phase of any building work on it. The illustration kit draws this; it holds no game state.
/// </summary>
/// <param name="Condition">new, worn or worn-out.</param>
/// <param name="Phase">The phase of the work building it (see <see cref="ArtCatalogue.Phases"/>), or null when it stands finished.</param>
public sealed record BuildingLook(string Facility, int Level, string Stage, int StageIndex, string Body, double W, double D, double H, int Count,
                                  IReadOnlyList<ArtDetail> Details, string Sign, string Condition = "new", string? Phase = null)
{
    public bool Has(string part) => Details.Any(d => d.Part == part);
    /// <summary>Whether anything stands on the plot.</summary>
    public bool Built => Body != "none";

    /// <summary>
    /// A facility's building at a level, with its wear (condition 0..1) and, while it is being built, how far through
    /// the work is (0..1). Null for a facility that isn't drawn as a building, or for level 0.
    /// </summary>
    public static BuildingLook? Of(ArtCatalogue art, string facility, int level, double condition = 1, double? progress = null)
    {
        if (art.Building(facility) is not { } b || b.StageAt(level) is not { } stage) return null;
        return new BuildingLook(facility, level, stage.Name, b.StageIndex(level), stage.Body, stage.W, stage.D, stage.H, stage.Count,
            b.DetailsAt(level), b.Sign, progress is null ? art.LookFor(condition) : "new", progress is { } p ? art.PhaseAt(p).Phase : null);
    }

    /// <summary>What the outside of the building is made of: two levels with the same outline differ only in details.</summary>
    public string Outline => $"{Body} {W}x{D}x{H} x{Count}";
}
