using Clubhouse.Core.Domain;

namespace Clubhouse.App;

/// <summary>The four ways the ground can be drawn. They show the same ground; only the look changes.</summary>
public enum GroundLook
{
    /// <summary>Bright and outlined, a full crowd in club colours: the everyday look.</summary>
    Tycoon,
    /// <summary>A pale scale model on a plinth, as an architect would present it.</summary>
    Miniature,
    /// <summary>An old ground on an overcast afternoon: brick, corrugated roofs, terraced streets.</summary>
    Heritage,
    /// <summary>Dusk under the floodlights.</summary>
    Matchday,
}

public static class GroundLooks
{
    public static readonly IReadOnlyList<(GroundLook Look, string Name, string Hint)> All =
    [
        (GroundLook.Tycoon, "Stadium tycoon", "Bright and busy, a full crowd in your colours"),
        (GroundLook.Miniature, "Architect's model", "A pale scale model on a plinth"),
        (GroundLook.Heritage, "Heritage", "An old ground on an overcast afternoon"),
        (GroundLook.Matchday, "Matchday", "Dusk under the floodlights"),
    ];

    /// <summary>The look chosen last, for every career; the desktop app keeps it between runs.</summary>
    public static GroundLook Current
    {
        get => _current;
        set
        {
            if (_current == value) return;
            _current = value;
            Changed?.Invoke(value);
        }
    }
    static GroundLook _current = GroundLook.Tycoon;

    /// <summary>Raised when <see cref="Current"/> changes, so the choice can be saved.</summary>
    public static event Action<GroundLook>? Changed;

    /// <summary>Read a saved look's name, or null if it isn't one.</summary>
    public static GroundLook? Parse(string? text)
        => Enum.TryParse<GroundLook>(text?.Trim(), ignoreCase: true, out var look) && Enum.IsDefined(look) ? look : null;
}

/// <summary>One tier of a part of the ground, as rows of steps from the pitch outwards.</summary>
/// <param name="Rows">Rows already built.</param>
/// <param name="ProposedRows">Rows the work being shown would add, behind the built ones.</param>
/// <param name="Terrace">Standing (terrace or safe standing) rather than seats.</param>
/// <param name="Boxes">Executive boxes on this tier: a glass-fronted deck under the tier above, or along the back.</param>
public sealed record SceneTier(int Rows, int ProposedRows, bool Terrace, bool Boxes)
{
    public int AllRows => Rows + ProposedRows;
}

/// <summary>
/// A part of the ground as the drawing builds it: how many tiers and rows, whether it has a roof or a screen, how far
/// along its side it reaches, and what state it is in. Worked out from a <see cref="GroundPart"/>, so the drawing never
/// needs the game's rules.
/// </summary>
public sealed record ScenePart(int Side, bool IsCorner)
{
    public IReadOnlyList<SceneTier> Tiers { get; init; } = [];
    /// <summary>Nothing built: a side shows a grass bank, a corner shows nothing.</summary>
    public bool IsBuilt { get; init; }
    /// <summary>How much of its side the part covers, from 0.35 to 1: small stands sit in the middle.</summary>
    public double Span { get; init; } = 1;
    public bool Roof { get; init; }
    public bool ProposedRoof { get; init; }
    public bool Screen { get; init; }
    public bool ProposedScreen { get; init; }
    /// <summary>open, building, closed or empty, as on <see cref="GroundPart.State"/>.</summary>
    public string State { get; init; } = "open";
    public bool Selected { get; init; }
    /// <summary>The club's name is picked out in the seats of the lower tier (the main stand only).</summary>
    public bool Letters { get; init; }
    /// <summary>Everything about this part is new: the work being shown builds it from nothing.</summary>
    public bool AllProposed { get; init; }
    public int Capacity { get; init; }
    public string Name { get; init; } = "";
    public string Tip { get; init; } = "";
    public bool HasWork => AllProposed || ProposedRoof || ProposedScreen || Tiers.Any(t => t.ProposedRows > 0);
}

/// <summary>The whole ground as the drawing builds it.</summary>
public sealed record GroundScene(IReadOnlyList<ScenePart> Parts)
{
    /// <summary>0 none, 1 poles, 2 broadcast-standard towers.</summary>
    public int Floodlights { get; init; }
    public bool ProposedFloodlights { get; init; }
    /// <summary>0 plain to 3 landmark: what the stands' outer walls and the concourse look like.</summary>
    public int Exterior { get; init; }
    public bool ProposedExterior { get; init; }
    public bool WholeGroundSelected { get; init; }
    public uint KitPrimary { get; init; } = 0xFFFFFF;
    public uint KitSecondary { get; init; } = 0x15201A;
    /// <summary>The club's full name, for the signs on the outside.</summary>
    public string ClubName { get; init; } = "";
    /// <summary>The town, in capitals: picked out in the seats of the main stand.</summary>
    public string TownName { get; init; } = "";
    /// <summary>Three letters for the scoreboard.</summary>
    public string ShortName => TownName.Length <= 3 ? TownName : TownName[..3];
    /// <summary>A ground of one stand and grass banks stands in fields; a bigger one has a town round it.</summary>
    public bool InTown { get; init; }
    /// <summary>The level of each facility the ground has (key to 1..10), for drawing what can be seen of them.</summary>
    public IReadOnlyDictionary<string, int> Facilities { get; init; } = GroundDrawing.NoFacilities;

    /// <summary>A facility's level, 0 if the ground has none.</summary>
    public int Level(string facility) => Facilities.TryGetValue(facility, out int level) ? level : 0;

    /// <summary>Seats in one row of each kind of part: a side stand is about 112 m long, an end 74 m, a corner 30 m.</summary>
    public static int SeatsPerRow(StandSide side) => side switch
    {
        StandSide.North or StandSide.South => 220,
        StandSide.East or StandSide.West => 145,
        _ => 70,
    };

    /// <summary>The most rows a tier is drawn with, so a huge stand still fits its side.</summary>
    public const int MaxRows = 30;

    public static GroundScene Of(GroundDrawing g)
    {
        // The main stand is the biggest side with seats on its lower tier; it carries the club's name.
        var main = g.Parts.Where(p => !p.IsCorner && p.IsBuilt)
            .OrderByDescending(p => p.Bands.Where(b => b.Tier == 1 && !IsStanding(b.Kind)).Sum(b => b.Seats))
            .ThenBy(p => p.Side).FirstOrDefault();
        var parts = g.Parts.Select(p => Part(p, ReferenceEquals(p, main) && g.TownName.Length > 0)).ToList();
        int stands = parts.Count(p => !p.IsCorner && p.IsBuilt);
        return new GroundScene(parts)
        {
            Floodlights = g.Floodlights,
            ProposedFloodlights = g.ProposedFloodlights,
            Exterior = g.Exterior,
            ProposedExterior = g.ProposedExterior,
            WholeGroundSelected = g.WholeGroundSelected,
            KitPrimary = g.KitPrimary,
            KitSecondary = g.KitSecondary,
            ClubName = g.ClubName,
            TownName = g.TownName.ToUpperInvariant(),
            InTown = stands >= 3 || g.Parts.Sum(p => p.Capacity) >= 8_000,
            Facilities = g.Facilities,
        };
    }

    static bool IsStanding(string kind) => kind is "terrace" or "safe-standing";

    static ScenePart Part(GroundPart p, bool letters)
    {
        int perRow = SeatsPerRow((StandSide)p.Side);
        var tiers = new List<SceneTier>();
        foreach (var tier in p.Bands.GroupBy(b => b.Tier).OrderBy(t => t.Key))
        {
            int built = tier.Where(b => !b.Proposed).Sum(b => b.Seats), proposed = tier.Where(b => b.Proposed).Sum(b => b.Seats);
            int standing = tier.Where(b => IsStanding(b.Kind)).Sum(b => b.Seats);
            int rows = Rows(built, perRow), all = Rows(built + proposed, perRow);
            tiers.Add(new SceneTier(rows, Math.Max(0, all - rows), standing * 2 >= built + proposed, tier.Any(b => b.Kind == "boxes")));
        }
        int capacity = p.Capacity;
        // A small stand covers only the middle of its side: four full rows' worth of seats reach the corners.
        double span = p.IsCorner ? 1 : Math.Clamp(capacity / (perRow * 4.0), 0.35, 1);
        return new ScenePart(p.Side, p.IsCorner)
        {
            Tiers = tiers,
            IsBuilt = p.IsBuilt && capacity > 0,
            Span = span,
            Roof = p.Roof,
            ProposedRoof = p.ProposedRoof,
            Screen = p.Screen,
            ProposedScreen = p.ProposedScreen,
            State = p.State,
            Selected = p.IsSelected,
            Letters = letters && tiers.Count > 0 && !tiers[0].Terrace,
            AllProposed = capacity > 0 && p.Bands.All(b => b.Proposed),
            Capacity = capacity,
            Name = p.Name,
            Tip = p.Tip,
        };
    }

    /// <summary>Rows for some seats: at least three once there are any, at most <see cref="MaxRows"/>.</summary>
    public static int Rows(int seats, int perRow) => seats <= 0 ? 0 : Math.Clamp((int)Math.Ceiling(seats / (double)perRow), 3, MaxRows);
}
