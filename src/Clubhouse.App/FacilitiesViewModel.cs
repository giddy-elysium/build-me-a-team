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

/// <summary>
/// Facilities: the stadium's facilities in seven categories (pitch, players, media, safety, supporters, corporate and
/// sustainability), each with its level, condition and what the next level costs, needs and gives. Pick one to build
/// its next level, repair it or refurbish it; facilities build alongside each other and alongside work on the stands.
/// The ground is drawn at the top with a pin on each facility you can see, which picks it too. A card sets how well the
/// facilities are looked after, and whether the operations team repairs them.
/// </summary>
public sealed partial class FacilitiesViewModel(ShellViewModel shell) : ActionPage(shell)
{
    World? _world;
    string? _key;
    /// <summary>What the drawing was made from, so it is drawn again only when the ground has changed.</summary>
    string? _drawn;

    public override string Title => "Facilities";
    /// <summary>All categories, or one.</summary>
    public override IReadOnlyList<string> SubTabs => ["All", "Pitch", "Players", "Media", "Safety", "Supporters", "Corporate", "Sustainability"];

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

    static string Category(int subTab) => subTab <= 0 ? "" : Catalogue.Categories[subTab - 1].Key;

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

        // Drawing the ground is slow, so only when something on it has changed (not for a new category).
        Look = GroundLooks.Current;
        string drawn = $"{id}|{world.Date}|{world.Projects.Count}|{string.Join(",", club.Facilities.Select(f => $"{f.Key}{f.Level}"))}";
        if (drawn != _drawn || Drawing is null)
        {
            Drawing = GroundDrawing.Of(club, int.MinValue);
            _drawn = drawn;
        }

        int have = club.Facilities.Count(f => f.Level > 0);
        var building = world.Projects.Where(p => p.Club == id && p.Status == ProjectStatus.InProgress && p.Work == StadiumWork.Facility).ToList();
        var worth = FacilityEffects.Season(club, world.Competition(club.Competition));
        Tiles.Add(new StatTile("Facilities", $"{have} of {cat.Facilities.Count}", "At level 1 or more"));
        Tiles.Add(new StatTile("Upkeep a year", Format.Money(worth.Upkeep),
            $"{FacilityMaintenance.Describe(club.Maintenance).Name} care, paid monthly; {StadiumFacilities.StaffNeeded(club).ToString("N0", inv)} staff"));
        Tiles.Add(new StatTile("Worth a season", Format.Money(worth.Net),
            $"{Format.Money(worth.Income)} more income, {Format.Money(worth.Savings)} saved, less upkeep"));
        Tiles.Add(new StatTile("Being built", building.Count == 0 ? "None" : building.Count.ToString(inv),
            building.Count == 0 ? "Pick a facility to build its next level" : $"Next ready {Format.ShortDate(building.Min(p => p.End))}"));

        Effects.Clear();
        var sums = FacilityEffects.All(club);
        var later = new List<string>();
        foreach (var (channel, name) in Catalogue.Channels)
        {
            if (!sums.TryGetValue(channel, out double amount) || Math.Abs(amount) < 1e-9) continue;
            if (FacilityEffects.Live.Contains(channel)) Effects.Add(new FactRow(name, Explain(channel, amount)));
            else later.Add($"{name} {Points(amount)}");
        }
        Later = later.Count == 0 ? "" : $"Also built up for later updates: {string.Join(" · ", later)}.";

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
        foreach (var (key, name) in Catalogue.Categories)
        {
            if (only.Length > 0 && key != only) continue;
            var rows = new List<FacilityRow>();
            foreach (var def in cat.Facilities.Where(f => f.Category == key))
            {
                int level = StadiumFacilities.LevelOf(club, def.Key);
                var mine = club.Facilities.FirstOrDefault(f => f.Key == def.Key);
                var (next, _) = StadiumFacilities.Next(world, id, def.Key);
                var (status, kind) = StadiumFacilities.Building(world, id, def.Key) is { } p
                        ? (p.Section == FacilityMaintenance.Refurbishment ? $"Refurbishing, ready {Format.ShortDate(p.End)}" : $"Building, ready {Format.ShortDate(p.End)}", "info")
                    : mine is { Level: > 0 } && mine.Condition < FacilityMaintenance.WornOut ? ("Worn out", "bad")
                    : level >= def.MaxLevel ? ("Top level", "good")
                    : next is null ? ("Needs others first", "neutral")
                    : (level == 0 ? "Can be built" : "Can be upgraded", "neutral");
                string facilityKey = def.Key;
                var row = new FacilityRow(def.Key, def.Name, level, def.MaxLevel, level == 0 ? "" : def.Level(level).Name,
                    mine is null ? "" : $"{mine.Condition:0%}", status, kind)
                { Pick = new RelayCommand(() => Selected = Find(facilityKey)) };
                rows.Add(row);
                if (level > 0)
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
        Now = level == 0 ? "The ground doesn't have one yet."
            : $"Level {level} of {def.MaxLevel}: {def.Level(level).Name}. Condition {mine?.Condition ?? 1:0%}" +
              (mine?.Built is { } built ? $", finished {Format.ShortDate(built)}." : ".");
        NowGives = level == 0 ? "" : Gives(def.Level(level), null);
        DescribeCare(world, id, def, mine);

        var (next, why) = StadiumFacilities.Next(world, id, def.Key);
        NoNext = next is null ? why : null;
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
        await Act(new UpgradeFacility(row.Key));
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
