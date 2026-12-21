using System.Text.Json;
using System.Text.Json.Serialization;

namespace Clubhouse.Core.Infrastructure;

/// <summary>A kind of stand section: what a seat of it costs to build and run, earns, and adds to the atmosphere.</summary>
/// <param name="CostFactor">Building cost per seat, as a multiple of the division's cost per seat.</param>
/// <param name="Atmosphere">How much a full section of it adds to its stand's atmosphere, 0..1.</param>
/// <param name="PriceFactor">Ticket income per seat, as a multiple of the division's ticket price.</param>
/// <param name="UpkeepPerSeat">Monthly upkeep per seat, in pounds.</param>
/// <param name="Market">Who buys the seats: "general" supporters, or "corporate" buyers (a much smaller market).</param>
public sealed record StandSectionDef(string Key, string Name, double CostFactor, double Atmosphere, double PriceFactor, int UpkeepPerSeat,
                                     string Market = "general");

/// <summary>Something a facility level needs first: another facility at a level.</summary>
public sealed record FacilityNeed(string Key, int Level);

/// <summary>What a facility level adds to one of the game's modifier channels (see <see cref="Catalogue.Channels"/>).</summary>
public sealed record FacilityEffect(string Channel, double Amount);

/// <summary>
/// One level of a facility: what building it costs and takes, what running it costs a year and in staff, how long it
/// lasts before it needs refurbishing, what it needs first, and what it gives.
/// </summary>
/// <param name="Cost">Building cost in pounds, from the level below.</param>
/// <param name="Days">Building time in days.</param>
/// <param name="Upkeep">Maintenance and running cost a year, in pounds.</param>
/// <param name="Staff">People needed to run it.</param>
/// <param name="Lifespan">Years of use before it needs refurbishing.</param>
/// <param name="Capacity">People it serves at once, where that applies (0 otherwise).</param>
public sealed record FacilityLevel(string Name, long Cost, int Days, long Upkeep, int Staff, int Lifespan, int Capacity = 0,
                                   IReadOnlyList<FacilityNeed>? Requires = null, IReadOnlyList<FacilityEffect>? Effects = null)
{
    public IReadOnlyList<FacilityNeed> Needs => Requires ?? [];
    public IReadOnlyList<FacilityEffect> Gives => Effects ?? [];
}

/// <summary>
/// A facility that can be built and upgraded level by level: at the stadium (one of the <see cref="Catalogue.Categories"/>)
/// or at the training centre (<see cref="Catalogue.TrainingCategories"/>).
/// </summary>
/// <param name="Start">The level a ground starts with in each division, top division first (the last entry serves any lower).</param>
/// <param name="SiteLimit">For the training centre and academy: the highest level there is room for at the stadium;
/// higher levels need a training ground of the club's own. 0: no limit.</param>
public sealed record FacilityDef(string Key, string Name, string Category, string About, IReadOnlyList<int> Start, IReadOnlyList<FacilityLevel> Levels,
                                 int SiteLimit = 0)
{
    public int MaxLevel => Levels.Count;
    /// <summary>The level a ground in a division (1 = top) starts with.</summary>
    public int StartLevel(int tier) => Start.Count == 0 ? 0 : Start[Math.Clamp(tier, 1, Start.Count) - 1];
    /// <summary>Level 1 and up; level 0 is "none".</summary>
    public FacilityLevel Level(int level) => Levels[level - 1];
}

/// <summary>
/// A league's ground rule for one division: a minimum the ground must meet, how long a club has to meet it once it
/// doesn't, and what happens if it still doesn't by then.
/// </summary>
/// <param name="Tier">The division it applies to (1 = top).</param>
/// <param name="Name">A reminder for whoever edits the catalogue; the game shows a title made from the rule's own
/// threshold (<c>GroundRules.Title</c>), so the two can never disagree.</param>
/// <param name="Kind">"capacity" (seats in built stands), "floodlights" (0 none, 1 standard, 2 broadcast) or "facility".</param>
/// <param name="Value">The minimum: seats, a floodlight level, or the facility's level.</param>
/// <param name="Consequence">"capacityCut" (the safety certificate cuts the crowd), "fine" (a fine every month) or
/// "groundShare" (home matches are played at a shared ground).</param>
/// <param name="GraceDays">Days a club has to meet it once it fails it.</param>
/// <param name="Facility">The facility, for a facility rule.</param>
/// <param name="Entry">For promotion into the division: the minimum a ground must meet by the end of the season, or 0 if
/// promotion doesn't depend on it.</param>
public sealed record GroundRule(string Key, int Tier, string Name, string Kind, int Value, string Consequence, int GraceDays,
                                string? Facility = null, int Entry = 0);

/// <summary>
/// A building that can be put up on the club's land round the ground: its footprint in squares (turned either way when
/// placed), what it costs and takes to build, its upkeep a year, and what it gives through the modifier channels.
/// </summary>
/// <param name="Label">A short name for the map.</param>
/// <param name="NeedsRoad">It must have a road next to one of its squares.</param>
/// <param name="NearGround">It must be within this many squares of the ground (0: anywhere).</param>
/// <param name="Revenue">What it earns as a business, if it is one (<c>Estate.EstateRevenue</c>).</param>
/// <param name="Category">What kind of building it is, one of <see cref="Catalogue.BuildingCategories"/>.</param>
/// <param name="UpgradeOf">The building it is made from: a building in an upgrade chain (a shop to a megastore) is only
/// ever built by upgrading the one before it, on the same squares. Its cost and time are the upgrade's.</param>
public sealed record BuildingDef(string Key, string Name, string Label, string About, int W, int H, long Cost, int Days, long Upkeep,
                                 bool NeedsRoad = false, int NearGround = 0, IReadOnlyList<FacilityEffect>? Effects = null,
                                 BuildingRevenue? Revenue = null, string Category = "commercial", string? UpgradeOf = null)
{
    public IReadOnlyList<FacilityEffect> Gives => Effects ?? [];
}

/// <summary>
/// A building that trades: how much it can sell, at what price, and what it costs to run. A year's takings are
/// capacity × occupancy × price × the club's commercial factor; occupancy follows demand (see <c>Estate.EstateRevenue</c>).
/// </summary>
/// <param name="Market">Who it sells to: retail, hotel, offices, parking, leisure, events, visitors, lettings or charging.
/// Buildings in the same market compete for the same customers.</param>
/// <param name="Unit">What its capacity counts, in words: "rooms", "spaces".</param>
/// <param name="Capacity">How many units it has.</param>
/// <param name="Price">A year's takings from one unit when it is always full, at the reference price level.</param>
/// <param name="Operating">Running costs that grow with trade (stock, laundry, energy), as a share of takings.</param>
/// <param name="Staff">People it employs, paid at the division's rate.</param>
public sealed record BuildingRevenue(string Market, string Unit, int Capacity, long Price, double Operating, int Staff);

/// <summary>
/// A standard for youth academies, as the league grades them: the facility levels an academy needs to meet it, whether
/// it needs a head of youth development, and what meeting it gives the March intake.
/// </summary>
/// <param name="Grade">1 is the top standard; higher numbers are lower standards. The last needs nothing.</param>
/// <param name="Prospects">Extra young players in each year's intake.</param>
/// <param name="Level">Added to the level of every young player in the intake.</param>
/// <param name="NeedsHead">The academy needs a head of youth development to meet it.</param>
public sealed record AcademyGrade(int Grade, string Name, string About, int Prospects, double Level, bool NeedsHead = false,
                                  IReadOnlyList<FacilityNeed>? Requires = null)
{
    public IReadOnlyList<FacilityNeed> Needs => Requires ?? [];
}

/// <summary>
/// The infrastructure catalogue: what can be built, as data shipped with the game (Content/infrastructure.json).
/// Saves refer to entries by key; <see cref="Aliases"/> maps keys from older catalogues to their replacements.
/// </summary>
public sealed class Catalogue
{
    public required int Version { get; init; }
    public required IReadOnlyDictionary<string, string> Aliases { get; init; }
    public required IReadOnlyList<StandSectionDef> StandSections { get; init; }
    public required IReadOnlyList<FacilityDef> Facilities { get; init; }
    /// <summary>Buildings for the club's land round the ground.</summary>
    public IReadOnlyList<BuildingDef> Buildings { get; init; } = [];
    /// <summary>The leagues' ground rules, by division.</summary>
    public IReadOnlyList<GroundRule> GroundRules { get; init; } = [];
    /// <summary>The standards for youth academies, top first.</summary>
    public IReadOnlyList<AcademyGrade> AcademyGrades { get; init; } = [];

    /// <summary>The ground rules of a division.</summary>
    public IEnumerable<GroundRule> RulesFor(int tier) => GroundRules.Where(r => r.Tier == tier);

    /// <summary>The stadium facility categories, in the order the game lists them: key and name.</summary>
    public static readonly IReadOnlyList<(string Key, string Name)> Categories =
    [
        ("pitch", "Pitch and groundskeeping"), ("players", "Player facilities"), ("media", "Media"),
        ("safety", "Security and safety"), ("supporters", "Supporter facilities"), ("corporate", "Corporate and commercial"),
        ("sustainability", "Sustainability"),
    ];

    /// <summary>The training centre's facility categories, as the Training centre page lists them.</summary>
    public static readonly IReadOnlyList<(string Key, string Name)> TrainingCategories =
        [("training", "Training facilities"), ("medical", "Fitness and medical")];

    /// <summary>The youth academy's facility categories, as the Youth academy page lists them.</summary>
    public static readonly IReadOnlyList<(string Key, string Name)> AcademyCategories =
        [("academy", "Academy facilities"), ("recruitment", "Recruitment and welfare")];

    /// <summary>The kinds of building that go on the club's land, as the Estate page groups them.</summary>
    public static readonly IReadOnlyList<(string Key, string Name)> BuildingCategories =
    [
        ("commercial", "Commercial"), ("supporters", "Supporters"), ("sustainability", "Sustainability"),
        ("football", "Football"), ("community", "Community"),
    ];

    /// <summary>The building a building upgrades to, or null at the top of its chain.</summary>
    public BuildingDef? UpgradeTo(string key)
    {
        string k = Resolve(key);
        return Buildings.FirstOrDefault(b => b.UpgradeOf == k);
    }

    /// <summary>Every facility category: the stadium's, the training centre's and the academy's.</summary>
    public static IEnumerable<(string Key, string Name)> AllCategories => Categories.Concat(TrainingCategories).Concat(AcademyCategories);

    /// <summary>
    /// The modifier channels facilities feed, and what each means in words. Each system reads its own channel; ten of a
    /// thing don't give ten times one.
    /// </summary>
    public static readonly IReadOnlyList<(string Key, string Name)> Channels =
    [
        ("pitch.quality", "Pitch quality"), ("training.development", "Player development"), ("training.injury", "Injuries"),
        ("medical.recovery", "Recovery from injury"), ("youth.intake.quality", "Youth intake quality"), ("youth.intake.reach", "Youth recruitment reach"),
        ("youth.retention", "Keeping young players"), ("attendance.demand", "Crowds"), ("attendance.atmosphere", "Atmosphere"),
        ("home.edge", "Home advantage"), ("commercial.matchday", "Match-day spending"), ("commercial.retail", "Retail"),
        ("commercial.hospitality", "Hospitality"), ("commercial.nonmatchday", "Income on other days"), ("costs.operating", "Running costs"),
        ("community.engagement", "Community"), ("media.income", "Media income"),
    ];

    static readonly Lazy<Catalogue> Shipped = new(LoadShipped);

    /// <summary>The catalogue this build ships with.</summary>
    public static Catalogue Current => Shipped.Value;

    /// <summary>A stand section kind by key (or by an old key, through the aliases).</summary>
    public StandSectionDef Section(string key)
        => StandSections.FirstOrDefault(s => s.Key == Resolve(key))
           ?? throw new KeyNotFoundException($"The catalogue has no stand section '{key}'.");

    /// <summary>A facility by key (or by an old key, through the aliases).</summary>
    public FacilityDef Facility(string key)
        => Find(key) ?? throw new KeyNotFoundException($"The catalogue has no facility '{key}'.");

    /// <summary>A building by key (or old key), or null if the catalogue no longer has it.</summary>
    public BuildingDef? FindBuilding(string key)
    {
        string k = Resolve(key);
        return Buildings.FirstOrDefault(b => b.Key == k);
    }

    /// <summary>A facility by key (or old key), or null if the catalogue no longer has it.</summary>
    public FacilityDef? Find(string key)
    {
        string k = Resolve(key);
        return Facilities.FirstOrDefault(f => f.Key == k);
    }

    /// <summary>Follow aliases from an old key to the one in use now.</summary>
    public string Resolve(string key)
    {
        for (int hops = 0; hops < 16 && Aliases.TryGetValue(key, out var next); hops++) key = next;
        return key;
    }

    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    sealed record Dto(int Version, Dictionary<string, string>? Aliases, List<StandSectionDef>? StandSections, List<FacilityDef>? Facilities,
                      List<GroundRule>? GroundRules = null, List<BuildingDef>? Buildings = null, List<AcademyGrade>? AcademyGrades = null);

    /// <summary>Read and check a catalogue. Throws <see cref="FormatException"/> naming every problem found.</summary>
    public static Catalogue Parse(string json)
    {
        Dto dto;
        try
        {
            dto = JsonSerializer.Deserialize<Dto>(json, Options) ?? throw new FormatException("The catalogue is empty.");
        }
        catch (JsonException e)
        {
            throw new FormatException($"The catalogue is not valid: {e.Message}", e);
        }
        var cat = new Catalogue
        {
            Version = dto.Version,
            Aliases = dto.Aliases ?? [],
            StandSections = dto.StandSections ?? [],
            Facilities = dto.Facilities ?? [],
            GroundRules = dto.GroundRules ?? [],
            Buildings = dto.Buildings ?? [],
            AcademyGrades = [.. (dto.AcademyGrades ?? []).OrderBy(g => g.Grade)],
        };
        var problems = cat.Check();
        if (problems.Count > 0) throw new FormatException("The catalogue has problems: " + string.Join(" ", problems));
        return cat;
    }

    /// <summary>Every problem with the catalogue, in words.</summary>
    public List<string> Check()
    {
        var problems = new List<string>();
        if (Version < 1) problems.Add("Its version must be 1 or more.");
        if (StandSections.Count == 0) problems.Add("It has no stand sections.");
        else if (StandSections.All(s => s.Key != "seated")) problems.Add("It has no 'seated' stand section, which grounds are built from by default.");
        foreach (var dup in StandSections.GroupBy(s => s.Key).Where(g => g.Count() > 1))
            problems.Add($"Stand section '{dup.Key}' is listed {dup.Count()} times.");
        foreach (var s in StandSections)
        {
            if (string.IsNullOrWhiteSpace(s.Key) || string.IsNullOrWhiteSpace(s.Name)) problems.Add("A stand section has no key or name.");
            if (s.CostFactor <= 0 || s.PriceFactor <= 0 || s.UpkeepPerSeat < 0) problems.Add($"Stand section '{s.Key}' has a cost, price or upkeep below zero.");
            if (s.Atmosphere is < 0 or > 1) problems.Add($"Stand section '{s.Key}' has an atmosphere outside 0 to 1.");
            if (s.Market is not ("general" or "corporate")) problems.Add($"Stand section '{s.Key}' has market '{s.Market}'; it must be general or corporate.");
        }
        CheckFacilities(problems);
        CheckGroundRules(problems);
        CheckBuildings(problems);
        CheckAcademyGrades(problems);
        var keys = StandSections.Select(s => s.Key).Concat(Facilities.Select(f => f.Key)).Concat(Buildings.Select(b => b.Key)).ToHashSet();
        foreach (var (from, to) in Aliases)
        {
            if (keys.Contains(from)) problems.Add($"Alias '{from}' hides an entry with the same key.");
            if (!keys.Contains(Resolve(to))) problems.Add($"Alias '{from}' leads to '{to}', which isn't in the catalogue.");
        }
        return problems;
    }

    void CheckFacilities(List<string> problems)
    {
        var categories = AllCategories.Select(c => c.Key).ToHashSet();
        var channels = Channels.Select(c => c.Key).ToHashSet();
        var byKey = Facilities.GroupBy(f => f.Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var dup in Facilities.GroupBy(f => f.Key).Where(g => g.Count() > 1))
            problems.Add($"Facility '{dup.Key}' is listed {dup.Count()} times.");
        foreach (var key in StandSections.Select(s => s.Key).Where(byKey.ContainsKey))
            problems.Add($"'{key}' is both a stand section and a facility.");
        foreach (var f in Facilities)
        {
            if (string.IsNullOrWhiteSpace(f.Key) || string.IsNullOrWhiteSpace(f.Name) || string.IsNullOrWhiteSpace(f.About))
                problems.Add("A facility has no key, name or description.");
            if (!categories.Contains(f.Category)) problems.Add($"Facility '{f.Key}' is in category '{f.Category}', which isn't a facility category.");
            if (f.Levels is null || f.Levels.Count == 0) { problems.Add($"Facility '{f.Key}' has no levels."); continue; }
            if (f.Start is null || f.Start.Count == 0) problems.Add($"Facility '{f.Key}' has no starting levels.");
            else if (f.Start.Any(l => l < 0 || l > f.Levels.Count)) problems.Add($"Facility '{f.Key}' starts at a level it doesn't have.");
            if (f.SiteLimit < 0 || f.SiteLimit > f.Levels.Count) problems.Add($"Facility '{f.Key}' has room at the stadium for a level it doesn't have.");
            if (f.SiteLimit > 0 && Categories.Any(c => c.Key == f.Category)) problems.Add($"Facility '{f.Key}' is at the stadium, so it can't need a training ground.");
            for (int i = 0; i < f.Levels.Count; i++)
            {
                var l = f.Levels[i];
                string at = $"Facility '{f.Key}' level {i + 1}";
                if (string.IsNullOrWhiteSpace(l.Name)) problems.Add($"{at} has no name.");
                if (l.Cost <= 0 || l.Days <= 0 || l.Lifespan <= 0) problems.Add($"{at} needs a cost, a building time and a lifespan above zero.");
                if (l.Upkeep < 0 || l.Staff < 0 || l.Capacity < 0) problems.Add($"{at} has upkeep, staff or capacity below zero.");
                foreach (var e in l.Gives)
                    if (!channels.Contains(e.Channel)) problems.Add($"{at} feeds '{e.Channel}', which isn't a channel.");
                foreach (var n in l.Needs)
                {
                    if (!byKey.TryGetValue(n.Key, out var need)) problems.Add($"{at} needs '{n.Key}', which isn't a facility.");
                    else if (n.Level < 1 || n.Level > need.Levels.Count) problems.Add($"{at} needs '{n.Key}' at level {n.Level}, which it doesn't have.");
                    if (n.Key == f.Key) problems.Add($"{at} needs itself.");
                }
            }
        }
        // Every division's starting ground must meet its own prerequisites.
        for (int tier = 1; tier <= Facilities.Select(f => f.Start?.Count ?? 0).DefaultIfEmpty(0).Max(); tier++)
            foreach (var f in Facilities.Where(f => f.Levels is { Count: > 0 } && f.Start is { Count: > 0 }))
                for (int level = 1; level <= Math.Min(f.StartLevel(tier), f.Levels.Count); level++) // a start above the top is reported above
                    foreach (var n in f.Level(level).Needs)
                        if (byKey.TryGetValue(n.Key, out var need) && need.Start is { Count: > 0 } && need.StartLevel(tier) < n.Level)
                            problems.Add($"In division {tier}, '{f.Key}' starts at level {f.StartLevel(tier)} but '{n.Key}' starts below level {n.Level}.");
    }

    void CheckBuildings(List<string> problems)
    {
        var channels = Channels.Select(c => c.Key).ToHashSet();
        var others = StandSections.Select(s => s.Key).Concat(Facilities.Select(f => f.Key)).ToHashSet();
        foreach (var dup in Buildings.GroupBy(b => b.Key).Where(g => g.Count() > 1))
            problems.Add($"Building '{dup.Key}' is listed {dup.Count()} times.");
        foreach (var b in Buildings)
        {
            string at = $"Building '{b.Key}'";
            if (string.IsNullOrWhiteSpace(b.Key) || string.IsNullOrWhiteSpace(b.Name) || string.IsNullOrWhiteSpace(b.Label) || string.IsNullOrWhiteSpace(b.About))
                problems.Add("A building has no key, name, label or description.");
            if (others.Contains(b.Key)) problems.Add($"{at} has the same key as a stand section or facility.");
            if (b.W is < 1 or > 6 || b.H is < 1 or > 6) problems.Add($"{at} must cover 1 to 6 squares each way.");
            if (b.Cost <= 0 || b.Days <= 0 || b.Upkeep < 0) problems.Add($"{at} needs a cost and a building time above zero, and upkeep of zero or more.");
            if (b.NearGround < 0) problems.Add($"{at} has a distance from the ground below zero.");
            foreach (var e in b.Gives)
                if (!channels.Contains(e.Channel)) problems.Add($"{at} feeds '{e.Channel}', which isn't a channel.");
            if (b.Revenue is { } r)
            {
                if (!Estate.EstateRevenue.Markets.ContainsKey(r.Market)) problems.Add($"{at} trades in '{r.Market}', which isn't a market.");
                if (r.Capacity <= 0 || r.Price <= 0 || string.IsNullOrWhiteSpace(r.Unit)) problems.Add($"{at} needs a capacity, a unit and a price above zero.");
                if (r.Operating is < 0 or >= 1 || r.Staff < 0) problems.Add($"{at} has running costs outside 0 to 1 of takings, or staff below zero.");
            }
            if (b.Gives.Count == 0 && b.Revenue is null) problems.Add($"{at} neither earns nor gives anything.");
            if (!BuildingCategories.Any(c => c.Key == b.Category)) problems.Add($"{at} is in category '{b.Category}', which isn't a building category.");
            if (b.UpgradeOf is { } from)
            {
                if (Buildings.FirstOrDefault(o => o.Key == from) is not { } before) problems.Add($"{at} upgrades '{from}', which isn't a building.");
                else if ((before.W, before.H) != (b.W, b.H)) problems.Add($"{at} must cover the same squares as '{from}', which it is built on.");
                if (Buildings.Count(o => o.UpgradeOf == from) > 1) problems.Add($"'{from}' has more than one upgrade.");
                // the chain must end
                var step = b;
                for (int hops = 0; step?.UpgradeOf is { } prev; hops++)
                {
                    if (hops > Buildings.Count) { problems.Add($"{at} is in an upgrade chain that goes round in a circle."); break; }
                    step = Buildings.FirstOrDefault(o => o.Key == prev);
                }
            }
        }
    }

    void CheckAcademyGrades(List<string> problems)
    {
        if (AcademyGrades.Count == 0) return;
        if (!AcademyGrades.Select(g => g.Grade).SequenceEqual(Enumerable.Range(1, AcademyGrades.Count)))
            problems.Add("The academy grades must be numbered 1, 2, 3 and so on, once each.");
        if (AcademyGrades[^1].Needs.Count > 0 || AcademyGrades[^1].NeedsHead)
            problems.Add($"The lowest academy grade ({AcademyGrades[^1].Name}) must need nothing, so every academy meets one.");
        foreach (var g in AcademyGrades)
        {
            string at = $"Academy grade {g.Grade}";
            if (string.IsNullOrWhiteSpace(g.Name) || string.IsNullOrWhiteSpace(g.About)) problems.Add($"{at} has no name or description.");
            if (g.Prospects < 0) problems.Add($"{at} takes prospects away.");
            foreach (var n in g.Needs)
            {
                if (Find(n.Key) is not { } def) problems.Add($"{at} needs '{n.Key}', which isn't a facility.");
                else if (n.Level < 1 || n.Level > def.MaxLevel) problems.Add($"{at} needs '{n.Key}' at level {n.Level}, which it doesn't have.");
            }
        }
    }

    void CheckGroundRules(List<string> problems)
    {
        foreach (var dup in GroundRules.GroupBy(r => r.Key).Where(g => g.Count() > 1))
            problems.Add($"Ground rule '{dup.Key}' is listed {dup.Count()} times.");
        foreach (var r in GroundRules)
        {
            string at = $"Ground rule '{r.Key}'";
            if (string.IsNullOrWhiteSpace(r.Key) || string.IsNullOrWhiteSpace(r.Name)) problems.Add("A ground rule has no key or name.");
            if (r.Tier < 1) problems.Add($"{at} is for division {r.Tier}; divisions start at 1.");
            if (r.GraceDays < 1) problems.Add($"{at} needs a grace period of a day or more.");
            if (r.Consequence is not ("capacityCut" or "fine" or "groundShare"))
                problems.Add($"{at} has consequence '{r.Consequence}'; it must be capacityCut, fine or groundShare.");
            if (r.Entry < 0 || r.Entry > r.Value) problems.Add($"{at} asks more for promotion than it does of the division's own clubs.");
            switch (r.Kind)
            {
                case "capacity":
                    if (r.Value < 1) problems.Add($"{at} needs a capacity above zero.");
                    break;
                case "floodlights":
                    if (r.Value is < 1 or > 2) problems.Add($"{at} asks for floodlights at level {r.Value}; there are levels 1 and 2.");
                    break;
                case "facility":
                    if (r.Facility is null || Find(r.Facility) is not { } def) problems.Add($"{at} is for facility '{r.Facility}', which isn't a facility.");
                    else if (r.Value < 1 || r.Value > def.MaxLevel) problems.Add($"{at} asks for level {r.Value}, which '{def.Key}' doesn't have.");
                    // a new ground in the division must already meet it
                    else if (def.StartLevel(r.Tier) < r.Value) problems.Add($"{at} asks for level {r.Value}, but grounds in division {r.Tier} start at level {def.StartLevel(r.Tier)}.");
                    break;
                default:
                    problems.Add($"{at} is of kind '{r.Kind}'; it must be capacity, floodlights or facility.");
                    break;
            }
        }
    }

    static Catalogue LoadShipped()
    {
        using var stream = typeof(Catalogue).Assembly.GetManifestResourceStream("Clubhouse.Core.Content.infrastructure.json")
                           ?? throw new InvalidOperationException("The infrastructure catalogue is missing from the build.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }
}
