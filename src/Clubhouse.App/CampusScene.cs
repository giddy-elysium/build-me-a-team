using System.Globalization;
using System.Text;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.App;

/// <summary>
/// One plot of a campus as it is drawn: what stands on it (a building from its art, pitches, a hall, a car park, or
/// nothing yet), whether it is the other campus's on a shared site, and the words for its tooltip.
/// </summary>
/// <param name="Facility">The facility the plot shows (the building on it, or the pitches or hall it holds), if any.</param>
/// <param name="Look">The building drawn, for a building plot with one.</param>
/// <param name="Preview">The building is planned or being considered for this plot: drawn as a pale ghost.</param>
/// <param name="Ours">The plot belongs to the campus the page is about (on a shared site the other campus's plots are drawn but not picked).</param>
/// <param name="InUse">For a pitch, keepers', small-sided, hall or mini-stadium plot: whether the facility's level fills it.</param>
/// <param name="Surface">For a pitch: grass, 3g (all-weather), or school (a borrowed school field).</param>
/// <param name="Floodlit">For a pitch: whether it has floodlights.</param>
public sealed record CampusPiece(CampusPlot Plot, string? Facility, BuildingLook? Look, bool Preview, bool Ours, bool InUse, string Tip,
                                 string Surface = "grass", bool Floodlit = false, bool Full = false)
{
    public string Id => Plot.Id;
    public PlotKind Kind => Plot.Kind;
}

/// <summary>
/// A campus to draw: its layout, the club's colours, and every plot with what stands on it. Made from the world by
/// <see cref="Of"/>; the art data says how each facility's level looks.
/// </summary>
/// <param name="AcademyLook">The academy's visual stage (from its grade and its pitches) and its index, 0..4.</param>
/// <param name="Version">Changes whenever anything drawn changes, so the picture is redrawn only then.</param>
public sealed record CampusScene(CampusLayout Layout, CampusKind Kind, bool Shared, uint KitPrimary, uint KitSecondary,
                                 IReadOnlyList<CampusPiece> Pieces, AcademyStage AcademyLook, int AcademyIndex, string Version)
{
    /// <summary>Called with a plot's id when it is clicked.</summary>
    public Action<string>? Pick { get; init; }

    public CampusPiece? Piece(string id) => Pieces.FirstOrDefault(p => p.Id == id);

    /// <summary>The facility whose pitches, hall or area a non-building plot shows.</summary>
    public static string? GroundsFacility(CampusPlot plot) => plot.Kind switch
    {
        PlotKind.Pitch or PlotKind.Keepers or PlotKind.Hall => plot.For == CampusKind.Academy ? "academy-pitches" : "training-pitches",
        PlotKind.SmallSided => "academy-pitches",
        PlotKind.MiniStadium => "academy-pitches",
        _ => null,
    };

    /// <summary>
    /// The campus of one kind for the club, as it stands today. <paramref name="previewFacility"/> on
    /// <paramref name="previewPlot"/> is drawn as a ghost: the building the manager is thinking of putting there.
    /// </summary>
    public static CampusScene Of(World world, ClubId id, CampusKind kind, string? previewFacility = null, string? previewPlot = null)
    {
        var club = world.Club(id);
        var art = ArtCatalogue.Current;
        var cat = Catalogue.Current;
        var layout = Campus.LayoutOf(club, kind);
        bool shared = Campus.Shared(club);
        var pieces = new List<CampusPiece>();
        var (stageIndex, stage) = AcademyStageOf(world, id);

        // Pitch plots are filled in layout order from the pitch facility's level; the floodlit ones come first.
        var used = new Dictionary<string, int>();
        foreach (var plot in layout.Plots)
        {
            bool ours = plot.For is null || plot.For == kind;
            if (plot.Kind == PlotKind.Building)
            {
                string? on = Campus.FacilityOn(club, plot.Id);
                bool preview = false;
                if (on is null && previewFacility is not null && previewPlot == plot.Id) (on, preview) = (previewFacility, true);
                if (on is null)
                {
                    var (w, d) = Campus.Dimensions(plot.Size);
                    pieces.Add(new CampusPiece(plot, null, null, false, ours, false, $"Plot {plot.Id}: a free {plot.Size.ToString().ToLowerInvariant()} plot, {w:0} by {d:0} metres"));
                    continue;
                }
                ours = Campus.KindOf(on) == kind;
                var (look, tip, ghost) = BuildingOn(world, club, on, preview);
                pieces.Add(new CampusPiece(plot, on, look, ghost, ours, true, $"Plot {plot.Id}: {tip}"));
                continue;
            }
            if (plot.Kind == PlotKind.CarPark)
            {
                pieces.Add(new CampusPiece(plot, null, null, false, ours, true, "The car park"));
                continue;
            }
            string facility = GroundsFacility(plot)!;
            var pitchArt = art.PitchesOf(facility);
            int level = StadiumFacilities.LevelOf(club, facility);
            string name = cat.Find(facility)?.Name ?? facility;
            switch (plot.Kind)
            {
                case PlotKind.Pitch:
                    {
                        int n = used.GetValueOrDefault(facility);
                        used[facility] = n + 1;
                        int count = pitchArt?.PitchesAt(level) ?? 0;
                        bool school = pitchArt?.SchoolAt(level) == true && n == 0 && count == 0;
                        bool inUse = n < count || school;
                        bool lit = n < (pitchArt?.FloodlitAt(level) ?? 0);
                        // the all-weather pitch is the last one in use
                        bool carpet = inUse && !school && pitchArt?.AllWeatherAt(level) == true && n == count - 1 && count > 1;
                        string surface = school ? "school" : carpet ? "3g" : "grass";
                        string what = !inUse ? $"room for another pitch when the {name.ToLowerInvariant()} grow"
                            : school ? "a school field the academy borrows"
                            : $"{(carpet ? "an all-weather pitch" : "a grass pitch")}{(lit ? " with floodlights" : "")}";
                        pieces.Add(new CampusPiece(plot, facility, null, false, ours, inUse, $"{name}: {what}", surface, lit));
                        break;
                    }
                case PlotKind.Keepers:
                    {
                        bool on = pitchArt?.KeepersAt(level) == true;
                        pieces.Add(new CampusPiece(plot, facility, null, false, ours, on,
                            on ? $"{name}: the goalkeepers' area" : $"{name}: room for a goalkeepers' area (level {pitchArt?.KeepersFrom})"));
                        break;
                    }
                case PlotKind.Hall:
                    {
                        bool indoor = pitchArt?.IndoorAt(level) == true, hall = pitchArt?.HallAt(level) == true;
                        pieces.Add(new CampusPiece(plot, facility, null, false, ours, indoor || hall,
                            hall ? $"{name}: a full-size indoor hall" : indoor ? $"{name}: an indoor pitch" : $"{name}: room for an indoor pitch (level {pitchArt?.IndoorFrom})",
                            Full: hall));
                        break;
                    }
                case PlotKind.SmallSided:
                    {
                        int n = used.GetValueOrDefault("small-sided");
                        used["small-sided"] = n + 1;
                        bool on = n < stage.SmallSided;
                        pieces.Add(new CampusPiece(plot, facility, null, false, ours, on,
                            on ? $"{name}: a small-sided pitch for the youngest age groups" : $"{name}: room for a small-sided pitch"));
                        break;
                    }
                case PlotKind.MiniStadium:
                    {
                        var top = cat.AcademyGrades.OrderBy(g => g.Grade).FirstOrDefault();
                        bool on = stage.Has("mini-stadium");
                        pieces.Add(new CampusPiece(plot, facility, null, false, ours, on,
                            on ? $"The academy's mini-stadium, for {top!.Name} matches" : $"Room for a mini-stadium when the academy reaches {top?.Name ?? "the top standard"}"));
                        break;
                    }
            }
        }

        var version = new StringBuilder();
        version.Append(CultureInfo.InvariantCulture, $"{layout.Key}|{kind}|{club.KitPrimary:x}|{club.KitSecondary:x}|{stageIndex}");
        foreach (var p in pieces)
            version.Append(CultureInfo.InvariantCulture, $"|{p.Id}:{p.Facility}:{p.Look?.Outline}:{p.Look?.Details.Count}:{p.Look?.Condition}:{p.Look?.Phase}:{p.Preview}:{p.InUse}:{p.Surface}:{p.Floodlit}:{p.Full}:{p.Ours}");
        return new CampusScene(layout, kind, shared, club.KitPrimary, club.KitSecondary, pieces, stage, stageIndex, version.ToString());
    }

    /// <summary>The academy's visual stage: from its grade (the lowest if it has none) and the youth pitches of its own.</summary>
    public static (int Index, AcademyStage Stage) AcademyStageOf(World world, ClubId id)
    {
        var club = world.Club(id);
        int grade = Academy.Grade(world, id)?.Grade ?? Catalogue.Current.AcademyGrades.Select(g => g.Grade).DefaultIfEmpty(4).Max();
        int pitches = ArtCatalogue.Current.PitchesOf("academy-pitches")?.PitchesAt(StadiumFacilities.LevelOf(club, "academy-pitches")) ?? 0;
        return ArtCatalogue.Current.AcademyStageAt(grade, pitches);
    }

    /// <summary>The building a facility shows: as built, in its phase of work, or as a ghost when planned or previewed.</summary>
    static (BuildingLook? Look, string Tip, bool Ghost) BuildingOn(World world, Club club, string facility, bool preview)
    {
        var art = ArtCatalogue.Current;
        var def = Catalogue.Current.Find(facility);
        string name = def?.Name ?? facility;
        int level = StadiumFacilities.LevelOf(club, facility);
        double condition = club.Facilities.FirstOrDefault(f => f.Key == facility)?.Condition ?? 1;
        var work = StadiumFacilities.Building(world, club.Id, facility);
        bool upgrade = work is not null && work.Section != FacilityMaintenance.Refurbishment;
        if (preview)
            return (BuildingLook.Of(art, facility, Math.Max(1, level + 1)), $"where the {name.ToLowerInvariant()} would go", true);
        if (upgrade && work!.Status == ProjectStatus.Scheduled)
        {
            var planned = BuildingLook.Of(art, facility, work.FacilityLevel);
            if (level == 0) return (planned, $"the {name.ToLowerInvariant()}, planned to start {Format.ShortDate(work.Start)}", true);
        }
        else if (upgrade)
        {
            double progress = ProjectsViewModel.ProgressOf(work!, world.Date);
            var next = BuildingLook.Of(art, facility, work!.FacilityLevel, progress: progress);
            var now = BuildingLook.Of(art, facility, level, condition);
            string stage = ProjectsViewModel.StageOf(progress);
            // A new stage is built in its phases; a level within a stage keeps the building standing while it's fitted.
            if (level == 0 || now is not { Built: true } || next?.Outline != now.Outline)
                return (next, $"the {name.ToLowerInvariant()}, being built ({stage.ToLowerInvariant()}, ready {Format.ShortDate(work.End)})", false);
            return (now, $"the {name.ToLowerInvariant()}, level {level}, being upgraded to level {work.FacilityLevel} (ready {Format.ShortDate(work.End)})", false);
        }
        var look = BuildingLook.Of(art, facility, level, condition);
        if (look is not { Built: true }) return (look, $"the {name.ToLowerInvariant()} (level {level}), which works from rooms elsewhere until it has a building of its own", false);
        return (look, $"the {name.ToLowerInvariant()}, level {level}: {look.Stage.ToLowerInvariant()}, {condition:0%} condition", false);
    }
}
