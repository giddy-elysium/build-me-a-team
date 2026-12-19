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
/// <param name="Trades">What it sells and to whom, for a building that trades; empty otherwise.</param>
public sealed record BuildingOption(string Key, string Name, string About, string Size, string Cost, string Upkeep, string Gives, string Needs,
                                    CommunityToolkit.Mvvm.Input.IRelayCommand Place, string Trades = "")
{
    public bool HasGives => Gives.Length > 0;
    public bool HasTrades => Trades.Length > 0;
    /// <summary>Its catalogue category key (commercial, supporters, sustainability, football, community).</summary>
    public string Category { get; init; } = "";
    /// <summary>What it can be upgraded to, in words; empty if nothing.</summary>
    public string Chain { get; init; } = "";
    public bool HasChain => Chain.Length > 0;
}

/// <summary>A building the club has (or is building), with a command to knock it down.</summary>
/// <param name="Trade">For a building that trades: a year's takings, costs and what it makes or loses; empty otherwise.</param>
/// <param name="TradeKind">"good" if it makes money, "bad" if it runs at a loss.</param>
public sealed record OwnedBuildingRow(string Name, string Status, string DemolishLabel, CommunityToolkit.Mvvm.Input.IRelayCommand? Demolish,
                                      string Trade = "", string TradeKind = "neutral")
{
    public bool CanDemolish => Demolish is not null;
    public bool HasTrade => Trade.Length > 0;
    /// <summary>"Upgrade: £900,000", when it can be upgraded now.</summary>
    public string UpgradeLabel { get; init; } = "";
    public CommunityToolkit.Mvvm.Input.IRelayCommand? Upgrade { get; init; }
    public bool CanUpgrade => Upgrade is not null;
    /// <summary>What the upgrade makes of it, costs and would earn.</summary>
    public string UpgradeNote { get; init; } = "";
    public bool HasUpgradeNote => UpgradeNote.Length > 0;
}

/// <summary>How the estate map colours the land.</summary>
public enum EstateOverlay { Use, Ownership, Value }

/// <summary>A building on the map: a short name and the squares it covers.</summary>
public sealed record EstateBuildingMark(string Label, int X, int Y, int W, int H);

/// <summary>
/// A building being placed on the map: its footprint (which turns with R), why it can't go at a square (or null if it
/// can), and what to do when it is placed or the placing is called off.
/// </summary>
public sealed class BuildingGhost(string name, (int W, int H) size, Func<int, int, bool, string?> check, Action<int, int, bool> place, Action cancel,
                                  Func<int, int, bool, string?>? note = null)
{
    public string Name => name;
    public bool Turned { get; private set; }
    public (int W, int H) Size => Turned ? (size.H, size.W) : size;
    public string? Check(int x, int y) => check(x, y, Turned);
    /// <summary>The pointer's tooltip at a square: why it can't go there, or what it would do there.</summary>
    public string Tip(int x, int y) => Check(x, y) ?? $"Place the {name.ToLowerInvariant()} here" + (note?.Invoke(x, y, Turned) is { } n ? $": {n}" : "");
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
                // a building being upgraded is drawn as itself, marked as work under way
                marks.Add(new EstateBuildingMark(bdef.Label + (EstateBuildings.Upgrading(world, id, b) is null ? "" : "…"), b.X, b.Y, bw, bh));
            }
        foreach (var (_, bdef, bx, by, turned) in EstateBuildings.Building(world, id))
        {
            if (bdef.UpgradeOf is not null) continue;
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
        int tier = world.Tier(club.Id);
        // upgrades aren't built from scratch: they are offered on the building they upgrade
        var order = Catalogue.BuildingCategories.Select(c => c.Key).ToList();
        foreach (var def in Catalogue.Current.Buildings.Where(b => b.UpgradeOf is null).OrderBy(b => order.IndexOf(b.Category)))
        {
            var d = def;
            string needs = string.Join("; ", new[]
            {
                def.NeedsRoad ? "a road next to it" : null,
                def.NearGround > 0 ? $"within {def.NearGround} squares of the ground" : null,
            }.Where(s => s is not null));
            string category = Catalogue.BuildingCategories.FirstOrDefault(c => c.Key == def.Category).Name ?? def.Category;
            BuildingOptions.Add(new BuildingOption(def.Key, def.Name, def.About, $"{category} · {def.W}×{def.H} squares", Format.Money(def.Cost),
                $"{Format.Money(def.Upkeep)} a year", Gives(def), needs.Length == 0 ? "Any of the club's land" : "Needs " + needs,
                new CommunityToolkit.Mvvm.Input.RelayCommand(() => StartPlacing(d)), Trades(def, tier))
            {
                Category = def.Category,
                Chain = Chain(def),
            });
        }
        Buildings.Clear();
        var trade = EstateRevenue.All(world, club).ToDictionary(t => (object)t.Building, t => t.Trade, ReferenceEqualityComparer.Instance);
        foreach (var b in club.Buildings)
            if (Catalogue.Current.FindBuilding(b.Key) is { } def)
            {
                int bx = b.X, by = b.Y;
                var t = trade.GetValueOrDefault(b);
                var upgrading = EstateBuildings.Upgrading(world, club.Id, b);
                var (why, _, to) = EstateBuildings.CantUpgrade(world, club, bx, by);
                string upgradeNote = "";
                if (to is not null && upgrading is null)
                {
                    var after = EstateRevenue.Upgraded(world, club, b, to);
                    upgradeNote = $"Upgrade to a {to.Name.ToLowerInvariant()}: {Format.Money(to.Cost)}, {to.Days} days; upkeep {Format.Money(to.Upkeep)} a year"
                                  + (after is null ? "." : $"; would take {Format.Money(after.Income)} a year at today's demand, {Format.Money(after.Net)} after costs.");
                }
                Buildings.Add(new OwnedBuildingRow(def.Name,
                    upgrading is null ? $"Open since {Format.ShortDate(b.Built)}"
                    : upgrading.Status == ProjectStatus.Scheduled ? $"Open; planned to become a {Catalogue.Current.FindBuilding(upgrading.Facility!)?.Name.ToLowerInvariant()} from {Format.ShortDate(upgrading.Start)}"
                    : $"Open while it becomes a {Catalogue.Current.FindBuilding(upgrading.Facility!)?.Name.ToLowerInvariant()}, ready {Format.ShortDate(upgrading.End)}",
                    $"Knock down: {Format.Money(EstateBuildings.DemolitionCost(def))}",
                    upgrading is not null ? null : new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(() => Act(new Clubhouse.Core.Sessions.Demolish(bx, by))),
                    t is null ? "" : TradeText(t), t is null ? "neutral" : t.AtALoss ? "bad" : "good")
                {
                    UpgradeLabel = to is null || why is not null ? "" : $"Upgrade: {Format.Money(to.Cost)}",
                    Upgrade = to is null || why is not null ? null
                        : new CommunityToolkit.Mvvm.Input.AsyncRelayCommand(() => Act(new Clubhouse.Core.Sessions.UpgradeOnEstate(bx, by, Shell.ProjectTerms.StartOn, Shell.ProjectTerms.Staged))),
                    UpgradeNote = upgradeNote,
                });
            }
        foreach (var (p, def, _, _, _) in EstateBuildings.Building(world, club.Id).Where(p => p.Def.UpgradeOf is null))
            Buildings.Add(new OwnedBuildingRow(def.Name, p.Status == ProjectStatus.Scheduled
                ? $"Planned, starts {Format.ShortDate(p.Start)}" : $"Being built, ready {Format.ShortDate(p.End)}", "", null));
    }

    /// <summary>"Upgrades to: megastore", or "Upgrades to: four-star hotel, then five-star hotel"; empty if it doesn't.</summary>
    static string Chain(BuildingDef def)
    {
        var steps = new List<string>();
        for (var next = Catalogue.Current.UpgradeTo(def.Key); next is not null && steps.Count < 8; next = Catalogue.Current.UpgradeTo(next.Key))
            steps.Add(next.Name.ToLowerInvariant());
        return steps.Count == 0 ? "" : "Upgrades to: " + string.Join(", then ", steps);
    }

    /// <summary>"Trades: 60 rooms, 16 staff (£416,000 a year). Hotel rooms: busier with reputation and crowds, and in a city."</summary>
    static string Trades(BuildingDef def, int tier)
    {
        if (def.Revenue is not { } r || !EstateRevenue.Markets.TryGetValue(r.Market, out var m)) return "";
        var drivers = new List<string>();
        if (m.Reputation >= 0.3) drivers.Add("reputation");
        if (m.Crowds >= 0.3) drivers.Add("crowds");
        string busier = drivers.Count == 0 ? "busier in a city than in the country" : $"busier with {string.Join(" and ", drivers)}, and in a city";
        return $"Trades: {r.Capacity:N0} {r.Unit}" + (r.Staff > 0 ? $", {r.Staff} staff ({Format.Money(r.Staff * EstateRevenue.StaffWage(tier))} a year)" : "")
               + $". {m.Name}: {busier}. Each one more in the town does less trade.";
    }

    /// <summary>"Takes £1.2m a year, 64% full; costs £900k with staff and upkeep: £300k profit".</summary>
    public static string TradeText(EstateRevenue.Trading t)
        => $"Takes {Format.Money(t.Income)} a year, {t.Occupancy:0%} full; costs {Format.Money(t.Costs + t.Upkeep)} with staff and upkeep: "
           + (t.AtALoss ? $"{Format.Money(-t.Net)} loss" : $"{Format.Money(t.Net)} profit");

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
            () => { Placing = null; if (_world is { } w) Refresh(w); },
            def.Revenue is null ? null : (x, y, turned) => EstateRevenue.Estimate(world, world.Club(id), def, x, y, turned) is { } t
                ? $"about {Format.Money(t.Income)} a year at today's demand, {Format.Money(t.Net)} after costs" : null);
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
        await Act(new Clubhouse.Core.Sessions.BuildOnEstate(def.Key, x, y, turned, Shell.ProjectTerms.StartOn, Shell.ProjectTerms.Staged));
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
