using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Core.Clubs;

/// <summary>Where a campus is: on the club's land beside the stadium, or on a training ground of its own.</summary>
public enum CampusSite : byte { Stadium, TrainingGround }

/// <summary>The two campuses: the first team's training centre, and the youth academy.</summary>
public enum CampusKind : byte { Senior, Academy }

/// <summary>What a plot is for.</summary>
public enum PlotKind : byte { Building, Pitch, Keepers, SmallSided, Hall, MiniStadium, CarPark }

/// <summary>How big a building plot is: a building needs one at least as big as its art says.</summary>
public enum PlotSize : byte { Small, Medium, Large }

/// <summary>
/// A named plot in a campus layout: its kind, size and place (metres, x across the site, y from its back to its front,
/// which faces the lane in). <see cref="For"/> says which campus a pitch plot serves; building plots serve either.
/// </summary>
public sealed record CampusPlot(string Id, PlotKind Kind, PlotSize Size, double X0, double Y0, double X1, double Y1, CampusKind? For = null)
{
    public double W => X1 - X0;
    public double D => Y1 - Y0;
}

/// <summary>A campus layout: a fixed set of named plots on a site of a size (small, standard or large).</summary>
/// <param name="Bounds">The site's edge: x0, y0, x1, y1.</param>
public sealed record CampusLayout(string Key, string Name, CampusSite Site, IReadOnlyList<double> Bounds, IReadOnlyList<CampusPlot> Plots)
{
    public CampusPlot? Plot(string id) => Plots.FirstOrDefault(p => p.Id == id);
}

/// <summary>
/// The club's campuses, their plots, and which facility stands on which plot.
/// </summary>
/// <remarks>
/// <para>Without a training ground, both campuses share one small site beside the stadium and split its plots: two
/// full-size pitches, two youth pitches, a goalkeepers' area and nine building plots. With one, each campus has its own
/// layout there: the first team's large one (eight full-size pitches, an indoor hall) and the academy's standard one
/// (six youth pitches, small-sided areas, a hall and a mini-stadium).</para>
/// <para>A facility that is a building (<see cref="Needs"/>) is placed on a plot when it is first built: on the plot the
/// manager picks, or on the first free plot that fits. That placement is the only campus state that is saved; pitches
/// fill their plots in order from the pitch facility's level. When a training ground opens, everything moves there and is
/// placed again by the same rule.</para>
/// </remarks>
public static class Campus
{
    /// <summary>The facilities that stand on a building plot, and the plot size each needs.</summary>
    public static readonly IReadOnlyDictionary<string, PlotSize> Needs = new Dictionary<string, PlotSize>
    {
        ["player-hub"] = PlotSize.Large, ["gym"] = PlotSize.Medium, ["training-medical"] = PlotSize.Medium,
        ["sports-science"] = PlotSize.Small, ["coaching-rooms"] = PlotSize.Small,
        ["academy-building"] = PlotSize.Large, ["boarding"] = PlotSize.Medium, ["education-welfare"] = PlotSize.Small,
    };

    /// <summary>Plot sizes: width along the front and depth, metres.</summary>
    public static (double W, double D) Dimensions(PlotSize size) => size switch { PlotSize.Small => (18, 12), PlotSize.Medium => (26, 14), _ => (50, 22) };

    static CampusPlot B(string id, PlotSize size, double x0, double y0)
    {
        var (w, d) = Dimensions(size);
        return new CampusPlot(id, PlotKind.Building, size, x0, y0, x0 + w, y0 + d);
    }

    static CampusPlot Pitch(string id, double x0, double y0, CampusKind kind)
        => kind == CampusKind.Senior ? new(id, PlotKind.Pitch, PlotSize.Large, x0, y0, x0 + 84, y0 + 56, CampusKind.Senior)
                                     : new(id, PlotKind.Pitch, PlotSize.Medium, x0, y0, x0 + 62, y0 + 42, CampusKind.Academy);

    /// <summary>The small site beside the stadium, shared by both campuses.</summary>
    public static readonly CampusLayout Small = new("small", "Beside the stadium", CampusSite.Stadium, [-124, -76, 134, 76],
    [
        Pitch("S-P1", -114, -70, CampusKind.Senior), Pitch("S-P2", -24, -70, CampusKind.Senior),
        Pitch("S-Y1", 66, -70, CampusKind.Academy), Pitch("S-Y2", 66, -24, CampusKind.Academy),
        new("S-K", PlotKind.Keepers, PlotSize.Small, -114, -8, -84, 16, CampusKind.Senior),
        B("S-B1", PlotSize.Large, -114, 24), B("S-B2", PlotSize.Large, -58, 24),
        B("S-B3", PlotSize.Medium, -2, 26), B("S-B4", PlotSize.Medium, 30, 26), B("S-B5", PlotSize.Medium, 62, 26),
        B("S-B6", PlotSize.Small, 94, 26), B("S-B7", PlotSize.Small, -2, 46), B("S-B8", PlotSize.Small, 22, 46), B("S-B9", PlotSize.Small, 46, 46),
        new("S-C", PlotKind.CarPark, PlotSize.Large, -114, 52, -40, 72),
    ]);

    /// <summary>The first team's layout on a training ground: room for eight full-size pitches and an indoor hall.</summary>
    public static readonly CampusLayout Large = new("large", "The training ground", CampusSite.TrainingGround, [-200, -92, 212, 96],
    [
        Pitch("L-P1", -183, -86, CampusKind.Senior), Pitch("L-P2", -93, -86, CampusKind.Senior), Pitch("L-P3", -3, -86, CampusKind.Senior), Pitch("L-P4", 87, -86, CampusKind.Senior),
        Pitch("L-P5", -183, -26, CampusKind.Senior), Pitch("L-P6", -93, -26, CampusKind.Senior), Pitch("L-P7", -3, -26, CampusKind.Senior), Pitch("L-P8", 87, -26, CampusKind.Senior),
        new("L-K", PlotKind.Keepers, PlotSize.Small, 178, -84, 208, -60, CampusKind.Senior),
        new("L-H", PlotKind.Hall, PlotSize.Large, 34, 38, 114, 88, CampusKind.Senior),
        B("L-B1", PlotSize.Large, -196, 38), B("L-B2", PlotSize.Medium, -140, 42), B("L-B3", PlotSize.Medium, -108, 42), B("L-B4", PlotSize.Medium, -76, 42),
        B("L-B5", PlotSize.Small, -44, 44), B("L-B6", PlotSize.Small, -20, 44), B("L-B7", PlotSize.Small, 4, 44),
        B("L-B8", PlotSize.Large, 124, 38), B("L-B9", PlotSize.Medium, 124, 66),
        new("L-C", PlotKind.CarPark, PlotSize.Large, -196, 66, -110, 92),
    ]);

    /// <summary>The academy's layout on a training ground: six youth pitches, small-sided areas, a hall and a mini-stadium.</summary>
    public static readonly CampusLayout Standard = new("standard", "The academy's grounds", CampusSite.TrainingGround, [-136, -84, 140, 84],
    [
        Pitch("A-Y1", -130, -78, CampusKind.Academy), Pitch("A-Y2", -62, -78, CampusKind.Academy), Pitch("A-Y3", 6, -78, CampusKind.Academy),
        Pitch("A-Y4", -130, -30, CampusKind.Academy), Pitch("A-Y5", -62, -30, CampusKind.Academy), Pitch("A-Y6", 6, -30, CampusKind.Academy),
        new("A-S1", PlotKind.SmallSided, PlotSize.Small, 76, -78, 104, -58, CampusKind.Academy),
        new("A-S2", PlotKind.SmallSided, PlotSize.Small, 108, -78, 136, -58, CampusKind.Academy),
        new("A-H", PlotKind.Hall, PlotSize.Large, 76, -50, 136, -8, CampusKind.Academy),
        new("A-M", PlotKind.MiniStadium, PlotSize.Large, 76, 0, 136, 44, CampusKind.Academy),
        B("A-B1", PlotSize.Large, -130, 20), B("A-B2", PlotSize.Medium, -74, 24), B("A-B3", PlotSize.Medium, -42, 24),
        B("A-B4", PlotSize.Small, -10, 24), B("A-B5", PlotSize.Small, 14, 24), B("A-B6", PlotSize.Medium, 38, 24),
        new("A-C", PlotKind.CarPark, PlotSize.Large, -130, 50, -60, 78),
    ]);

    public static IReadOnlyList<CampusLayout> Layouts { get; } = [Small, Large, Standard];

    /// <summary>Which campus a facility belongs to: the academy's categories, or the first team's.</summary>
    public static CampusKind KindOf(string facility)
        => Catalogue.Current.Find(facility) is { } def && Catalogue.AcademyCategories.Any(c => c.Key == def.Category) ? CampusKind.Academy : CampusKind.Senior;

    /// <summary>Whether a facility is on a campus at all (the training centre's or academy's categories).</summary>
    public static bool IsCampus(string facility)
        => Catalogue.Current.Find(facility) is { } def
           && Catalogue.TrainingCategories.Concat(Catalogue.AcademyCategories).Any(c => c.Key == def.Category);

    public static CampusSite SiteOf(Club club) => club.TrainingGround is null ? CampusSite.Stadium : CampusSite.TrainingGround;

    /// <summary>The layout a campus has: the shared small site without a training ground, its own layout with one.</summary>
    public static CampusLayout LayoutOf(Club club, CampusKind kind) => LayoutFor(SiteOf(club), kind);

    static CampusLayout LayoutFor(CampusSite site, CampusKind kind)
        => site == CampusSite.Stadium ? Small : kind == CampusKind.Senior ? Large : Standard;

    /// <summary>Whether the two campuses share one layout (and so its plots).</summary>
    public static bool Shared(Club club) => SiteOf(club) == CampusSite.Stadium;

    /// <summary>Where a facility stands, if it has been placed.</summary>
    public static CampusPlacement? PlacementOf(Club club, string facility)
        => club.Campus.FirstOrDefault(p => p.Facility == facility && p.Site == SiteOf(club));

    /// <summary>The facility on a plot of the club's current site, if any.</summary>
    public static string? FacilityOn(Club club, string plot)
        => club.Campus.FirstOrDefault(p => p.Plot == plot && p.Site == SiteOf(club))?.Facility;

    /// <summary>Whether a plot is the right kind and big enough for a facility.</summary>
    public static bool Fits(CampusPlot plot, string facility)
        => plot.Kind == PlotKind.Building && Needs.TryGetValue(facility, out var need) && plot.Size >= need;

    /// <summary>The free plots a facility could be built on, in the order the automatic choice prefers: the closest fit first.</summary>
    public static IReadOnlyList<CampusPlot> FreePlots(Club club, string facility)
    {
        if (!Needs.TryGetValue(facility, out var need)) return [];
        var layout = LayoutOf(club, KindOf(facility));
        return [.. layout.Plots.Where(p => Fits(p, facility) && FacilityOn(club, p.Id) is null)
                               .Select((p, i) => (p, i)).OrderBy(x => x.p.Size - need).ThenBy(x => x.i).Select(x => x.p)];
    }

    /// <summary>Why a facility can't go on that plot, or null if it can.</summary>
    public static string? CantPlace(Club club, string facility, string plot)
    {
        if (!Needs.ContainsKey(facility)) return "That facility isn't a building of its own.";
        if (PlacementOf(club, facility) is { } at) return at.Plot == plot ? null : $"It already stands on plot {at.Plot}.";
        var layout = LayoutOf(club, KindOf(facility));
        if (layout.Plot(plot) is not { } p) return $"There is no plot {plot} at {layout.Name.ToLowerInvariant()}.";
        if (FacilityOn(club, plot) is { } other) return $"Plot {plot} is taken by the {Catalogue.Current.Find(other)?.Name.ToLowerInvariant() ?? other}.";
        if (!Fits(p, facility)) return $"Plot {plot} is too small: it needs a {Needs[facility].ToString().ToLowerInvariant()} plot or bigger.";
        return null;
    }

    /// <summary>
    /// Put a facility on a plot (the one given, or the first free one that fits) if it isn't placed yet and is a building.
    /// Returns why it couldn't, or null.
    /// </summary>
    public static string? Place(Club club, string facility, string? plot = null)
    {
        if (!Needs.ContainsKey(facility) || PlacementOf(club, facility) is not null) return null;
        if (plot is not null && CantPlace(club, facility, plot) is { } why) return why;
        string? chosen = plot ?? (FreePlots(club, facility) is [var first, ..] ? first.Id : null);
        if (chosen is null) return $"There is no free plot big enough for it at {LayoutOf(club, KindOf(facility)).Name.ToLowerInvariant()}.";
        club.Campus.Add(new CampusPlacement { Site = SiteOf(club), Plot = chosen, Facility = facility });
        // kept in site and plot order, the order the save reads them back in
        club.Campus.Sort((a, b) => a.Site != b.Site ? a.Site.CompareTo(b.Site) : string.CompareOrdinal(a.Plot, b.Plot));
        return null;
    }

    /// <summary>Place every facility the club has, or is building, that isn't placed yet, by the fixed rule, in catalogue order.</summary>
    public static void PlaceAll(World? world, Club club)
    {
        foreach (var def in Catalogue.Current.Facilities)
        {
            if (!Needs.ContainsKey(def.Key)) continue;
            bool has = StadiumFacilities.LevelOf(club, def.Key) > 0
                       || (world is not null && StadiumFacilities.Building(world, club.Id, def.Key) is not null);
            if (has) Place(club, def.Key);
        }
    }

    /// <summary>
    /// The placements the fixed rule gives a club with these facilities (catalogue order), on its current site. Used to
    /// place the facilities of saves made before campuses had plots.
    /// </summary>
    public static List<CampusPlacement> Defaults(bool trainingGround, IEnumerable<string> facilities)
    {
        var club = new Club { Id = new ClubId(0), Name = "", ShortName = "", TrainingGround = trainingGround ? TrainingGround.Founded : null };
        var have = facilities.ToHashSet();
        foreach (var def in Catalogue.Current.Facilities)
            if (have.Contains(def.Key)) Place(club, def.Key);
        return club.Campus;
    }

    /// <summary>A facility whose first level was called off before it was built gives its plot back.</summary>
    internal static void Release(Club club, string facility)
    {
        if (StadiumFacilities.LevelOf(club, facility) == 0) club.Campus.RemoveAll(p => p.Facility == facility);
    }

    /// <summary>The training ground has opened: everything moves there and is placed again by the fixed rule.</summary>
    internal static void Relocate(World world, Club club)
    {
        club.Campus.Clear();
        PlaceAll(world, club);
    }
}
