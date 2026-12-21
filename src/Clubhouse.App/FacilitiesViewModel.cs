using System.Collections.ObjectModel;
using System.Globalization;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Sessions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StadiumRules = Clubhouse.Core.Clubs.Stadium;

namespace Clubhouse.App;

/// <summary>One facility in the list: its level, condition and whether it can be built on.</summary>
public sealed partial class FacilityRow(string key, string name, int level, int maxLevel, string levelName, string condition, string status, string statusKind)
    : ObservableObject
{
    public string Key => key;
    public string Name => name;
    public int Level => level;
    public int MaxLevel => maxLevel;
    /// <summary>"Level 2 of 3", or "None".</summary>
    public string LevelText => level == 0 ? "None" : $"Level {level} of {maxLevel}";
    /// <summary>The current level's name, such as "Electronic turnstiles".</summary>
    public string LevelName => levelName;
    /// <summary>0..1, for the level bar.</summary>
    public double LevelShare => maxLevel == 0 ? 0 : (double)level / maxLevel;
    public string Condition => condition;
    public string Status => status;
    public string StatusKind => statusKind;
    [ObservableProperty] public partial bool IsSelected { get; set; }
    public IRelayCommand? Pick { get; init; }
}

/// <summary>A category of facilities and its rows.</summary>
public sealed record FacilityGroup(string Name, string Summary, IReadOnlyList<FacilityRow> Rows);

/// <summary>A labelled figure about the next level: cost, building time, upkeep, staff, lifespan.</summary>
public sealed record FactRow(string Label, string Value);

/// <summary>A free plot a new building could go on, as the plot list shows it.</summary>
public sealed record PlotChoice(string Id, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// One requirement of an academy grade on the roadmap: met or missing, what closing it costs and when it would be
/// ready. Picking it opens the facility (or, for the head of youth, the Staff page).
/// </summary>
public sealed record RoadmapRow(string Key, string Name, string Need, string Detail, bool Met)
{
    public string Kind => Met ? "good" : "warn";
    public string Status => Met ? "Met" : "Missing";
    public IRelayCommand? Pick { get; init; }
}

/// <summary>Which facilities a facilities page shows: the stadium's, or the training centre's.</summary>
public enum FacilityPage { Stadium, Training, Academy }

/// <summary>
/// Facilities: the stadium's facilities in seven categories (pitch, players, media, safety, supporters, corporate and
/// sustainability), each with its level, condition and what the next level costs, needs and gives. Pick one to build
/// its next level, repair it or refurbish it; facilities build alongside each other and alongside work on the stands.
/// The ground is drawn at the top with a pin on each facility you can see, which picks it too. A card sets how well the
/// facilities are looked after, and whether the operations team repairs them. The same page, without the drawing, is
/// the Training centre (the training and medical facilities, with what they do for the players) and the Youth academy
/// (the academy's facilities, its grade, and what they do for the youth intake).
/// </summary>
public sealed partial class FacilitiesViewModel(ShellViewModel shell, FacilityPage kind = FacilityPage.Stadium) : ActionPage(shell)
{
    World? _world;
    string? _key;
    /// <summary>What the drawing was made from, so it is drawn again only when the ground has changed.</summary>
    string? _drawn;

    /// <summary>Which facilities the page shows.</summary>
    public FacilityPage Kind => kind;
    public override string Title => kind switch { FacilityPage.Training => "Training centre", FacilityPage.Academy => "Youth academy", _ => "Facilities" };
    /// <summary>All categories, or one.</summary>
    public override IReadOnlyList<string> SubTabs => kind switch
    {
        FacilityPage.Training => ["All", "Training", "Fitness and medical"],
        FacilityPage.Academy => ["All", "Academy", "Recruitment and welfare"],
        _ => ["All", "Pitch", "Players", "Media", "Safety", "Supporters", "Corporate", "Sustainability"],
    };

    /// <summary>The categories the page shows.</summary>
    IReadOnlyList<(string Key, string Name)> Categories => kind switch
    {
        FacilityPage.Training => Catalogue.TrainingCategories,
        FacilityPage.Academy => Catalogue.AcademyCategories,
        _ => Catalogue.Categories,
    };

    /// <summary>The card's title for what the facilities do.</summary>
    public string EffectsTitle => kind switch
    {
        FacilityPage.Training => "What the training centre does",
        FacilityPage.Academy => "What the academy does",
        _ => "What the facilities do",
    };
    /// <summary>A note under what the facilities do: a department with nobody in charge, or a crowded training ground.</summary>
    [ObservableProperty] public partial string Note { get; set; } = "";
    [ObservableProperty] public partial string NoteKind { get; set; } = "neutral";

    // The training ground, on the Training centre and Youth academy pages.
    /// <summary>Whether the page shows the training ground card.</summary>
    public bool ShowSite => kind != FacilityPage.Stadium;
    /// <summary>Where the club trains, and what a training ground of its own would give and cost.</summary>
    [ObservableProperty] public partial string SiteText { get; set; } = "";
    [ObservableProperty] public partial string SiteKind { get; set; } = "neutral";
    [ObservableProperty] public partial bool CanBuildSite { get; set; }
    [ObservableProperty] public partial string SiteLabel { get; set; } = "";

    // The campus, drawn on the Training centre and Youth academy pages: its plots, what stands on them, and the plot a
    // new building goes on.
    /// <summary>Whether the page draws its campus.</summary>
    public bool ShowCampus => kind != FacilityPage.Stadium;
    // The grade roadmap, on the Youth academy page.
    public bool ShowRoadmap => kind == FacilityPage.Academy;
    /// <summary>The grade the academy meets, and what it gives.</summary>
    [ObservableProperty] public partial string RoadmapNow { get; set; } = "";
    /// <summary>The next grade up, or that there is none.</summary>
    [ObservableProperty] public partial string RoadmapNextTitle { get; set; } = "";
    /// <summary>What the next grade would give over the current one.</summary>
    [ObservableProperty] public partial string RoadmapBenefits { get; set; } = "";
    /// <summary>Every requirement of the next grade, met and missing.</summary>
    public ObservableCollection<RoadmapRow> Roadmap { get; } = [];
    /// <summary>The gap in all: how many upgrades, their combined cost, and the latest date they'd be ready.</summary>
    [ObservableProperty] public partial string RoadmapTotal { get; set; } = "";
    [ObservableProperty] public partial string RoadmapKind { get; set; } = "neutral";

    /// <summary>On the Youth academy page, the academy's visual stage and what the next one brings.</summary>
    [ObservableProperty] public partial string CampusStage { get; set; } = "";
    /// <summary>Which campus the page is about.</summary>
    public CampusKind CampusKind => kind == FacilityPage.Academy ? CampusKind.Academy : CampusKind.Senior;
    /// <summary>The campus as it stands, with the building being placed drawn as a ghost on its plot.</summary>
    [ObservableProperty] public partial CampusScene? CampusDrawing { get; set; }
    [ObservableProperty] public partial string CampusTitle { get; set; } = "";
    [ObservableProperty] public partial string CampusCaption { get; set; } = "";
    /// <summary>The plot ringed on the picture: the chosen facility's, or the one last clicked.</summary>
    [ObservableProperty] public partial string? SelectedPlot { get; set; }
    /// <summary>The free plots the chosen facility could be built on, closest fit first (only before it has a plot).</summary>
    public ObservableCollection<PlotChoice> PlotChoices { get; } = [];
    [ObservableProperty] public partial bool ChoosesPlot { get; set; }
    /// <summary>The plot the chosen facility will be built on.</summary>
    [ObservableProperty] public partial PlotChoice? ChosenPlot { get; set; }
    /// <summary>Where the chosen facility stands, or the plot last clicked, in words.</summary>
    [ObservableProperty] public partial string PlotText { get; set; } = "";
    /// <summary>The building's look: its stage now, what the next level changes, and the phase of any work on it.</summary>
    [ObservableProperty] public partial string LookText { get; set; } = "";

    public ObservableCollection<StatTile> Tiles { get; } = [];
    public ObservableCollection<FacilityGroup> Groups { get; } = [];
    /// <summary>What all the facilities together do today: one row per effect that is in play.</summary>
    public ObservableCollection<FactRow> Effects { get; } = [];
    /// <summary>Effects the facilities already give that wait for later systems (pitch, training, youth and so on).</summary>
    [ObservableProperty] public partial string Later { get; set; } = "";
    [ObservableProperty] public partial string? Empty { get; set; }

    /// <summary>The ground with its facilities, in the look chosen on the Stadium page.</summary>
    [ObservableProperty] public partial GroundDrawing? Drawing { get; set; }
    [ObservableProperty] public partial GroundLook Look { get; set; } = GroundLooks.Current;
    /// <summary>A pin for each facility the ground has, in the categories shown.</summary>
    [ObservableProperty] public partial IReadOnlyList<GroundPin> Pins { get; set; } = [];
    /// <summary>The chosen facility's key, for its pin.</summary>
    [ObservableProperty] public partial string? SelectedKey { get; set; }

    // The chosen facility, in the panel.
    [ObservableProperty] public partial FacilityRow? Selected { get; set; }
    [ObservableProperty] public partial string About { get; set; } = "";
    [ObservableProperty] public partial string Now { get; set; } = "";
    [ObservableProperty] public partial string NowGives { get; set; } = "";
    [ObservableProperty] public partial string NextTitle { get; set; } = "";
    public ObservableCollection<FactRow> NextFacts { get; } = [];
    [ObservableProperty] public partial string NextGives { get; set; } = "";
    /// <summary>Why the next level can't be built now, or null.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNext))] public partial string? NoNext { get; set; }
    public bool HasNext => NoNext is null && Selected is not null;
    [ObservableProperty] public partial string Approval { get; set; } = "";
    [ObservableProperty] public partial string ApprovalKind { get; set; } = "neutral";
    [ObservableProperty] public partial string BuildLabel { get; set; } = "Build";

    // Repairs and refurbishment of the chosen facility.
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowCare))] public partial bool CanRepair { get; set; }
    [ObservableProperty] public partial string RepairLabel { get; set; } = "Repair";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowCare))] public partial bool CanRefurbish { get; set; }
    [ObservableProperty] public partial string RefurbishLabel { get; set; } = "Refurbish";
    /// <summary>The facility's state of repair and what can be done about it, in words.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowCare))] public partial string CareNote { get; set; } = "";
    [ObservableProperty] public partial string CareKind { get; set; } = "neutral";
    public bool ShowCare => CareNote.Length > 0 || CanRepair || CanRefurbish;

    // How the facilities are looked after.
    public IReadOnlyList<Choice> CareLevels { get; } =
        [.. Enum.GetValues<MaintenanceLevel>().Select(l => new Choice((int)l, FacilityMaintenance.Describe(l).Name, FacilityMaintenance.Describe(l).Hint))];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CareHint))] public partial Choice? CareLevel { get; set; }
    public string CareHint => CareLevel?.Hint ?? "";
    [ObservableProperty] public partial bool Delegated { get; set; } = true;
    [ObservableProperty] public partial string Wearing { get; set; } = "";

    protected override void SubTabChanged(int value)
    {
        base.SubTabChanged(value);
        if (_world is { } w) Refresh(w);
    }

    partial void OnSelectedChanged(FacilityRow? oldValue, FacilityRow? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is not null)
        {
            newValue.IsSelected = true;
            _key = newValue.Key;
        }
        SelectedKey = newValue?.Key;
        OnPropertyChanged(nameof(HasNext));
        Describe();
    }

    partial void OnChosenPlotChanged(PlotChoice? value)
    {
        if (value is not null) SelectedPlot = value.Id;
        DrawCampus();
    }

    string Category(int subTab) => subTab <= 0 ? "" : Categories[subTab - 1].Key;

    public override void Refresh(World world)
    {
        _world = world;
        Tiles.Clear();
        Groups.Clear();
        if (world.Career?.Club is not { } id)
        {
            Empty = "You are not managing a club.";
            Selected = null;
            Drawing = null;
            Pins = [];
            _drawn = null;
            return;
        }
        Empty = null;
        var club = world.Club(id);
        var cat = Catalogue.Current;
        var inv = CultureInfo.InvariantCulture;

        var shown = Categories.Select(c => c.Key).ToHashSet();
        var mineHere = club.Facilities.Where(f => f.Level > 0 && cat.Find(f.Key) is { } d && shown.Contains(d.Category)).ToList();
        var building = world.Projects.Where(p => p.Club == id && p.Status == ProjectStatus.InProgress && p.Work == StadiumWork.Facility
                                                 && p.Facility is { } k && cat.Find(k) is { } d && shown.Contains(d.Category)).ToList();
        Effects.Clear();
        Note = "";
        NoteKind = "neutral";
        if (kind == FacilityPage.Stadium)
        {
            // Drawing the ground is slow, so only when something on it has changed (not for a new category).
            Look = GroundLooks.Current;
            string drawn = $"{id}|{world.Date}|{world.Projects.Count}|{string.Join(",", club.Facilities.Select(f => $"{f.Key}{f.Level}"))}";
            if (drawn != _drawn || Drawing is null)
            {
                Drawing = GroundDrawing.Of(club, int.MinValue);
                _drawn = drawn;
            }

            var worth = FacilityEffects.Season(club, world.Competition(club.Competition));
            Tiles.Add(new StatTile("Facilities", $"{mineHere.Count} of {cat.Facilities.Count(f => shown.Contains(f.Category))}", "At level 1 or more"));
            Tiles.Add(new StatTile("Upkeep a year", Format.Money(worth.Upkeep),
                $"{FacilityMaintenance.Describe(club.Maintenance).Name} care, paid monthly; {StadiumFacilities.StaffNeeded(club).ToString("N0", inv)} staff"));
            Tiles.Add(new StatTile("Worth a season", Format.Money(worth.Net),
                $"{Format.Money(worth.Income)} more income, {Format.Money(worth.Savings)} saved, less upkeep"));

            var sums = FacilityEffects.All(club);
            var later = new List<string>();
            foreach (var (channel, name) in Catalogue.Channels)
            {
                if (!sums.TryGetValue(channel, out double amount) || Math.Abs(amount) < 1e-9) continue;
                if (FacilityEffects.Live.Contains(channel)) Effects.Add(new FactRow(name, Explain(channel, amount)));
                else later.Add($"{name} {Points(amount)}");
            }
            Later = later.Count == 0 ? "" : $"Also built up for later updates: {string.Join(" · ", later)}.";
        }
        else
        {
            Drawing = null;
            _drawn = null;
            Later = "";
            if (kind == FacilityPage.Training) DescribeTraining(world, id);
            else DescribeAcademy(world, id);
            DescribeSite(world, id);
            Look = GroundLooks.Current;
            bool shared = Clubhouse.Core.Clubs.Campus.Shared(club);
            CampusTitle = shared ? "The training ground, beside the stadium" : Clubhouse.Core.Clubs.Campus.LayoutOf(club, CampusKind).Name;
            CampusCaption = (shared
                    ? "Without a training ground of its own, the first team and the academy share this small site and split its plots. "
                    : kind == FacilityPage.Academy
                        ? "The academy's own grounds at the training ground, with room for six youth pitches, small-sided areas, a hall and a mini-stadium. "
                        : "The first team's own grounds, with room for eight pitches and an indoor hall. ")
                + "Click a building or a pitch to open it, or a free plot to see what fits there. A new building goes on the plot you pick. The look is the one chosen on the Stadium page.";
            CampusStage = kind == FacilityPage.Academy ? DescribeStage(world, id) : "";
        }
        Tiles.Add(new StatTile("Being built", building.Count == 0 ? "None" : building.Count.ToString(inv),
            building.Count == 0 ? "Pick a facility to build its next level" : $"Next ready {Format.ShortDate(building.Min(p => p.End))}"));

        CareLevel = CareLevels.First(c => c.Value == (int)club.Maintenance);
        Delegated = club.MaintenanceDelegated;
        var worn = club.Facilities.Where(f => f.Level > 0).ToList();
        int wornOut = worn.Count(f => f.Condition < FacilityMaintenance.WornOut), tired = worn.Count(f => f.Condition < FacilityMaintenance.RepairAt);
        Wearing = worn.Count == 0 ? "The ground has no facilities to look after yet."
            : $"Average condition {worn.Average(f => f.Condition):0%}. "
              + (wornOut > 0 ? $"{wornOut} worn out and giving less until refurbished. " : "")
              + (tired > wornOut ? $"{tired - wornOut} due a repair. " : "")
              + "Worn facilities give less: a worn-out one gives about two thirds of its effect.";

        string only = Category(SelectedSubTab);
        FacilityRow? keep = null, first = null;
        var pins = new List<GroundPin>();
        foreach (var (key, name) in Categories)
        {
            if (only.Length > 0 && key != only) continue;
            var rows = new List<FacilityRow>();
            foreach (var def in cat.Facilities.Where(f => f.Category == key))
            {
                int level = StadiumFacilities.LevelOf(club, def.Key);
                var mine = club.Facilities.FirstOrDefault(f => f.Key == def.Key);
                var (next, nextWhy) = StadiumFacilities.Next(world, id, def.Key);
                var (status, statusKind) = StadiumFacilities.Building(world, id, def.Key) is { Status: ProjectStatus.Scheduled } planned
                        ? ($"Planned, starts {Format.ShortDate(planned.Start)}", "info")
                    : StadiumFacilities.Building(world, id, def.Key) is { } p
                        ? (p.Section == FacilityMaintenance.Refurbishment ? $"Refurbishing, ready {Format.ShortDate(p.End)}" : $"Building, ready {Format.ShortDate(p.End)}", "info")
                    : mine is { Level: > 0 } && mine.Condition < FacilityMaintenance.WornOut ? ("Worn out", "bad")
                    : level >= def.MaxLevel ? ("Top level", "good")
                    : next is null ? (nextWhy?.Contains("training ground", StringComparison.Ordinal) == true ? "Needs a training ground" : "Needs others first", "neutral")
                    : (level == 0 ? "Can be built" : "Can be upgraded", "neutral");
                string facilityKey = def.Key;
                var row = new FacilityRow(def.Key, def.Name, level, def.MaxLevel, level == 0 ? "" : def.Level(level).Name,
                    mine is null ? "" : $"{mine.Condition:0%}", status, statusKind)
                { Pick = new RelayCommand(() => Selected = Find(facilityKey)) };
                rows.Add(row);
                if (level > 0 && kind == FacilityPage.Stadium)
                    pins.Add(new GroundPin(def.Key, def.Name, level, $"{def.Name}: level {level}, {def.Level(level).Name}", () => Selected = Find(facilityKey)));
                first ??= row;
                if (def.Key == _key) keep = row;
            }
            int built = rows.Count(r => r.Level > 0);
            Groups.Add(new FacilityGroup(name, $"{built} of {rows.Count} built", rows));
        }
        Pins = pins;
        Selected = keep ?? first;
        Describe();
        DrawCampus();
    }

    /// <summary>Draw the campus again, with the building being placed as a ghost on the plot chosen for it.</summary>
    void DrawCampus()
    {
        if (!ShowCampus || _world?.Career?.Club is not { } id)
        {
            CampusDrawing = null;
            return;
        }
        string? preview = ChoosesPlot && ChosenPlot is not null && Selected is { } row ? row.Key : null;
        var scene = CampusScene.Of(_world, id, CampusKind, preview, preview is null ? null : ChosenPlot!.Id) with { Pick = PickPlot };
        if (CampusDrawing?.Version != scene.Version) CampusDrawing = scene;
    }

    /// <summary>
    /// A plot clicked on the picture: a building or pitches of this campus open that facility; a free plot becomes the
    /// chosen facility's plot if it fits there, and otherwise says what would.
    /// </summary>
    public void PickPlot(string plot)
    {
        if (_world?.Career?.Club is not { } id || CampusDrawing?.Piece(plot) is not { } piece) return;
        var club = _world.Club(id);
        if (piece.Facility is { } key && piece.Ours && !piece.Preview && Catalogue.Current.Find(key) is not null)
        {
            if (Find(key) is null && SelectedSubTab != 0) SelectedSubTab = 0;
            if (Find(key) is { } row)
            {
                Selected = row;
                SelectedPlot = plot;
                if (!Clubhouse.Core.Clubs.Campus.Needs.ContainsKey(key)) PlotText = piece.Tip;
                return;
            }
        }
        SelectedPlot = plot;
        if (piece.Kind == PlotKind.Building && piece.Facility is null)
        {
            if (PlotChoices.FirstOrDefault(c => c.Id == plot) is { } choice)
            {
                ChosenPlot = choice;
                return;
            }
            var fits = Clubhouse.Core.Clubs.Campus.Needs.Keys
                .Where(f => Clubhouse.Core.Clubs.Campus.KindOf(f) == CampusKind || Clubhouse.Core.Clubs.Campus.Shared(club))
                .Where(f => Clubhouse.Core.Clubs.Campus.PlacementOf(club, f) is null && Clubhouse.Core.Clubs.Campus.Fits(piece.Plot, f))
                .Select(f => Catalogue.Current.Find(f)?.Name.ToLowerInvariant() ?? f).ToList();
            PlotText = $"Plot {plot} is free: a {piece.Plot.Size.ToString().ToLowerInvariant()} plot. "
                       + (fits.Count == 0 ? "Every building that would fit it already has a plot." : $"It would take the {string.Join(", the ", fits)}.");
            return;
        }
        PlotText = piece.Tip;
    }

    /// <summary>The Training centre's tiles and what it does for the players, against a typical club.</summary>
    void DescribeTraining(World world, ClubId id)
    {
        var club = world.Club(id);
        int players = TrainingCentre.Players(world, id), room = TrainingCentre.Capacity(club);
        double development = TrainingCentre.DevelopmentFactor(world, id), injuries = TrainingCentre.InjuryRisk(world, id),
               layoffs = TrainingCentre.RecoveryFactor(world, id);
        Tiles.Add(new StatTile("Training rating", $"{TrainingCentre.Rating(world, id)} / 100", "How far along the facilities are"));
        Tiles.Add(new StatTile("Players training", $"{players} of {room}",
            players > room ? $"Crowded: development gets {TrainingCentre.Room(world, id):0%} of the facilities' effect" : "Room for the whole squad"));
        Tiles.Add(new StatTile("Development", TrainingCentre.Change(development), "Against a typical second-division club"));
        Effects.Add(new FactRow("Player development", $"{TrainingCentre.Change(development)} against a typical club: young players reach their potential sooner"));
        Effects.Add(new FactRow("Injuries", $"{TrainingCentre.Change(injuries)} chance of injury in a match"));
        Effects.Add(new FactRow("Recovery", $"{TrainingCentre.Change(layoffs)} on the time an injury keeps a player out"));
        var missing = new List<string>();
        foreach (var spec in new[] { TrainingCentre.Development, TrainingCentre.Recovery })
            if (!ChannelCurve.Staffed(world, id, spec)) missing.Add(spec.Department);
        if (missing.Count > 0)
        {
            Note = $"Nobody is in charge as {string.Join(" or ", missing)}: the facilities they run give {ChannelCurve.Unstaffed:0%} of their effect until you hire one on the Staff page.";
            NoteKind = "warn";
        }
        else if (players > room)
        {
            Note = $"The squad has {players} players and the training pitches take {room}. More pitches, or a smaller squad, let everyone train properly.";
            NoteKind = "warn";
        }
        else Note = "Each effect only shifts the odds: better facilities make good outcomes likelier, never certain.";
    }

    /// <summary>The training ground card: where the club trains, and buying a training ground of its own.</summary>
    void DescribeSite(World world, ClubId id)
    {
        var club = world.Club(id);
        CanBuildSite = false;
        SiteKind = "neutral";
        if (club.TrainingGround is { } opened)
        {
            SiteText = (opened == TrainingGround.Founded ? "The club has its own training ground." : $"The club's own training ground opened on {Format.ShortDate(opened)}.")
                       + $" There is room for every level of the training centre and academy. Upkeep {Format.Money(TrainingGround.UpkeepPerYear)} a year.";
            SiteKind = "good";
            return;
        }
        if (TrainingGround.Building(world, id) is { Status: ProjectStatus.Scheduled } planned)
        {
            SiteText = $"The club's own training ground is planned: work starts on {Format.ShortDate(planned.Start)} and should be finished by {Format.ShortDate(planned.End)}. Until then, the stadium has room only for the lower levels.";
            SiteKind = "info";
            return;
        }
        if (TrainingGround.Building(world, id) is { } p)
        {
            SiteText = $"The club's own training ground is being built, ready on {Format.ShortDate(p.End)}. Until then, the stadium has room only for the lower levels.";
            SiteKind = "info";
            return;
        }
        long cost = TrainingGround.Cost(world.Tier(id));
        SiteText = "The club trains at the stadium, where there is only room for the lower levels of some facilities. A training ground of its own lifts that limit: "
                   + $"{Format.Money(cost)} to buy the land and build it, {TrainingGround.Days} days, then {Format.Money(TrainingGround.UpkeepPerYear)} a year.";
        if (TrainingGround.CantBuild(world, id) is { } why)
        {
            SiteText += " " + why;
            SiteKind = "warn";
            return;
        }
        long authority = StadiumRules.Authority(world.Tier(id));
        if (cost > authority)
        {
            var (ok, reason) = StadiumRules.BoardDecision(world, id, cost);
            SiteText += $" Above your {Format.Money(authority)} authority, so the board decides. {reason}";
            SiteKind = ok ? "neutral" : "bad";
        }
        CanBuildSite = true;
        SiteLabel = $"Buy a training ground: {Format.Money(cost)}";
    }

    [RelayCommand]
    async Task BuildSite() => await Act(new BuildTrainingGround(Shell.ProjectTerms.StartOn, Shell.ProjectTerms.Staged, Shell.ProjectTerms.Propose));

    /// <summary>When the work starts and how it is paid for.</summary>
    public ProjectTermsChoice Terms => Shell.ProjectTerms;

    /// <summary>The Youth academy's tiles, what it does for the intake, and what the next grade needs.</summary>
    void DescribeAcademy(World world, ClubId id)
    {
        var club = world.Club(id);
        var inv = CultureInfo.InvariantCulture;
        var grade = Academy.Grade(world, id);
        Tiles.Add(new StatTile("Academy rating", $"{Academy.Rating(world, id)} / 100", "How far along the facilities are"));
        Tiles.Add(new StatTile("Standard", grade?.Name ?? "None", grade?.About ?? ""));
        Tiles.Add(new StatTile("Scouts look", $"{Academy.ReachMiles(world, id)} miles", "How far the academy finds young players"));
        double level = Academy.LevelBonus(world, id);
        int extra = Academy.GradeProspects(world, id);
        Effects.Add(new FactRow("Intake quality", $"{level.ToString("+0.0;−0.0;0.0", inv)} levels on every prospect, against a typical academy"));
        Effects.Add(new FactRow("Prospects a year", $"{2 + extra} or {3 + extra}" + (Academy.ExtraProspectChance(world, id) > 0
            ? $", and a {Academy.ExtraProspectChance(world, id):0%} chance of one more" : "")));
        Effects.Add(new FactRow("Exceptional prospects", $"{Academy.ExceptionalChance(world, id):0.#%} of prospects have more potential than usual"));
        Effects.Add(new FactRow("Keeping the best", $"{1 - Academy.LoseBestChance(world, id):0%} chance the best prospect stays rather than joining a better academy"));

        var grades = Catalogue.Current.AcademyGrades;
        var next = grades.LastOrDefault(g => grade is null || g.Grade < grade.Grade);
        DescribeRoadmap(world, id, grade, next);
        if (!ChannelCurve.Staffed(world, id, Academy.Quality))
        {
            Note = $"Nobody is in charge as head of youth development: the academy's facilities give {ChannelCurve.Unstaffed:0%} of their effect"
                   + (grades.Any(g => g.NeedsHead) ? ", and the top standards need one." : ".") + " Hire one on the Staff page.";
            NoteKind = "warn";
        }
        else if (next is not null)
        {
            var missing = Academy.Missing(club, next);
            Note = missing.Count == 0 ? $"{next.Name} is within reach."
                : $"For {next.Name}: " + string.Join(", ", missing.Select(m => $"{m.Def.Name.ToLowerInvariant()} level {m.Need} (now {m.Have})")) + ".";
        }
        else Note = "The academy meets the top standard. Each effect only shifts the odds: better academies make good prospects likelier, never certain.";
    }

    /// <summary>
    /// The grade roadmap: the grade the academy meets and what it gives, then for the next grade each requirement met or
    /// missing, what the missing ones cost together, and the latest date they'd be ready if all started today.
    /// </summary>
    void DescribeRoadmap(World world, ClubId id, AcademyGrade? grade, AcademyGrade? next)
    {
        var inv = CultureInfo.InvariantCulture;
        var club = world.Club(id);
        Roadmap.Clear();
        RoadmapNow = grade is null ? "The academy meets no standard yet."
            : $"{grade.Name}: {grade.About} It gives {Prospects(grade.Prospects)} and {grade.Level.ToString("+0.0;−0.0;0.0", inv)} levels on every prospect.";
        if (next is null)
        {
            RoadmapNextTitle = "No higher grade";
            RoadmapBenefits = "The academy meets the top standard.";
            RoadmapTotal = "";
            RoadmapKind = "good";
            return;
        }
        RoadmapNextTitle = $"Next: {next.Name}";
        int prospects = next.Prospects - (grade?.Prospects ?? 0);
        double level = next.Level - (grade?.Level ?? 0);
        RoadmapBenefits = $"{next.About} Against today: {(prospects > 0 ? $"{Prospects(prospects)} more" : "no more prospects")} a year, and {level.ToString("+0.0;−0.0;0.0", inv)} levels on every prospect.";
        if (next.NeedsHead)
        {
            bool head = club.StaffIn(StaffRole.HeadOfYouth) is not null;
            Roadmap.Add(new RoadmapRow("", "Head of youth development", "Someone in charge", head ? "In post." : "Hire one on the Staff page.", head)
            { Pick = new RelayCommand(() => Shell.NavigateTo("Staff")) });
        }
        var steps = Academy.Gap(world, id, next);
        foreach (var step in steps)
        {
            string key = step.Def.Key;
            string detail = step.Met ? $"Level {step.Have}."
                : $"Level {step.Have} now{(step.Building > step.Have ? $", level {step.Building} being built" : "")}: "
                  + (step.Cost > 0 ? $"{Format.Money(step.Cost)} more, " : "")
                  + $"ready by {Format.ShortDate(step.Ready!.Value)}."
                  + (step.Blocked is { } why ? $" {why}" : "");
            Roadmap.Add(new RoadmapRow(key, step.Def.Name, $"Level {step.Need}", detail, step.Met) { Pick = new RelayCommand(() => SelectFacility(key)) });
        }
        var missing = steps.Where(x => !x.Met).ToList();
        bool noHead = next.NeedsHead && club.StaffIn(StaffRole.HeadOfYouth) is null;
        if (missing.Count == 0 && !noHead)
        {
            RoadmapTotal = $"Everything {next.Name} needs is in place: the academy is graded at the next check.";
            RoadmapKind = "good";
            return;
        }
        int upgrades = missing.Sum(x => x.Upgrades);
        var parts = new List<string>();
        if (upgrades > 0)
            parts.Add($"{(upgrades == 1 ? "One upgrade" : $"{upgrades.ToString(inv)} upgrades")} short: {Format.Money(missing.Sum(x => x.Cost))} in all, the last ready by {Format.ShortDate(missing.Max(x => x.Ready!.Value))} if each starts today and its levels follow one another.");
        if (noHead) parts.Add("It also needs a head of youth development.");
        if (missing.Any(x => x.Blocked is not null)) parts.Add("Some of it can't be started yet: see below.");
        RoadmapTotal = string.Join(" ", parts);
        RoadmapKind = missing.Any(x => x.Blocked is not null) ? "warn" : "info";
    }

    static string Prospects(int n) => n == 1 ? "one prospect" : $"{n} prospects";

    /// <summary>Open a facility in the panel, showing every category if it is in another one.</summary>
    public void SelectFacility(string key)
    {
        if (Find(key) is null && SelectedSubTab != 0) SelectedSubTab = 0;
        if (Find(key) is { } row) Selected = row;
    }

    FacilityRow? Find(string key) => Groups.SelectMany(g => g.Rows).FirstOrDefault(r => r.Key == key);

    /// <summary>Fill the panel for the chosen facility: what it is, what it has now, and what the next level would take.</summary>
    void Describe()
    {
        NextFacts.Clear();
        if (_world?.Career?.Club is not { } id || Selected is not { } row || Catalogue.Current.Find(row.Key) is not { } def)
        {
            About = Now = NowGives = NextTitle = NextGives = Approval = CareNote = "";
            NoNext = null;
            CanRepair = CanRefurbish = false;
            return;
        }
        var world = _world;
        var club = world.Club(id);
        var inv = CultureInfo.InvariantCulture;
        About = def.About;
        int level = row.Level;
        var mine = club.Facilities.FirstOrDefault(f => f.Key == def.Key);
        Now = level == 0 ? "The club doesn't have one yet."
            : $"Level {level} of {def.MaxLevel}: {def.Level(level).Name}. Condition {mine?.Condition ?? 1:0%}" +
              (mine?.Built is { } built ? $", finished {Format.ShortDate(built)}." : ".");
        NowGives = level == 0 ? "" : Gives(def.Level(level), null);
        DescribeCare(world, id, def, mine);

        var (next, why) = StadiumFacilities.Next(world, id, def.Key);
        NoNext = next is null ? why : null;
        DescribePlot(world, club, def, level, next is not null);
        if (next is null)
        {
            NextTitle = NextGives = Approval = "";
            return;
        }
        NextTitle = $"Level {level + 1}: {next.Name}";
        BuildLabel = level == 0 ? $"Build: {Format.Money(next.Cost)}" : $"Upgrade: {Format.Money(next.Cost)}";
        NextFacts.Add(new FactRow("Cost", Format.Money(next.Cost)));
        NextFacts.Add(new FactRow("Building time", $"{next.Days} days, ready by {Format.ShortDate(world.Date.AddDays(next.Days))}"));
        long upkeepNow = level == 0 ? 0 : def.Level(level).Upkeep;
        NextFacts.Add(new FactRow("Upkeep a year", level == 0 ? Format.Money(next.Upkeep) : $"{Format.Money(next.Upkeep)} (now {Format.Money(upkeepNow)})"));
        int staffNow = level == 0 ? 0 : def.Level(level).Staff;
        NextFacts.Add(new FactRow("Staff", next.Staff == staffNow ? next.Staff.ToString(inv) : $"{next.Staff} (now {staffNow})"));
        NextFacts.Add(new FactRow("Lasts", $"About {next.Lifespan} years before it needs refurbishing"));
        if (next.Capacity > 0) NextFacts.Add(new FactRow("Serves", $"{next.Capacity.ToString("N0", inv)} at once"));
        if (next.Needs.Count > 0)
            NextFacts.Add(new FactRow("Needs", string.Join(", ", next.Needs.Select(n => $"{Catalogue.Current.Facility(n.Key).Name} level {n.Level}"))));
        NextGives = Gives(next, level == 0 ? null : def.Level(level));

        long authority = StadiumRules.Authority(world.Tier(id));
        if (next.Cost > club.Balance)
        {
            Approval = $"The club has {Format.Money(club.Balance)}, not enough to pay for it.";
            ApprovalKind = "bad";
        }
        else if (next.Cost <= authority)
        {
            Approval = $"Within your authority of {Format.Money(authority)}: you can go ahead.";
            ApprovalKind = "good";
        }
        else
        {
            var (ok, reason) = StadiumRules.BoardDecision(world, id, next.Cost);
            Approval = $"Above your {Format.Money(authority)} authority, so the board decides. {reason}";
            ApprovalKind = ok ? "warn" : "bad";
        }
    }

    /// <summary>
    /// Where the chosen facility stands on the campus and how it looks: its plot (or the free plots to pick from before it
    /// is built), its stage, what the next level changes, and the phase of any work on it.
    /// </summary>
    void DescribePlot(World world, Club club, FacilityDef def, int level, bool canBuild)
    {
        var keep = ChosenPlot?.Id;
        PlotChoices.Clear();
        PlotText = LookText = "";
        if (!ShowCampus)
        {
            ChoosesPlot = false;
            ChosenPlot = null;
            return;
        }
        var campus = Clubhouse.Core.Clubs.Campus.LayoutOf(club, CampusKind);
        string where = Clubhouse.Core.Clubs.Campus.Shared(club) ? "on the site beside the stadium" : "at the training ground";
        if (Clubhouse.Core.Clubs.Campus.Needs.TryGetValue(def.Key, out var need))
        {
            if (Clubhouse.Core.Clubs.Campus.PlacementOf(club, def.Key) is { } at)
            {
                var plot = Clubhouse.Core.Clubs.Campus.LayoutOf(club, Clubhouse.Core.Clubs.Campus.KindOf(def.Key)).Plot(at.Plot);
                PlotText = $"Stands on plot {at.Plot}, a {plot?.Size.ToString().ToLowerInvariant()} plot {where}.";
                SelectedPlot = at.Plot;
            }
            else if (canBuild)
            {
                var free = Clubhouse.Core.Clubs.Campus.FreePlots(club, def.Key);
                for (int i = 0; i < free.Count; i++)
                    PlotChoices.Add(new PlotChoice(free[i].Id, $"Plot {free[i].Id}, {free[i].Size.ToString().ToLowerInvariant()}{(i == 0 ? " (closest fit)" : "")}"));
                PlotText = free.Count == 0 ? $"There is no free plot big enough for it {where}."
                    : $"It needs a {need.ToString().ToLowerInvariant()} plot or bigger. Pick one here or on the picture, where it is drawn as a ghost.";
            }
            else PlotText = $"It will go on a free {need.ToString().ToLowerInvariant()} plot {where} when it is built.";
        }
        else if (campus.Plots.FirstOrDefault(p => CampusScene.GroundsFacility(p) == def.Key && p.Kind == PlotKind.Pitch) is { } pitch)
        {
            int plots = campus.Plots.Count(p => CampusScene.GroundsFacility(p) == def.Key && p.Kind == PlotKind.Pitch);
            int count = ArtCatalogue.Current.PitchesOf(def.Key)?.PitchesAt(level) ?? 0;
            PlotText = $"{Math.Min(count, plots)} of the {plots} pitch plots {where} are in use.";
            SelectedPlot = pitch.Id;
            if (ArtCatalogue.Current.PitchesOf(def.Key) is { } pitches) LookText = PitchesChange(pitches, level);
        }
        else SelectedPlot = null;
        ChoosesPlot = PlotChoices.Count > 0;
        ChosenPlot = PlotChoices.FirstOrDefault(c => c.Id == keep) ?? PlotChoices.FirstOrDefault();

        var art = ArtCatalogue.Current;
        if (art.Building(def.Key) is not { } building) return;
        var now = level == 0 ? null : building.StageAt(level);
        var lines = new List<string>();
        if (now is not null)
            lines.Add(now.Body == "none" ? "No building of its own yet: it works from rooms in the others." : $"{now.Name} (levels {now.From}–{now.To}).");
        if (level < building.Stages[^1].To)
        {
            var a = level == 0 ? null : BuildingLook.Of(art, def.Key, level);
            var b = BuildingLook.Of(art, def.Key, level + 1);
            if (b is { Built: true } && (a is not { Built: true } || a.Outline != b.Outline))
                lines.Add($"Level {level + 1} {(a is { Built: true } ? "rebuilds it" : "builds it")} as {Article(b.Stage)} {b.Stage.ToLowerInvariant()} building.");
            else if (a is not null && b is not null)
            {
                var added = b.Details.Select(d => d.Part).Except(a.Details.Select(d => d.Part)).ToList();
                if (added.Count > 0) lines.Add($"Level {level + 1} adds {string.Join(" and ", added.Select(Part))}.");
            }
        }
        if (StadiumFacilities.Building(world, club.Id, def.Key) is { Status: ProjectStatus.InProgress } work && work.Section != FacilityMaintenance.Refurbishment)
        {
            double progress = ProjectsViewModel.ProgressOf(work, world.Date);
            lines.Add($"Work: {ProjectsViewModel.StageOf(progress).ToLowerInvariant()}, {progress:0%} of the way.");
        }
        LookText = string.Join(" ", lines);
    }

    /// <summary>The academy's visual stage, out of five, and what reaching the next one would show.</summary>
    static string DescribeStage(World world, ClubId id)
    {
        var art = ArtCatalogue.Current;
        var (index, stage) = CampusScene.AcademyStageOf(world, id);
        string text = $"Stage {index + 1} of {art.Academy.Count}: {stage.Name}.";
        if (index + 1 >= art.Academy.Count) return text + " The academy's grounds are as complete as they get, with the mini-stadium for its matches.";
        var next = art.Academy[index + 1];
        var grade = Catalogue.Current.AcademyGrades.FirstOrDefault(g => g.Grade == next.Grade);
        var adds = new List<string>();
        if (next.SmallSided > stage.SmallSided) adds.Add(next.SmallSided - stage.SmallSided == 1 ? "a small-sided area" : "small-sided areas");
        foreach (var part in next.Details.Except(stage.Details))
            adds.Add(part switch
            {
                "sign" => "a sign at the gate",
                "fence" => "a fence round the pitches",
                "planters" => "planters along the front",
                "flags" => "flags by the gate",
                "mini-stadium" => "the mini-stadium",
                _ => part,
            });
        string needs = next.Grade < stage.Grade && grade is not null ? $"reaching {grade.Name}" : $"{(next.Pitches == 1 ? "a youth pitch" : $"{next.Pitches} youth pitches")} of its own";
        return $"{text} Next, {next.Name}, comes with {needs}" + (adds.Count == 0 ? "." : $" and adds {string.Join(", ", adds)}.");
    }

    /// <summary>What the pitches have at a level, and what the next level adds to them, in words.</summary>
    static string PitchesChange(PitchArt art, int level)
    {
        var now = new List<string>();
        int pitches = art.PitchesAt(level), lit = art.FloodlitAt(level);
        if (art.SchoolAt(level) && pitches == 0) now.Add("a borrowed school field");
        if (pitches > 0) now.Add(pitches == 1 ? "one pitch" : $"{pitches} pitches");
        if (lit > 0) now.Add($"{lit} floodlit");
        if (art.AllWeatherAt(level)) now.Add("one of them all-weather");
        if (art.KeepersAt(level)) now.Add("a goalkeepers' area");
        if (art.HallAt(level)) now.Add("a full-size indoor hall");
        else if (art.IndoorAt(level)) now.Add("an indoor pitch");
        string text = now.Count == 0 ? "No pitches of its own yet." : $"Now: {string.Join(", ", now)}.";
        if (level >= 10) return text;
        var adds = new List<string>();
        int more = art.PitchesAt(level + 1) - pitches, moreLit = art.FloodlitAt(level + 1) - lit;
        if (more > 0) adds.Add(more == 1 ? "another pitch" : $"{more} more pitches");
        if (moreLit > 0) adds.Add(moreLit == 1 ? "floodlights on another pitch" : $"floodlights on {moreLit} more pitches");
        if (!art.AllWeatherAt(level) && art.AllWeatherAt(level + 1)) adds.Add("an all-weather pitch");
        if (!art.KeepersAt(level) && art.KeepersAt(level + 1)) adds.Add("a goalkeepers' area");
        if (!art.IndoorAt(level) && art.IndoorAt(level + 1)) adds.Add("an indoor pitch");
        if (!art.HallAt(level) && art.HallAt(level + 1)) adds.Add("a full-size indoor hall");
        return adds.Count == 0 ? text : $"{text} Level {level + 1} adds {string.Join(" and ", adds)}.";
    }

    static string Article(string word) => "aeiouAEIOU".Contains(word[0], StringComparison.Ordinal) ? "an" : "a";

    /// <summary>A detail of a building, in words.</summary>
    static string Part(string part) => part switch
    {
        "glazing" => "windows onto what goes on inside",
        "sign" => "a sign",
        "canopy" => "a canopy over the entrance",
        "flags" => "flags",
        "planters" => "planters",
        "track" => "a running track",
        "pool" => "a pool",
        "solar" => "solar panels",
        "extension" => "an extension",
        _ => part,
    };

    /// <summary>Whether the chosen facility can be repaired or refurbished, at what price, and why not.</summary>
    void DescribeCare(World world, ClubId id, FacilityDef def, Facility? mine)
    {
        CanRepair = CanRefurbish = false;
        CareNote = "";
        CareKind = "neutral";
        if (mine is not { Level: > 0 } || StadiumFacilities.Building(world, id, def.Key) is not null) return;
        var (repair, noRepair) = FacilityMaintenance.RepairQuote(world, id, def.Key);
        var (refurbish, days, noRefurbish) = FacilityMaintenance.RefurbishQuote(world, id, def.Key);
        int share = (int)Math.Round(FacilityMaintenance.EffectShare(mine.Condition) * 100);
        if (noRepair is null)
        {
            CanRepair = true;
            RepairLabel = $"Repair: {Format.Money(repair)}";
        }
        if (noRefurbish is null)
        {
            CanRefurbish = true;
            RefurbishLabel = $"Refurbish: {Format.Money(refurbish)}";
        }
        if (mine.Condition < FacilityMaintenance.WornOut)
        {
            CareNote = $"Worn out at {mine.Condition:0%}, giving {share}% of its effect. Refurbishing takes {days} days and brings it back to new.";
            CareKind = "bad";
        }
        else if (mine.Condition < FacilityMaintenance.RepairAt)
        {
            CareNote = $"Worn at {mine.Condition:0%}, giving {share}% of its effect. A repair brings it back to new at once; refurbishing ({Format.Money(refurbish)}, {days} days) costs more.";
            CareKind = "warn";
        }
        else if (CanRepair)
            CareNote = $"In fair repair at {mine.Condition:0%}, giving {share}% of its effect.";
    }

    /// <summary>An effect as points: 0.045 is "+4.5".</summary>
    static string Points(double v) => (v * 100).ToString("+0.#;−0.#", CultureInfo.InvariantCulture);

    /// <summary>What a channel's total does, in words.</summary>
    static string Explain(string channel, double v) => channel switch
    {
        "attendance.demand" => $"{Points(v)}% more people want tickets",
        "attendance.atmosphere" => $"{Points(v)} points of atmosphere",
        "home.edge" => $"{Points(v)} points of possession at home",
        "commercial.matchday" => $"{Points(v)}% spent in the ground on match days",
        "commercial.hospitality" => $"{Points(v)}% hospitality income",
        "commercial.nonmatchday" => $"{Points(v)}% income on other days",
        "commercial.retail" => $"{Points(v)}% retail income",
        "media.income" => $"{Points(v)}% on the broadcast part of the TV money",
        "costs.operating" => $"{Points(v)}% running costs",
        "training.development" or "training.injury" or "medical.recovery" => $"{Points(v)} towards the training centre (see that page)",
        "youth.intake.quality" or "youth.intake.reach" or "youth.retention" => $"{Points(v)} towards the youth academy (see that page)",
        _ => Points(v),
    };

    /// <summary>
    /// "Match-day spending +4 · Crowds +0.5", with the current level's figure when there is one; effects that wait for
    /// a later update say so.
    /// </summary>
    static string Gives(FacilityLevel level, FacilityLevel? now)
    {
        if (level.Gives.Count == 0) return "Needed by the leagues' ground rules rather than for an effect of its own.";
        return string.Join(" · ", level.Gives.Select(e =>
        {
            string name = Catalogue.Channels.FirstOrDefault(c => c.Key == e.Channel).Name ?? e.Channel;
            var before = now?.Gives.FirstOrDefault(x => x.Channel == e.Channel);
            string text = before is null || now is null ? $"{name} {Points(e.Amount)}" : $"{name} {Points(e.Amount)} (now {Points(before.Amount)})";
            return FacilityEffects.Live.Contains(e.Channel) ? text : $"{text} (later)";
        }));
    }

    [RelayCommand]
    async Task Build()
    {
        if (Selected is not { } row) return;
        string? plot = ChoosesPlot ? ChosenPlot?.Id : null;
        var t = Shell.ProjectTerms;
        await Act(new UpgradeFacility(row.Key, t.StartOn, t.Staged, t.Propose, plot));
    }

    [RelayCommand]
    async Task Repair()
    {
        if (Selected is not { } row) return;
        await Act(new RepairFacility(row.Key));
    }

    [RelayCommand]
    async Task Refurbish()
    {
        if (Selected is not { } row) return;
        await Act(new RefurbishFacility(row.Key));
    }

    [RelayCommand]
    async Task ApplyCare()
    {
        if (CareLevel is not { } level) return;
        await Act(new SetMaintenance((MaintenanceLevel)level.Value, Delegated));
    }
}
