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

/// <summary>
/// The infrastructure catalogue: what can be built, as data shipped with the game (Content/infrastructure.json).
/// Saves refer to entries by key; <see cref="Aliases"/> maps keys from older catalogues to their replacements.
/// </summary>
public sealed class Catalogue
{
    public required int Version { get; init; }
    public required IReadOnlyDictionary<string, string> Aliases { get; init; }
    public required IReadOnlyList<StandSectionDef> StandSections { get; init; }

    static readonly Lazy<Catalogue> Shipped = new(LoadShipped);

    /// <summary>The catalogue this build ships with.</summary>
    public static Catalogue Current => Shipped.Value;

    /// <summary>A stand section kind by key (or by an old key, through the aliases).</summary>
    public StandSectionDef Section(string key)
        => StandSections.FirstOrDefault(s => s.Key == Resolve(key))
           ?? throw new KeyNotFoundException($"The catalogue has no stand section '{key}'.");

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

    sealed record Dto(int Version, Dictionary<string, string>? Aliases, List<StandSectionDef>? StandSections);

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
        var keys = StandSections.Select(s => s.Key).ToHashSet();
        foreach (var (from, to) in Aliases)
        {
            if (keys.Contains(from)) problems.Add($"Alias '{from}' hides an entry with the same key.");
            if (!keys.Contains(Resolve(to))) problems.Add($"Alias '{from}' leads to '{to}', which isn't in the catalogue.");
        }
        return problems;
    }

    static Catalogue LoadShipped()
    {
        using var stream = typeof(Catalogue).Assembly.GetManifestResourceStream("Clubhouse.Core.Content.infrastructure.json")
                           ?? throw new InvalidOperationException("The infrastructure catalogue is missing from the build.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }
}
