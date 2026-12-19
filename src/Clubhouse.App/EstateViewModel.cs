using System.Collections.ObjectModel;
using System.Globalization;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Estate;
using Clubhouse.Core.Infrastructure;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Clubhouse.App;

/// <summary>A plot on the market: what it is, its size, how far from the ground, the asking price, and a link to pick it.</summary>
public sealed record PlotRow(string Use, string Size, string Distance, string Asking, CommunityToolkit.Mvvm.Input.IRelayCommand Pick);

/// <summary>A building that can go on the club's land: what it is, costs and gives, and a command to start placing it.</summary>
public sealed record BuildingOption(string Key, string Name, string About, string Size, string Cost, string Upkeep, string Gives, string Needs,
                                    CommunityToolkit.Mvvm.Input.IRelayCommand Place);

/// <summary>A building the club has (or is building), with a command to knock it down.</summary>
public sealed record OwnedBuildingRow(string Name, string Status, string DemolishLabel, CommunityToolkit.Mvvm.Input.IRelayCommand? Demolish)
{
    public bool CanDemolish => Demolish is not null;
}

/// <summary>How the estate map colours the land.</summary>
public enum EstateOverlay { Use, Ownership, Value }

/// <summary>A building on the map: a short name and the squares it covers.</summary>
public sealed record EstateBuildingMark(string Label, int X, int Y, int W, int H);

/// <summary>
/// A building being placed on the map: its footprint (which turns with R), why it can't go at a square (or null if it
/// can), and what to do when it is placed or the placing is called off.
/// </summary>
public sealed class BuildingGhost(string name, (int W, int H) size, Func<int, int, bool, string?> check, Action<int, int, bool> place, Action cancel)
{
    public string Name => name;
    public bool Turned { get; private set; }
    public (int W, int H) Size => Turned ? (size.H, size.W) : size;
    public string? Check(int x, int y) => check(x, y, Turned);
    public void Rotate() => Turned = !Turned;
    public void Place(int x, int y) => place(x, y, Turned);
    public void Cancel() => cancel();
}

/// <summary>Everything the estate map draws, and what a click does.</summary>
/// <param name="Values">Each plot's value per square, for the value overlay.</param>
/// <param name="Tip">The tooltip for a square.</param>
/// <param name="Pick">Called with a plot's id when it is clicked.</param>
public sealed record EstateDrawing(EstateMap Map, EstateOverlay Overlay, IReadOnlySet<int> Owned, IReadOnlySet<int> ForSale,
                                   IReadOnlyDictionary<int, double> Values, IReadOnlyList<EstateBuildingMark> Buildings, int? Selected,
                                   Func<int, int, string> Tip, Action<int>? Pick, BuildingGhost? Ghost = null);

/// <summary>
/// Estate: the land round the ground, as a map. The ground sits in the middle; round it are streets, houses, shops,
/// industry, parks and open land, more built up in a city than in the country. Pick a plot to see what it is and what
/// it is worth, and make an offer for one that is for sale; the plots on the market are listed under the map.
/// </summary>
public sealed partial class EstateViewModel(ShellViewModel shell) : ActionPage(shell)
{
    World? _world;
    int? _selected;

    public override string Title => "Estate";

    public ObservableCollection<StatTile> Tiles { get; } = [];
    public ObservableCollection<FactRow> Facts { get; } = [];
    [ObservableProperty] public partial string? Empty { get; set; }
    [ObservableProperty] public partial EstateDrawing? Drawing { get; set; }
    public IReadOnlyList<Choice> Overlays { get; } =
    [
        new((int)EstateOverlay.Use, "Land use"), new((int)EstateOverlay.Ownership, "Ownership"), new((int)EstateOverlay.Value, "Value"),
    ];
    [ObservableProperty] public partial Choice? Overlay { get; set; }
    [ObservableProperty] public partial string PlotTitle { get; set; } = "";
    [ObservableProperty] public partial string PlotNote { get; set; } = "";
    public bool HasPlot => _selected is not null;

    // Buying the chosen plot.
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanOffer))] public partial bool ForSaleNow { get; set; }
    [ObservableProperty] public partial string SaleNote { get; set; } = "";
    [ObservableProperty] public partial string SaleKind { get; set; } = "neutral";
    /// <summary>Offers as shares of the asking price.</summary>
    public ObservableCollection<Choice> Offers { get; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanOffer))] public partial Choice? Offer { get; set; }
    public bool CanOffer => ForSaleNow && Offer is not null;
    /// <summary>The plots on the market, nearest the ground first.</summary>
    public ObservableCollection<PlotRow> Market { get; } = [];

    // Buildings on the club's land.
    public ObservableCollection<BuildingOption> BuildingOptions { get; } = [];
    public ObservableCollection<OwnedBuildingRow> Buildings { get; } = [];
    /// <summary>The building being placed, or null.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsPlacing))] public partial BuildingGhost? Placing { get; set; }
    public bool IsPlacing => Placing is not null;
    /// <summary>When the building work starts and how it is paid for.</summary>
    public ProjectTermsChoice Terms => Shell.ProjectTerms;
    [ObservableProperty] public partial string PlacingNote { get; set; } = "";

    partial void OnOverlayChanged(Choice? value)
    {
        if (_world is { } w) Refresh(w);
    }

    void Pick(int id)
    {
        _selected = id;
        OnPropertyChanged(nameof(HasPlot));
        if (_world is { } w) Refresh(w);
    }

    public override void Refresh(World world)
    {
        _world = world;
        Tiles.Clear();
        Facts.Clear();
        if (world.Career?.Club is not { } id)
        {
            Empty = "You are not managing a club.";
            Drawing = null;
            return;
        }
        Empty = null;
        var club = world.Club(id);
        var map = EstateMap.Of(world, club);
        var inv = CultureInfo.InvariantCulture;
        Overlay ??= Overlays[0];

        var owned = club.Land.Select(l => l.Parcel).ToHashSet();
        var forSale = map.Parcels.Where(p => p.ForSale && !owned.Contains(p.Id)).Select(p => p.Id).ToHashSet();
        var values = map.Parcels.ToDictionary(p => p.Id, p => LandValue.PerSquare(world, club, map, p));
        Tiles.Add(new StatTile("Setting", EstateMap.Name(map.Setting), SettingNote(map.Setting) + (map.HasRail ? "; a railway runs past" : "")));
        int squares = map.Ground.W * map.Ground.H + club.Land.Sum(l => map.Parcels[l.Parcel].Area);
        Tiles.Add(new StatTile("Land owned", $"{squares} squares", club.Land.Count == 0 ? "The ground itself"
            : $"The ground and {club.Land.Count} plots, worth {Format.Money(LandDeals.Value(world, club))}"));
        Tiles.Add(new StatTile("For sale", forSale.Count.ToString(inv), $"Plots on the market, of {map.Parcels.Count}"));
        Tiles.Add(new StatTile("Land market", LandValue.Trend(world), $"Prices at {LandValue.Market(world):0%} of their average"));

        var marks = new List<EstateBuildingMark>();
        foreach (var b in club.Buildings)
            if (Catalogue.Current.FindBuilding(b.Key) is { } bdef)
            {
                var (bw, bh) = EstateBuildings.Size(bdef, b.Turned);
                marks.Add(new EstateBuildingMark(bdef.Label, b.X, b.Y, bw, bh));
            }
        foreach (var (_, bdef, bx, by, turned) in EstateBuildings.Building(world, id))
        {
            var (bw, bh) = EstateBuildings.Size(bdef, turned);
            marks.Add(new EstateBuildingMark(bdef.Label + "…", bx, by, bw, bh));
        }
        Drawing = new EstateDrawing(map, (EstateOverlay)(Overlay?.Value ?? 0), owned, forSale, values, marks, _selected,
            (x, y) => Tip(map, x, y, owned, p => LandValue.Of(world, club, map, p)), Pick, Placing);
        DescribeBuildings(world, club);

        Market.Clear();
        foreach (var p in map.Parcels.Where(p => forSale.Contains(p.Id)).OrderBy(map.DistanceToGround).ThenBy(p => p.Id).Take(12))
        {
            int pid = p.Id;
            Market.Add(new PlotRow(EstateMap.Name(p.Use), $"{p.Area} squares", Distance(map.DistanceToGround(p)),
                Format.Money(LandValue.Asking(world, club, map, p)), new CommunityToolkit.Mvvm.Input.RelayCommand(() => Pick(pid))));
        }

        PlotTitle = PlotNote = SaleNote = "";
        ForSaleNow = false;
        if (_selected is int sel && sel < map.Parcels.Count)
        {
            var p = map.Parcels[sel];
            PlotTitle = $"{EstateMap.Name(p.Use)}, {p.W}×{p.H} squares";
            Facts.Add(new FactRow("Size", $"{p.Area} squares ({p.W} by {p.H})"));
            Facts.Add(new FactRow("Value", $"{Format.Money(LandValue.Of(world, club, map, p))} ({Format.Money((long)values[p.Id])} a square)"));
            Facts.Add(new FactRow("From the ground", Distance(map.DistanceToGround(p))));
            Facts.Add(new FactRow("Road", map.HasRoad(p) ? "On a road" : "No road access"));
            Facts.Add(new FactRow("Status", Status(p, owned)));
            PlotNote = p.Protected ? "Protected land: it isn't for sale and can't be built on." : "";
            DescribeSale(world, club, map, p);
        }
    }

    /// <summary>The asking price, the offers to choose from, and whether the board must agree.</summary>
    void DescribeSale(World world, Club club, EstateMap map, Parcel p)
    {
        string? why = LandDeals.CantBuy(world, club, p);
        if (why is not null)
        {
            SaleNote = LandDeals.Owns(club, p.Id) ? $"Bought for {Format.Money(club.Land.First(l => l.Parcel == p.Id).Price)}." : why;
            SaleKind = LandDeals.Owns(club, p.Id) ? "good" : "neutral";
            Offers.Clear();
            Offer = null;
            return;
        }
        ForSaleNow = true;
        long asking = LandValue.Asking(world, club, map, p);
        int keep = Offer?.Value ?? 100;
        Offers.Clear();
        foreach (int share in new[] { 100, 95, 90, 85 })
        {
            long amount = (long)Math.Round(asking * share / 100.0 / 1000) * 1000;
            Offers.Add(new Choice(share, share == 100 ? $"The asking price, {Format.Money(amount)}" : $"{share}% of it, {Format.Money(amount)}"));
        }
        Offer = Offers.FirstOrDefault(o => o.Value == keep) ?? Offers[0];
        long authority = Clubhouse.Core.Clubs.Stadium.Authority(world.Tier(club.Id));
        if (asking > club.Balance) (SaleNote, SaleKind) = ($"The club has {Format.Money(club.Balance)}, not enough to pay the asking price.", "bad");
        else if (asking <= authority) (SaleNote, SaleKind) = ($"Asking {Format.Money(asking)}, within your authority of {Format.Money(authority)}. Offer less and the seller may say no, and won't talk again for {LandDeals.CoolingOffDays} days.", "good");
        else
        {
            var (ok, reason) = Clubhouse.Core.Clubs.Stadium.BoardDecision(world, club.Id, asking);
            (SaleNote, SaleKind) = ($"Asking {Format.Money(asking)}: above your {Format.Money(authority)} authority, so the board decides. {reason}", ok ? "warn" : "bad");
        }
    }

    /// <summary>The buildings that can go up, and those the club has.</summary>
    void DescribeBuildings(World world, Club club)
    {
        BuildingOptions.Clear();
        foreach (var def in Catalogue.Current.Buildings)
        {
            var d = def;
            string needs = string.Join("; ", new[]
            {
                def.NeedsRoad ? "a road next to it" : null,
                def.NearGround > 0 ? $"within {def.NearGround} squares of the ground" : null,
            }.Where(s => s is not null));
            BuildingOptions.Add(new BuildingOption(def.Key, def.Name, def.About, $"{def.W}×{def.H} squares", Format.Money(def.Cost),
                $"{Format.Money(def.Upkeep)} a year", Gives(def), needs.Length == 0 ? "Any of the club's land" : "Needs " + needs,
                new CommunityToolkit.Mvvm.Input.RelayCommand(() => StartPlacing(d))));
        }
        Buildings.Clear();
        foreach (var b in club.Buildings)
            if (Catalogue.Current.FindBuilding(b.Key) is { } def)
            {
                int bx = b.X, by = b.Y;
                Buildings.Add(new OwnedBuildingRow(def.Name, $"Open since {Format.ShortDate(b.Built)}",
                    $"Knock down: {Format.Money(EstateBuildings.DemolitionCost(def))}",
                    new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(() => Act(new Clubhouse.Core.Sessions.Demolish(bx, by)))));
            }
        foreach (var (p, def, _, _, _) in EstateBuildings.Building(world, club.Id))
            Buildings.Add(new OwnedBuildingRow(def.Name, p.Status == ProjectStatus.Scheduled
                ? $"Planned, starts {Format.ShortDate(p.Start)}" : $"Being built, ready {Format.ShortDate(p.End)}", "", null));
    }

    /// <summary>"Retail +12 · Crowds +2", with effects that wait for later updates marked.</summary>
    static string Gives(BuildingDef def) => string.Join(" · ", def.Gives.Select(e =>
    {
        string name = Catalogue.Channels.FirstOrDefault(c => c.Key == e.Channel).Name ?? e.Channel;
        string text = $"{name} {(e.Amount * 100).ToString("+0.#;−0.#", CultureInfo.InvariantCulture)}";
        return Clubhouse.Core.Clubs.FacilityEffects.Live.Contains(e.Channel) ? text : $"{text} (later)";
    }));

    /// <summary>Start placing a building: its footprint follows the pointer on the map until it is placed or called off.</summary>
    void StartPlacing(BuildingDef def)
    {
        if (_world is not { } world || world.Career?.Club is not { } id) return;
        Placing = new BuildingGhost(def.Name, (def.W, def.H),
            (x, y, turned) => EstateBuildings.CantPlace(world, world.Club(id), def, x, y, turned),
            (x, y, turned) => _ = PlaceAt(def, x, y, turned),
            () => { Placing = null; if (_world is { } w) Refresh(w); });
        PlacingNote = $"Placing the {def.Name.ToLowerInvariant()}: green where it can go, red where it can't. R turns it; Esc calls it off.";
        Refresh(world);
    }

    async Task PlaceAt(BuildingDef def, int x, int y, bool turned)
    {
        if (_world is not { } world || world.Career?.Club is not { } id) return;
        if (EstateBuildings.CantPlace(world, world.Club(id), def, x, y, turned) is { } why)
        {
            Feedback = why;
            FeedbackKind = "bad";
            return;
        }
        Placing = null;
        await Act(new Clubhouse.Core.Sessions.BuildOnEstate(def.Key, x, y, turned, Shell.ProjectTerms.StartOn, Shell.ProjectTerms.Staged, Shell.ProjectTerms.Propose));
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    void CancelPlacing()
    {
        Placing = null;
        if (_world is { } w) Refresh(w);
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    async Task Buy()
    {
        if (_world is not { } world || _selected is not int sel || Offer is not { } offer || world.Career?.Club is not { } id) return;
        var club = world.Club(id);
        var map = EstateMap.Of(world, club);
        long amount = (long)Math.Round(LandValue.Asking(world, club, map, map.Parcels[sel]) * offer.Value / 100.0 / 1000) * 1000;
        await Act(new Clubhouse.Core.Sessions.BuyLand(sel, amount));
    }

    static string SettingNote(Setting s) => s switch
    {
        Setting.City => "Built up: dear land, little of it free",
        Setting.Town => "A town: some land to buy near the ground",
        Setting.NewTown => "Room to grow: open land near the ground",
        _ => "The country: cheap land, few neighbours",
    };

    static string Distance(int squares) => squares <= 1 ? "Next to the ground" : $"{squares} squares away";

    static string Status(Parcel p, IReadOnlySet<int> owned)
        => owned.Contains(p.Id) ? "The club's" : p.ForSale ? "For sale" : p.Protected ? "Not for sale (protected)" : "Not for sale";

    static string Tip(EstateMap map, int x, int y, IReadOnlySet<int> owned, Func<Parcel, long> value)
    {
        var t = map[x, y];
        if (map.ParcelAt(x, y) is not { } p) return EstateMap.Name(t.Use);
        return $"{EstateMap.Name(p.Use)}, {p.Area} squares · {Status(p, owned).ToLowerInvariant()} · {Distance(map.DistanceToGround(p)).ToLowerInvariant()} · {Format.Money(value(p))}";
    }
}
