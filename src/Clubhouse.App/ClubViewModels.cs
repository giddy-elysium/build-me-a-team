using System.Collections.ObjectModel;
using Clubhouse.Core.Boards;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Sessions;
using Clubhouse.Core.Simulation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StadiumRules = Clubhouse.Core.Clubs.Stadium;

namespace Clubhouse.App;

/// <summary>A sum of money in one category: income is positive, spending negative.</summary>
public sealed record MoneyRow(string Name, long Amount)
{
    public string Text => Format.Money(Amount);
    public bool Income => Amount >= 0;
}

/// <summary>One posting on the club's account.</summary>
public sealed record TxnRow(string Date, string Category, long Amount)
{
    public string Text => Format.Money(Amount);
    public bool Income => Amount >= 0;
}

/// <summary>Finances: the balance, budgets and wage bill, and the season's income and spending by category.</summary>
public sealed partial class FinancesViewModel : PageViewModel
{
    World? _world;

    public override string Title => "Finances";
    public override IReadOnlyList<string> SubTabs { get; } = ["This season", "Transactions"];
    public bool ShowSummary => SelectedSubTab == 0;
    public bool ShowTransactions => SelectedSubTab == 1;

    public ObservableCollection<StatTile> Tiles { get; } = [];
    public ObservableCollection<MoneyRow> Income { get; } = [];
    public ObservableCollection<MoneyRow> Spending { get; } = [];
    public ObservableCollection<MoneyRow> Wages { get; } = [];
    public ObservableCollection<TxnRow> Transactions { get; } = [];
    [ObservableProperty] public partial string? Empty { get; set; }
    [ObservableProperty] public partial string Net { get; set; } = "";
    [ObservableProperty] public partial string SeasonTitle { get; set; } = "";

    protected override void SubTabChanged(int value)
    {
        OnPropertyChanged(nameof(ShowSummary));
        OnPropertyChanged(nameof(ShowTransactions));
    }

    public static string CategoryName(FinanceCategory c) => c switch
    {
        FinanceCategory.GateReceipts => "Gate receipts",
        FinanceCategory.CentralDistribution => "TV and central money",
        FinanceCategory.MeritPayment => "Prize money",
        FinanceCategory.Commercial => "Commercial",
        FinanceCategory.PlayerWages => "Player wages",
        FinanceCategory.StaffWages => "Staff wages",
        FinanceCategory.TransferFee => "Transfer fees",
        FinanceCategory.Construction => "Building work",
        FinanceCategory.Maintenance => "Ground maintenance",
        FinanceCategory.Severance => "Severance",
        FinanceCategory.SigningOn => "Agents and signing-on",
        FinanceCategory.MatchdaySpending => "Match-day spending",
        FinanceCategory.FacilityUpkeep => "Facility upkeep",
        FinanceCategory.Fines => "League fines",
        FinanceCategory.LandPurchase => "Land",
        FinanceCategory.EstateIncome => "Estate businesses",
        FinanceCategory.EstateCosts => "Running the estate businesses",
        _ => "Running costs",
    };

    public override void Refresh(World world)
    {
        _world = world;
        Tiles.Clear();
        Income.Clear();
        Spending.Clear();
        Wages.Clear();
        Transactions.Clear();
        if (world.Career?.Club is not { } id)
        {
            Empty = "You are not managing a club.";
            Net = "";
            SeasonTitle = "";
            return;
        }
        Empty = null;
        var club = world.Club(id);
        var comp = world.Competition(club.Competition);
        long bill = Economics.WeeklyWageBill(world, id);
        Tiles.Add(new StatTile("Balance", Format.Money(club.Balance), "In the bank", club.Balance < 0 ? "In debt" : null, club.Balance < 0 ? "bad" : "neutral"));
        Tiles.Add(new StatTile("Transfer budget", Format.Money(club.TransferBudget), "Left to spend on fees"));
        Tiles.Add(new StatTile("Wages a week", Format.Money(bill), $"Budget {Format.Money(club.WageBudget)}",
                               bill > club.WageBudget ? "Over budget" : "Within budget", bill > club.WageBudget ? "bad" : "good"));
        Tiles.Add(new StatTile("Expected revenue", Format.Money(Economics.ProjectedSeasonRevenue(club, comp)), "This season: gates, TV and commercial"));

        var from = new DateOnly(world.SeasonYear, 7, 1);
        SeasonTitle = $"Season {world.SeasonYear}/{(world.SeasonYear + 1) % 100:00} so far";
        var sums = new Dictionary<FinanceCategory, long>();
        foreach (var t in world.Finance)
            if (t.Club == id && t.Date >= from) sums[t.Category] = sums.GetValueOrDefault(t.Category) + t.Amount;
        foreach (var (cat, amount) in sums.OrderByDescending(kv => Math.Abs(kv.Value)))
            (amount >= 0 ? Income : Spending).Add(new MoneyRow(CategoryName(cat), amount));
        long net = sums.Values.Sum();
        Net = $"{(net >= 0 ? "Profit" : "Loss")} so far: {Format.Money(net)}";

        Wages.Add(new MoneyRow("Players", -Economics.PlayerWageBill(world, id)));
        Wages.Add(new MoneyRow("Staff and manager", -Economics.StaffWageBill(world, id)));

        for (int i = world.Finance.Count - 1; i >= 0 && Transactions.Count < 300; i--)
        {
            var t = world.Finance[i];
            if (t.Club == id) Transactions.Add(new TxnRow(Format.ShortDate(t.Date), CategoryName(t.Category), t.Amount));
        }
    }
}

/// <summary>A part of the ground (a side or a corner): its seats, roof, tiers and atmosphere, as a cell of the ground plan.</summary>
public sealed record StandRow(string Name, int Capacity, string Status, string StatusKind, string Condition)
{
    public string CapacityText => Capacity.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
    public int Side { get; init; }
    public bool IsCorner { get; init; }
    public bool IsBuilt { get; init; } = true;
    public bool Roof { get; init; }
    public int Tiers { get; init; } = 1;
    /// <summary>Building or closed: worth showing on the plan.</summary>
    public bool ShowStatus => StatusKind == "warn";
    /// <summary>0..100.</summary>
    public double Atmosphere { get; init; }
    /// <summary>The seating by kind, largest first: "Seated 5,200 · Terrace 2,000 · Premium seats 400".</summary>
    public string Seating { get; init; } = "";
    public bool IsSelected { get; init; }
    public IRelayCommand? Pick { get; init; }
    /// <summary>"Roof · 2 tiers", or "No roof".</summary>
    public string Features => !IsBuilt ? "Nothing built" : string.Join(" · ", new[] { Roof ? "Roof" : "No roof", Tiers > 1 ? $"{Tiers} tiers" : null }.OfType<string>());
}

/// <summary>A building project: in progress, finished or turned down by the board.</summary>
public sealed record ProjectRow(string Stand, string Seats, string Cost, string Dates, string Status, string StatusKind)
{
    /// <summary>A description with a capital letter, for a table cell.</summary>
    public static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>A project's status, in words.</summary>
    public static string TextOf(ProjectStatus status) => status switch
    {
        ProjectStatus.InProgress => "Under way",
        ProjectStatus.Complete => "Finished",
        ProjectStatus.Scheduled => "Planned",
        ProjectStatus.Cancelled => "Cancelled",
        ProjectStatus.Proposed => "Proposed",
        _ => "Board said no",
    };

    /// <summary>A project's status, as a badge kind.</summary>
    public static string KindOf(ProjectStatus status) => status switch
    {
        ProjectStatus.InProgress or ProjectStatus.Scheduled => "info",
        ProjectStatus.Complete => "good",
        ProjectStatus.Cancelled or ProjectStatus.Proposed => "neutral",
        _ => "bad",
    };
}

/// <summary>
/// Stadium: the ground plan (four stands and four corners around the pitch), attendances, building work, and a quote
/// for whatever can be built on the part of the ground you pick: more seats, a second tier, a roof or a corner.
/// </summary>
public sealed partial class StadiumViewModel(ShellViewModel shell) : ActionPage(shell)
{
    World? _world;
    bool _refreshing;

    public override string Title => "Stadium";
    /// <summary>The ground plan: as it is, with the work being quoted, or with the work under way finished.</summary>
    public override IReadOnlyList<string> SubTabs => ["Now", "Proposed", "Building"];
    public ObservableCollection<StandRow> Stands { get; } = [];
    /// <summary>The ground from above, for the drawn plan.</summary>
    [ObservableProperty] public partial GroundDrawing? Drawing { get; set; }
    /// <summary>What the quoted work does to the ground: capacity and atmosphere before and after.</summary>
    [ObservableProperty] public partial string Preview { get; set; } = "";
    /// <summary>What the plan says it shows, under the drawing.</summary>
    [ObservableProperty] public partial string DrawingNote { get; set; } = "";
    /// <summary>The ways the ground can be drawn (value: the <see cref="GroundLook"/>).</summary>
    public IReadOnlyList<Choice> Looks { get; } = LookChoices;
    static readonly IReadOnlyList<Choice> LookChoices = [.. GroundLooks.All.Select(l => new Choice((int)l.Look, l.Name, l.Hint))];
    /// <summary>How the ground is drawn; the choice holds for every career.</summary>
    [ObservableProperty] public partial GroundLook Look { get; set; } = GroundLooks.Current;
    [ObservableProperty] public partial Choice? LookChoice { get; set; } = LookChoices.First(c => c.Value == (int)GroundLooks.Current);

    partial void OnLookChoiceChanged(Choice? value)
    {
        if (value is null) return;
        Look = (GroundLook)value.Value;
        GroundLooks.Current = Look;
    }
    StadiumRules.Quote? _quote;
    public ObservableCollection<ProjectRow> Projects { get; } = [];
    public ObservableCollection<StatTile> Tiles { get; } = [];
    /// <summary>Every part of the ground, sides first.</summary>
    public ObservableCollection<Choice> Sides { get; } = [];
    /// <summary>What can be built on the chosen part.</summary>
    public ObservableCollection<Choice> Works { get; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanBuild), nameof(CanPlan), nameof(CanOrder))] public partial string? Empty { get; set; }
    [ObservableProperty] public partial Choice? Side { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsExpand))] public partial Choice? Work { get; set; }
    [ObservableProperty] public partial decimal Seats { get; set; } = 2_000;
    /// <summary>The kinds of seating an expansion can add (value: index in the catalogue).</summary>
    public ObservableCollection<Choice> SectionKinds { get; } = [];
    [ObservableProperty] public partial Choice? SectionKind { get; set; }
    [ObservableProperty] public partial decimal MinSeats { get; set; } = 500;
    [ObservableProperty] public partial decimal MaxSeats { get; set; } = 20_000;
    string SectionKey => SectionKind is { } k ? Clubhouse.Core.Infrastructure.Catalogue.Current.StandSections[k.Value].Key : "seated";
    [ObservableProperty] public partial string Quote { get; set; } = "";
    /// <summary>Whether the board has to agree, and what it would say.</summary>
    [ObservableProperty] public partial string Approval { get; set; } = "";
    [ObservableProperty] public partial string ApprovalKind { get; set; } = "neutral";
    /// <summary>Why nothing more can be built on the chosen part, or null.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanBuild), nameof(CanPlan), nameof(CanOrder))] public partial string? NoWork { get; set; }
    /// <summary>Why no project can start now (one is under way), or null.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanBuild), nameof(CanOrder))] public partial string? Busy { get; set; }
    public bool CanBuild => Busy is null && Empty is null && NoWork is null;
    /// <summary>Work can be chosen and quoted: while other ground work is under way it can still be proposed.</summary>
    public bool CanPlan => Empty is null && NoWork is null;
    /// <summary>The button can be pressed: to order the work, or to propose it for the masterplan.</summary>
    public bool CanOrder => CanBuild || (CanPlan && Shell.ProjectTerms.Propose);
    public string OrderText => Shell.ProjectTerms.Propose ? "Add to the masterplan" : "Order the work";
    bool _watching;

    /// <summary>Follow the shared terms, so the button follows the propose-only box.</summary>
    void Watch()
    {
        if (_watching) return;
        _watching = true;
        Shell.ProjectTerms.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ProjectTermsChoice.Propose)) return;
            OnPropertyChanged(nameof(CanOrder));
            OnPropertyChanged(nameof(OrderText));
        };
    }
    public bool IsExpand => (StadiumWork?)Work?.Value == StadiumWork.Expand;

    // The ground plan, one cell per part.
    [ObservableProperty] public partial StandRow? North { get; set; }
    [ObservableProperty] public partial StandRow? East { get; set; }
    [ObservableProperty] public partial StandRow? South { get; set; }
    [ObservableProperty] public partial StandRow? West { get; set; }
    [ObservableProperty] public partial StandRow? NorthEast { get; set; }
    [ObservableProperty] public partial StandRow? SouthEast { get; set; }
    [ObservableProperty] public partial StandRow? SouthWest { get; set; }
    [ObservableProperty] public partial StandRow? NorthWest { get; set; }

    partial void OnSideChanged(Choice? value)
    {
        if (_refreshing) return;
        Plan();
        Ground();
    }

    protected override void SubTabChanged(int value)
    {
        base.SubTabChanged(value);
        Draw();
    }

    partial void OnWorkChanged(Choice? value) => Price();
    partial void OnSeatsChanged(decimal value) => Price();

    partial void OnSectionKindChanged(Choice? value)
    {
        var (min, max) = StadiumRules.ExpansionLimits(SectionKey);
        (MinSeats, MaxSeats) = (min, max);
        Seats = Math.Clamp(Seats, min, max);
        Price();
    }

    public override void Refresh(World world)
    {
        _world = world;
        Watch();
        _refreshing = true;
        Projects.Clear();
        Tiles.Clear();
        if (world.Career?.Club is not { } id)
        {
            Stands.Clear();
            Empty = "You are not managing a club.";
            OnPropertyChanged(nameof(CanBuild));
            _refreshing = false;
            return;
        }
        Empty = null;
        var club = world.Club(id);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (SectionKinds.Count == 0)
        {
            var kinds = Clubhouse.Core.Infrastructure.Catalogue.Current.StandSections;
            for (int i = 0; i < kinds.Count; i++)
                SectionKinds.Add(new Choice(i, kinds[i].Name, $"{Format.Money((long)(StadiumRules.CostPerSeat(world.Tier(id)) * kinds[i].CostFactor))} a seat"));
            SectionKind = SectionKinds.FirstOrDefault(k => kinds[k.Value].Key == "seated");
        }

        var home = world.Fixtures.Where(f => f.Played && f.Home == id && f.SeasonYear == world.SeasonYear).ToList();
        int full = home.Count(f => f.Attendance >= club.TotalOpenCapacity * 0.95);
        Tiles.Add(new StatTile("Capacity", club.TotalOpenCapacity.ToString("N0", inv), "Seats open today"));
        Tiles.Add(new StatTile("Average crowd", home.Count == 0 ? "-" : home.Average(f => f.Attendance).ToString("N0", inv),
                               home.Count == 0 ? "No home games yet this season" : $"{home.Count} home games this season"));
        Tiles.Add(new StatTile("Sold out", $"{full} of {home.Count}", "Home games at 95% or more", full * 4 >= Math.Max(1, home.Count) * 3 && home.Count > 0 ? "Demand for more seats" : null, "good"));
        double atmosphere = StadiumRules.Atmosphere(club);
        Tiles.Add(new StatTile("Atmosphere", $"{atmosphere * 100:0}", "Out of 100: roofs, tiers and filled corners raise it",
                               atmosphere >= 0.6 ? "Gives the team a lift" : null, "good"));

        foreach (var p in world.Projects.Where(p => p.Club == id).Reverse())
            Projects.Add(new ProjectRow(p.Work == StadiumWork.Facility ? "Facilities" : p.Work == StadiumWork.Building ? "Estate"
                : p.Work == StadiumWork.TrainingGround ? "Training ground"
                : StadiumRules.IsGroundWide(p.Work) ? "The ground" : Names.Stand(p.Stand), p.Work switch
                {
                    StadiumWork.Facility or StadiumWork.Building or StadiumWork.TrainingGround => ProjectRow.Capital(Clubhouse.Core.Clubs.StadiumFacilities.Describe(p)!),
                    StadiumWork.Roof => "Roof",
                    StadiumWork.Floodlights => "Floodlights",
                    StadiumWork.Screen => "Video screen",
                    StadiumWork.Exterior => "Exterior",
                    StadiumWork.Tier => $"Tier, {p.AddedSeats:N0} seats",
                    _ when p.Section != "seated" => $"{p.AddedSeats:N0} {Clubhouse.Core.Infrastructure.Catalogue.Current.Section(p.Section).Name.ToLowerInvariant()}",
                    _ => $"{p.AddedSeats:N0} seats",
                },
                Format.Money(p.Cost),
                p.Status == ProjectStatus.Rejected ? Format.ShortDate(p.Start) : $"{Format.ShortDate(p.Start)} to {Format.ShortDate(p.End)}",
                ProjectRow.TextOf(p.Status), ProjectRow.KindOf(p.Status)));
        var running = world.Projects.FirstOrDefault(p => p.Club == id && p.Booked && StadiumRules.IsGroundProject(p));
        Busy = running is null ? null
            : running.Status == ProjectStatus.Scheduled ? $"Work on {(StadiumRules.IsGroundWide(running.Work) ? "the ground" : $"the {Names.Stand(running.Stand)}")} is planned to start on {Format.ShortDate(running.Start)}. One project at a time."
            : StadiumRules.IsGroundWide(running.Work) ? $"Work on {StadiumRules.Describe(running.Work, 0)} finishes on {Format.ShortDate(running.End)}. One project at a time."
            : $"The {Names.Stand(running.Stand)} work finishes on {Format.ShortDate(running.End)}. One project at a time.";

        int? keep = Side?.Value;
        Sides.Clear();
        foreach (var s in StadiumRules.Layout.Select(side => club.Stands.FirstOrDefault(s => s.Side == side)).OfType<Stand>())
            Sides.Add(new Choice((int)s.Side, s.Name, s.IsBuilt ? $"{s.Capacity:N0} seats" : "Empty"));
        Sides.Add(new Choice(WholeGround, "Whole ground", "Floodlights and the exterior"));
        Side = Sides.FirstOrDefault(o => o.Value == keep) ?? Sides.FirstOrDefault();
        _refreshing = false;
        Plan();
        Ground();
    }

    /// <summary>Rebuild the ground plan and the list of stands, marking the chosen part.</summary>
    void Ground()
    {
        Stands.Clear();
        if (_world?.Career?.Club is not { } id) return;
        var club = _world.Club(id);
        StandRow? Cell(StandSide side)
        {
            if (club.Stands.FirstOrDefault(s => s.Side == side) is not { } s) return null;
            var choice = Sides.FirstOrDefault(c => c.Value == (int)side);
            return new StandRow(s.Name, s.Capacity,
                s.Status switch
                {
                    StandStatus.UnderConstruction => s.ClosedSeats > 0 ? $"Building: {s.ClosedSeats:N0} seats closed" : "Building",
                    StandStatus.Closed => "Closed",
                    StandStatus.Empty => "Empty",
                    _ => "Open",
                },
                s.Status switch { StandStatus.Open => "good", StandStatus.Empty => "neutral", _ => "warn" },
                $"{s.Condition:0%}")
            {
                Side = (int)side, IsCorner = s.IsCorner, IsBuilt = s.IsBuilt, Roof = s.Roof, Tiers = s.Tiers,
                Seating = string.Join(" · ", s.Sections.GroupBy(x => x.Kind).Select(g => (Kind: g.Key, Seats: g.Sum(x => x.Seats)))
                    .OrderByDescending(g => g.Seats)
                    .Select(g => $"{Clubhouse.Core.Infrastructure.Catalogue.Current.Section(g.Kind).Name} {g.Seats.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}")),
                Atmosphere = StadiumRules.Atmosphere(club, s) * 100, IsSelected = Side?.Value == (int)side,
                Pick = new RelayCommand(() => Side = choice),
            };
        }
        foreach (var side in StadiumRules.Layout)
            if (Cell(side) is { } row) Stands.Add(row);
        North = Cell(StandSide.North); East = Cell(StandSide.East); South = Cell(StandSide.South); West = Cell(StandSide.West);
        NorthEast = Cell(StandSide.NorthEast); SouthEast = Cell(StandSide.SouthEast);
        SouthWest = Cell(StandSide.SouthWest); NorthWest = Cell(StandSide.NorthWest);
        Draw();
    }

    /// <summary>Redraw the plan for the chosen view: now, with the quoted work, or with the work under way finished.</summary>
    void Draw()
    {
        if (_world?.Career?.Club is not { } id) { Drawing = null; return; }
        var club = _world.Club(id);
        (StadiumWork, StandSide, int, string)? work = null;
        switch (SelectedSubTab)
        {
            case 1 when _quote is { } q && NoWork is null:
                work = (q.Work, q.Stand, q.Seats, q.Section);
                DrawingNote = $"Proposed: {StadiumRules.Describe(q.Work, q.Seats, q.Section)}, shown outlined. {Preview}.";
                break;
            case 1:
                DrawingNote = "Choose some work to see it on the plan.";
                break;
            case 2 when _world.Projects.FirstOrDefault(p => p.Club == id && p.Status == ProjectStatus.InProgress && StadiumRules.IsGroundProject(p)) is { } p:
                work = (p.Work, p.Stand, p.AddedSeats, p.Section);
                DrawingNote = $"Under way: {StadiumRules.Describe(p.Work, p.AddedSeats, p.Section)}, shown outlined, ready on {Format.ShortDate(p.End)}.";
                break;
            case 2:
                DrawingNote = "Nothing is being built.";
                break;
            default:
                DrawingNote = "Click a stand or corner to build on it, or the pitch for the whole ground. Work proposed or under way shows as a pale outline in green.";
                break;
        }
        Drawing = GroundDrawing.Of(club, Side?.Value ?? int.MinValue, work, side => Side = Sides.FirstOrDefault(c => c.Value == side));
    }

    /// <summary>The "part" chosen for work on the whole ground (floodlights, the exterior).</summary>
    public const int WholeGround = -1;

    /// <summary>The stand a piece of work is recorded against: the main (West) stand for work on the whole ground.</summary>
    static StandSide StandFor(Choice side) => side.Value == WholeGround ? StandSide.West : (StandSide)side.Value;

    /// <summary>List what can be built on the chosen part, keeping the chosen kind of work if it is still possible.</summary>
    void Plan()
    {
        int? keep = Work?.Value;
        Works.Clear();
        if (_world?.Career?.Club is not { } id || Side is not { } side) { Work = null; NoWork = null; Price(); return; }
        var stand = StandFor(side);
        bool whole = side.Value == WholeGround;
        var club = _world.Club(id);
        foreach (var work in Enum.GetValues<StadiumWork>())
        {
            if (StadiumRules.IsGroundWide(work) != whole) continue;
            var (q, _) = StadiumRules.Plan(_world, id, stand, work);
            if (q is null) continue;
            Works.Add(work switch
            {
                StadiumWork.Expand => new Choice((int)work, "Expand the stand", "Choose how many seats"),
                StadiumWork.Tier => new Choice((int)work, "Add a second tier", $"{q.Seats:N0} seats"),
                StadiumWork.Roof => new Choice((int)work, "Put a roof on", "Raises the atmosphere"),
                StadiumWork.Floodlights => new Choice((int)work, club.Ground.Floodlights == 0 ? "Put up floodlights" : "Floodlights of broadcast standard", "Evening and televised games"),
                StadiumWork.Screen => new Choice((int)work, "Add a video screen", "Atmosphere and advertising"),
                StadiumWork.Exterior => new Choice((int)work, "Rebuild the exterior", $"Level {club.Ground.Exterior + 1} of {StadiumRules.MaxExterior}"),
                _ => new Choice((int)work, "Fill in the corner", $"{q.Seats:N0} seats"),
            });
        }
        NoWork = Works.Count == 0 ? $"Nothing more can be built on {(whole ? "the whole ground" : $"the {Names.Stand(stand)}")} for now." : null;
        Work = Works.FirstOrDefault(w => w.Value == keep) ?? Works.FirstOrDefault();
        Price();
    }

    void Price()
    {
        if (_world?.Career?.Club is not { } id || Side is not { } side || Work is not { } work) { Quote = ""; Approval = ""; Preview = ""; _quote = null; Draw(); return; }
        var stand = StandFor(side);
        StadiumRules.Quote q;
        if ((StadiumWork)work.Value == StadiumWork.Expand)
        {
            int seats = (int)Seats;
            q = StadiumRules.Price(_world, id, stand, seats, SectionKey);
            string what = SectionKey == "seated" ? "seats" : $"seats of {Clubhouse.Core.Infrastructure.Catalogue.Current.Section(SectionKey).Name.ToLowerInvariant()}";
            Quote = $"{seats:N0} {what} cost {Format.Money(q.Cost)} and take {q.Days} days (ready by {Format.ShortDate(_world.Date.AddDays(q.Days))}). " +
                    $"Half the stand, {q.ClosedSeats:N0} seats, is closed while the work goes on.";
        }
        else
        {
            q = StadiumRules.Plan(_world, id, stand, (StadiumWork)work.Value).Quote!;
            string closed = q.ClosedSeats > 0 ? $" Half the stand, {q.ClosedSeats:N0} seats, is closed while the work goes on."
                : StadiumRules.IsGroundWide(q.Work) ? " Matches go on as normal."
                : " The stand stays open while the work goes on.";
            string gives = q.Work switch
            {
                StadiumWork.Roof => " A roof raises the stand's atmosphere.",
                StadiumWork.Corner => " The corner joins the two stands either side and lifts their atmosphere.",
                StadiumWork.Floodlights => " Better floodlights bring in more commercial income (2% for standard lights, 5% for broadcast standard).",
                StadiumWork.Screen => " A screen adds 2 points of atmosphere and 1% to commercial income.",
                StadiumWork.Exterior => " Each level of exterior draws 1.5% more people and adds 1% to commercial income.",
                _ => " A second tier also lifts the stand's atmosphere.",
            };
            string text = StadiumRules.Describe(q.Work, q.Seats, q.Section);
            Quote = $"{char.ToUpperInvariant(text[0])}{text[1..]} costs {Format.Money(q.Cost)} " +
                    $"and takes {q.Days} days (ready by {Format.ShortDate(_world.Date.AddDays(q.Days))}).{closed}{gives}";
        }
        _quote = q;
        var pv = StadiumRules.PreviewOf(_world.Club(id), q);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        Preview = $"Capacity {pv.Capacity.ToString("N0", inv)} → {pv.CapacityAfter.ToString("N0", inv)} · atmosphere {pv.Atmosphere * 100:0} → {pv.AtmosphereAfter * 100:0}";
        Draw();
        long authority = StadiumRules.Authority(_world.Tier(id));
        if (q.Cost <= authority)
        {
            Approval = $"Within your authority of {Format.Money(authority)}: you can go ahead.";
            ApprovalKind = "good";
        }
        else
        {
            var (ok, reason) = StadiumRules.BoardDecision(_world, id, q.Cost);
            Approval = $"Above your {Format.Money(authority)} authority, so the board decides. {reason}";
            ApprovalKind = ok ? "warn" : "bad";
        }
    }

    /// <summary>When the work starts and how it is paid for.</summary>
    public ProjectTermsChoice Terms => Shell.ProjectTerms;

    [RelayCommand]
    async Task Start()
    {
        if (Side is not { } side || Work is not { } work) return;
        var stand = StandFor(side);
        var t = Shell.ProjectTerms;
        await Act((StadiumWork)work.Value == StadiumWork.Expand
            ? new ExpandStand(stand, (int)Seats, SectionKey == "seated" ? null : SectionKey, t.StartOn, t.Staged, t.Propose)
            : new BuildStand(stand, (StadiumWork)work.Value, t.StartOn, t.Staged, t.Propose));
    }
}

/// <summary>One of the board's objectives for the season, with how it is going.</summary>
public sealed record ObjectiveRow(string Text, string Importance, string Status, string StatusKind);

/// <summary>
/// Board: its confidence in you and why (as of its last weekly review), the season's objectives, its character, and
/// the four rules under which it dismisses a manager.
/// </summary>
public sealed partial class BoardViewModel : PageViewModel
{
    public override string Title => "Board";
    public ObservableCollection<Meter> Confidence { get; } = [];
    public ObservableCollection<ObjectiveRow> Objectives { get; } = [];
    public ObservableCollection<Rating> Character { get; } = [];
    public ObservableCollection<string> Warnings { get; } = [];
    public IReadOnlyList<string> Rules { get; } = [.. Enum.GetValues<BoardRoom.Rule>().Select(BoardRoom.RuleText)];
    [ObservableProperty] public partial string? Empty { get; set; }
    [ObservableProperty] public partial string Overall { get; set; } = "";
    [ObservableProperty] public partial string Mood { get; set; } = "";
    [ObservableProperty] public partial string MoodKind { get; set; } = "neutral";
    [ObservableProperty] public partial string Expectation { get; set; } = "";
    [ObservableProperty] public partial string Recent { get; set; } = "";
    [ObservableProperty] public partial bool HasWarnings { get; set; }

    public override void Refresh(World world)
    {
        Confidence.Clear();
        Objectives.Clear();
        Character.Clear();
        Warnings.Clear();
        if (world.Career?.Club is not { } id)
        {
            Empty = "You are not managing a club.";
            HasWarnings = false;
            return;
        }
        Empty = null;
        var club = world.Club(id);
        var b = club.Board;
        var comp = world.Competition(club.Competition);
        Overall = $"{b.Confidence:0}";
        Mood = HomeViewModel.BoardWord(b.Confidence);
        MoodKind = b.Confidence >= 55 ? "good" : b.Confidence >= 35 ? "warn" : "bad";
        // The stored components are the board's last weekly review: reading them changes nothing.
        Confidence.Add(new Meter("Results", b.Results, "60% of its view: points against what this squad should get"));
        Confidence.Add(new Meter("Finances", b.Finances, "25%: wage spend against budget, and the balance"));
        Confidence.Add(new Meter("Objectives", b.ObjectivesScore, "15%: how the season's targets are going"));

        foreach (var o in b.Objectives)
            Objectives.Add(new ObjectiveRow(o.Text, o.Importance.ToString(),
                o.Status switch { ObjectiveStatus.OnTrack => "On track", ObjectiveStatus.AtRisk => "At risk", ObjectiveStatus.Failed => "Failed", _ => "Achieved" },
                o.Status switch { ObjectiveStatus.OnTrack => "good", ObjectiveStatus.AtRisk => "warn", ObjectiveStatus.Failed => "bad", _ => "good" }));

        Character.Add(new Rating("Ambition", b.Ambition));
        Character.Add(new Rating("Patience", b.Patience));
        Character.Add(new Rating("Prudence", b.Prudence));
        Character.Add(new Rating("Wealth", b.Wealth));

        Expectation = $"The board ranked the squad {BoardRoom.Ordinal(b.SquadRank + 1)} of {comp.Clubs.Count} in the {comp.Name} and expects about {b.ExpectedPpg:0.00} points a game.";
        Recent = b.RecentPoints.Count == 0 ? "No league matches yet under you."
            : $"{b.RecentPoints.Sum(x => x)} points from your last {b.RecentPoints.Count} league games ({b.MatchesInCharge} in charge).";

        if (b.UltimatumMatchesLeft is { } left) Warnings.Add($"Ultimatum: improve within {left} more match{(left == 1 ? "" : "es")}, or confidence below 20 ends your job.");
        if (b.WarningSent) Warnings.Add("The board has warned you that it is concerned.");
        if (b.WageWarningSent) Warnings.Add($"Wage warning: spend above 130% of budget for two more months ends your job ({b.WageBreachMonths} so far).");
        if (b.MatchesInCharge < BoardRoom.ProtectedMatches) Warnings.Add($"You are safe from dismissal for your first {BoardRoom.ProtectedMatches} matches ({b.MatchesInCharge} played).");
        HasWarnings = Warnings.Count > 0;
    }
}
