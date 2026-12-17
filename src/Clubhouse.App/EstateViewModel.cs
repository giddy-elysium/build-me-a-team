using System.Collections.ObjectModel;
using System.Globalization;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Estate;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Clubhouse.App;

/// <summary>How the estate map colours the land.</summary>
public enum EstateOverlay { Use, Ownership, Value }

/// <summary>A building on the map: a short name and the squares it covers.</summary>
public sealed record EstateBuildingMark(string Label, int X, int Y, int W, int H);

/// <summary>
/// A building being placed on the map: its footprint (which turns with R), why it can't go at a square (or null if it
/// can), and what to do when it is placed or the placing is called off.
/// </summary>
public sealed class BuildingGhost(string name, (int W, int H) size, Func<int, int, (int W, int H), string?> check, Action<int, int, bool> place, Action cancel)
{
    public string Name => name;
    public bool Turned { get; private set; }
    public (int W, int H) Size => Turned ? (size.H, size.W) : size;
    public string? Check(int x, int y) => check(x, y, Size);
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
/// industry, parks and open land, more built up in a city than in the country. Pick a plot to see what it is.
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

        var owned = new HashSet<int>();
        var forSale = map.Parcels.Where(p => p.ForSale).Select(p => p.Id).ToHashSet();
        var values = map.Parcels.ToDictionary(p => p.Id, p => LandValue.PerSquare(world, club, map, p));
        Tiles.Add(new StatTile("Setting", EstateMap.Name(map.Setting), SettingNote(map.Setting) + (map.HasRail ? "; a railway runs past" : "")));
        Tiles.Add(new StatTile("Land owned", $"{map.Ground.W * map.Ground.H} squares", "The ground itself"));
        Tiles.Add(new StatTile("For sale", forSale.Count.ToString(inv), $"Plots on the market, of {map.Parcels.Count}"));
        Tiles.Add(new StatTile("Land market", LandValue.Trend(world), $"Prices at {LandValue.Market(world):0%} of their average"));

        Drawing = new EstateDrawing(map, (EstateOverlay)(Overlay?.Value ?? 0), owned, forSale, values, [], _selected,
            (x, y) => Tip(map, x, y, owned, p => LandValue.Of(world, club, map, p)), Pick);

        PlotTitle = PlotNote = "";
        if (_selected is int sel && sel < map.Parcels.Count)
        {
            var p = map.Parcels[sel];
            PlotTitle = $"{EstateMap.Name(p.Use)}, {p.W}×{p.H} squares";
            Facts.Add(new FactRow("Size", $"{p.Area} squares ({p.W} by {p.H})"));
            Facts.Add(new FactRow("Value", $"{Format.Money(LandValue.Of(world, club, map, p))} ({Format.Money((long)values[p.Id])} a square)"));
            Facts.Add(new FactRow("From the ground", Distance(map.DistanceToGround(p))));
            Facts.Add(new FactRow("Road", map.HasRoad(p) ? "On a road" : "No road access"));
            Facts.Add(new FactRow("Status", Status(p, owned)));
            PlotNote = p.Protected ? "Protected land: it can be bought, but never built on." : "";
        }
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
