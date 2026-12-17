using Clubhouse.Core.Domain;
using StadiumRules = Clubhouse.Core.Clubs.Stadium;

namespace Clubhouse.App;

/// <summary>One band of seating in a part of the ground: a kind of seat on a tier. Proposed bands are work not yet built.</summary>
public sealed record GroundBand(string Kind, int Tier, int Seats, bool Proposed = false);

/// <summary>A part of the ground (a side or a corner) as the ground plan draws it.</summary>
public sealed record GroundPart(int Side, string Name, bool IsCorner)
{
    /// <summary>Its seating, from the pitch outwards: tier by tier, each tier's kinds largest first.</summary>
    public IReadOnlyList<GroundBand> Bands { get; init; } = [];
    public bool IsBuilt { get; init; }
    public bool Roof { get; init; }
    /// <summary>A roof that the work being shown would add.</summary>
    public bool ProposedRoof { get; init; }
    public bool Screen { get; init; }
    public bool ProposedScreen { get; init; }
    /// <summary>open, building, closed or empty.</summary>
    public string State { get; init; } = "open";
    public bool IsSelected { get; init; }
    public int Capacity => Bands.Sum(b => b.Seats);
    /// <summary>The tooltip: name, seats and what they are.</summary>
    public string Tip { get; init; } = "";
}

/// <summary>
/// The ground from above, ready to draw: its eight parts, its fittings, the club's colours, and the work being shown
/// (proposed or under way) marked so the drawing can pick it out.
/// </summary>
public sealed record GroundDrawing(IReadOnlyList<GroundPart> Parts)
{
    public int Floodlights { get; init; }
    public int Exterior { get; init; }
    public bool ProposedFloodlights { get; init; }
    public bool ProposedExterior { get; init; }
    /// <summary>The whole ground is chosen (floodlights, the exterior) rather than one part.</summary>
    public bool WholeGroundSelected { get; init; }
    /// <summary>Kit colours as 0xRRGGBB.</summary>
    public uint KitPrimary { get; init; } = 0xFFFFFF;
    public uint KitSecondary { get; init; } = 0x15201A;
    /// <summary>The club's full name (for signs) and its town (for the seats and the scoreboard).</summary>
    public string ClubName { get; init; } = "";
    public string TownName { get; init; } = "";
    /// <summary>Called with a part's side, or <see cref="StadiumViewModel.WholeGround"/> for the pitch, when it is clicked.</summary>
    public Action<int>? Pick { get; init; }
    /// <summary>The level of each facility the ground has (key to 1..10); those you can see are drawn.</summary>
    public IReadOnlyDictionary<string, int> Facilities { get; init; } = NoFacilities;

    internal static readonly IReadOnlyDictionary<string, int> NoFacilities = new Dictionary<string, int>();

    /// <summary>
    /// Draw a club's ground. With <paramref name="work"/>, the ground is drawn as it will be once that work is finished,
    /// and what the work adds is marked as proposed.
    /// </summary>
    public static GroundDrawing Of(Club club, int selected, (StadiumWork Work, StandSide Side, int Seats, string Section)? work = null, Action<int>? pick = null)
    {
        var now = StadiumRules.CopyGround(club);
        var then = StadiumRules.CopyGround(club);
        if (work is { } w)
        {
            // Show the stand being worked on as it will be, open again.
            foreach (var s in now.Stands.Concat(then.Stands).Where(s => s.Side == w.Side && s.Status == StandStatus.UnderConstruction))
                (s.Status, s.ClosedSeats) = (StandStatus.Open, 0);
            StadiumRules.Finish(then, w.Work, w.Side, w.Seats, w.Section);
        }
        var cat = Core.Infrastructure.Catalogue.Current;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var parts = new List<GroundPart>();
        foreach (var side in StadiumRules.Layout)
        {
            if (then.Stands.FirstOrDefault(s => s.Side == side) is not { } after) continue;
            var before = now.Stands.First(s => s.Side == side);
            var bands = new List<GroundBand>();
            foreach (var tier in after.Sections.GroupBy(x => x.Tier).OrderBy(g => g.Key))
                foreach (var x in tier.OrderByDescending(x => x.Seats))
                {
                    int had = before.Sections.FirstOrDefault(b => b.Kind == x.Kind && b.Tier == x.Tier)?.Seats ?? 0;
                    if (had > 0) bands.Add(new GroundBand(x.Kind, x.Tier, Math.Min(had, x.Seats)));
                    if (x.Seats > had) bands.Add(new GroundBand(x.Kind, x.Tier, x.Seats - had, Proposed: true));
                }
            bool built = after.IsBuilt || bands.Count > 0;
            string seating = string.Join(", ", after.Sections.GroupBy(x => x.Kind)
                .Select(g => (Name: cat.Section(g.Key).Name, Seats: g.Sum(x => x.Seats)))
                .OrderByDescending(g => g.Seats).Select(g => $"{g.Name} {g.Seats.ToString("N0", inv)}"));
            parts.Add(new GroundPart((int)side, after.Name, after.IsCorner)
            {
                Bands = bands,
                IsBuilt = built,
                Roof = before.Roof,
                ProposedRoof = after.Roof && !before.Roof,
                Screen = now.Ground.HasScreen(side),
                ProposedScreen = then.Ground.HasScreen(side) && !now.Ground.HasScreen(side),
                State = !built ? "empty"
                    : after.Status switch { StandStatus.UnderConstruction => "building", StandStatus.Closed => "closed", StandStatus.Empty => "empty", _ => "open" },
                IsSelected = selected == (int)side,
                Tip = built ? $"{after.Name}: {after.Capacity.ToString("N0", inv)} seats. {seating}" : $"{after.Name}: nothing built",
            });
        }
        return new GroundDrawing(parts)
        {
            Floodlights = now.Ground.Floodlights,
            Exterior = now.Ground.Exterior,
            ProposedFloodlights = then.Ground.Floodlights > now.Ground.Floodlights,
            ProposedExterior = then.Ground.Exterior > now.Ground.Exterior,
            WholeGroundSelected = selected == StadiumViewModel.WholeGround,
            KitPrimary = club.KitPrimary,
            KitSecondary = club.KitSecondary,
            ClubName = club.Name,
            TownName = club.ShortName,
            Pick = pick,
            Facilities = club.Facilities.Where(f => f.Level > 0).ToDictionary(f => f.Key, f => f.Level),
        };
    }
}

/// <summary>
/// A pin on the drawn ground for one facility you can see there: its level on the pin, its name and level in the tip,
/// and what clicking it does. Pins for facilities the drawing doesn't show are left out when drawn.
/// </summary>
public sealed record GroundPin(string Key, string Name, int Level, string Tip, Action Pick);
