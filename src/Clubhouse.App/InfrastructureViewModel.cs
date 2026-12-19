using System.Collections.ObjectModel;
using System.Globalization;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Simulation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StadiumRules = Clubhouse.Core.Clubs.Stadium;

namespace Clubhouse.App;

/// <summary>One season on the infrastructure trend: capacity at its end, the average crowd and the gate takings.</summary>
public sealed record TrendRow(string Season, int Capacity, int AverageCrowd, long Gate, double CapacityShare, double CrowdShare)
{
    public string CapacityText => Capacity.ToString("N0", CultureInfo.InvariantCulture);
    public string CrowdText => AverageCrowd == 0 ? "-" : AverageCrowd.ToString("N0", CultureInfo.InvariantCulture);
    public string GateText => Format.Money(Gate);
}

/// <summary>A dated entry in the ground's history: a finished project, or a milestone it passed.</summary>
public sealed record MilestoneRow(string Date, string Text, bool IsMilestone)
{
    public string Kind => IsMilestone ? "good" : "neutral";
}

/// <summary>A piece of the club's history: a year, what happened, and what kind of thing it was.</summary>
public sealed record HeritageRow(string Year, string Text, string Kind);

/// <summary>A player's record at the club since the save began, all seasons together.</summary>
public sealed record ClubRecordRow(string Name, string Seasons, int Apps, int Goals, int CleanSheets)
{
    public string Figures => CleanSheets > 0 ? $"{Apps} apps, {CleanSheets} clean sheets" : $"{Apps} apps, {Goals} goals";
}

/// <summary>Something worth building, why, and a link to the page where it's done.</summary>
public sealed record Recommendation(string Title, string Why, IRelayCommand Go, string Where = "Stadium");

/// <summary>
/// Infrastructure overview: the ground's numbers at a glance (capacity, crowds, condition, atmosphere, value, upkeep,
/// takings, building work), what is worth building next, and how the ground has grown season by season.
/// Only figures the game really has are shown; land, training and the academy join as they are built.
/// </summary>
public sealed partial class InfrastructureViewModel(ShellViewModel shell) : PageViewModel
{
    /// <summary>Capacities the history marks when the ground first passes them.</summary>
    static readonly int[] Thresholds = [10_000, 20_000, 30_000, 40_000, 50_000, 75_000, 100_000];

    public override string Title => "Overview";
    public override IReadOnlyList<string> SubTabs => ["Summary", "History"];
    public bool ShowSummary => SelectedSubTab == 0;
    public bool ShowHistory => SelectedSubTab == 1;

    public ObservableCollection<StatTile> Tiles { get; } = [];
    public ObservableCollection<ProjectRow> Projects { get; } = [];
    public ObservableCollection<Recommendation> Recommendations { get; } = [];
    public ObservableCollection<TrendRow> Trend { get; } = [];
    public ObservableCollection<MilestoneRow> Milestones { get; } = [];
    /// <summary>The club's history from before the save began, oldest first.</summary>
    public ObservableCollection<HeritageRow> Heritage { get; } = [];
    /// <summary>Most appearances for the club since the save began.</summary>
    public ObservableCollection<ClubRecordRow> Records { get; } = [];
    [ObservableProperty] public partial string? Empty { get; set; }

    protected override void SubTabChanged(int value)
    {
        OnPropertyChanged(nameof(ShowSummary));
        OnPropertyChanged(nameof(ShowHistory));
    }

    static int SeasonOf(DateOnly d) => d.Month >= 7 ? d.Year : d.Year - 1;

    public override void Refresh(World world)
    {
        Tiles.Clear();
        Projects.Clear();
        Recommendations.Clear();
        Trend.Clear();
        Milestones.Clear();
        Heritage.Clear();
        Records.Clear();
        if (world.Career?.Club is not { } id)
        {
            Empty = "You are not managing a club.";
            return;
        }
        Empty = null;
        var club = world.Club(id);
        var comp = world.Competition(club.Competition);
        var inv = CultureInfo.InvariantCulture;

        // ---- the numbers
        var home = world.Fixtures.Where(f => f.Played && f.Home == id && f.SeasonYear == world.SeasonYear).ToList();
        var built = club.Stands.Where(s => s.IsBuilt).ToList();
        double condition = built.Count == 0 ? 0 : built.Sum(s => s.Condition * s.Capacity) / Math.Max(1, built.Sum(s => s.Capacity));
        long upkeep = StadiumRules.MonthlyUpkeep(club) * 12 + Clubhouse.Core.Clubs.FacilityEffects.UpkeepPerYear(club);
        long gate = world.Finance.Where(t => t.Club == id && t.Category == FinanceCategory.GateReceipts && SeasonOf(t.Date) == world.SeasonYear).Sum(t => t.Amount);
        long building = world.Finance.Where(t => t.Club == id && t.Category == FinanceCategory.Construction && SeasonOf(t.Date) == world.SeasonYear).Sum(t => -t.Amount);
        var running = world.Projects.Where(p => p.Club == id && p.Status == ProjectStatus.InProgress).ToList();

        Tiles.Add(new StatTile("Capacity", club.TotalOpenCapacity.ToString("N0", inv),
            club.TotalOpenCapacity < club.Stands.Sum(s => s.Capacity) ? $"{club.Stands.Sum(s => s.Capacity):N0} when every seat is open" : "Seats open today"));
        Tiles.Add(new StatTile("Average crowd", home.Count == 0 ? "-" : home.Average(f => f.Attendance).ToString("N0", inv),
            home.Count == 0 ? "No home games yet this season" : $"{home.Count} home games this season"));
        Tiles.Add(new StatTile("Atmosphere", $"{StadiumRules.Atmosphere(club) * 100:0}", "Out of 100"));
        Tiles.Add(new StatTile("Condition", $"{condition:0%}", "Of the stands, by seats", condition < 0.6 ? "Needs attention" : null, "warn"));
        Tiles.Add(new StatTile("Value of the ground", Format.Money(GroundValue(world, club)), "Building cost of today's seats, roofs and fittings, by condition"));
        Tiles.Add(new StatTile("Upkeep a year", Format.Money(upkeep), "The stands, fittings and facilities"));
        Tiles.Add(new StatTile("Gate this season", Format.Money(gate), $"Ticket price {Format.Money(comp.Economics.TicketPrice)}; premium seats and boxes pay more"));
        Tiles.Add(new StatTile("Building work", running.Count == 0 ? "None" : $"{running.Count} under way",
            building == 0 ? "Nothing spent this season" : $"{Format.Money(building)} spent this season"));

        foreach (var p in running.Concat(world.Projects.Where(p => p.Club == id && p.Status == ProjectStatus.Scheduled).OrderBy(p => p.Start)))
            Projects.Add(new ProjectRow(p.Work == StadiumWork.Facility ? "Facilities" : p.Work == StadiumWork.Building ? "Estate"
                : p.Work == StadiumWork.TrainingGround ? "Training ground" : Names.Stand(p.Stand),
                Clubhouse.Core.Clubs.StadiumFacilities.Describe(p) ?? StadiumRules.Describe(p.Work, p.AddedSeats, p.Section), Format.Money(p.Cost),
                p.Status == ProjectStatus.Scheduled ? $"Starts {Format.ShortDate(p.Start)}" : $"Ready {Format.ShortDate(p.End)}",
                ProjectRow.TextOf(p.Status), ProjectRow.KindOf(p.Status)));

        // ---- what to build
        var go = new RelayCommand(() => shell.NavigateTo("Stadium"));
        // the league's ground rules come first
        if (club.GroundIssues.Count > 0)
        {
            var rules = new RelayCommand(() => shell.NavigateTo("Ground rules"));
            int enforced = club.GroundIssues.Count(i => i.Enforced);
            var next = club.GroundIssues.Where(i => !i.Enforced).OrderBy(i => i.Deadline).FirstOrDefault();
            Recommendations.Add(new Recommendation(
                enforced > 0 ? $"Meet the league's ground rules ({enforced} enforced)" : "Meet the league's ground rules",
                $"The ground falls short of {club.GroundIssues.Count} of its division's rules" +
                (next is null ? "; the league is already enforcing them." : $"; the first deadline is {Format.ShortDate(next.Deadline)}."), rules, "Ground rules"));
        }
        int full = home.Count(f => f.Attendance >= club.TotalOpenCapacity * 0.95);
        if (home.Count >= 4 && full * 4 >= home.Count * 3)
            Recommendations.Add(new Recommendation("Add seats", $"{full} of {home.Count} home games sold out this season: more people want to come than the ground holds.", go));
        var gateNow = Economics.Gate(club, comp, 1.0);
        int corporateSeats = club.Stands.Sum(s => s.Sections.Where(x => Catalogue.Current.Section(x.Kind).Market == "corporate").Sum(x => x.Seats));
        if (corporateSeats > 0 && gateNow.Corporate >= corporateSeats * 0.98)
            Recommendations.Add(new Recommendation("Add premium seats or boxes", $"All {corporateSeats:N0} premium seats and boxes sell on a normal match day; corporate buyers want more.", go));
        else if (corporateSeats == 0)
            Recommendations.Add(new Recommendation("Add premium seats", "The ground has no premium seats or boxes; corporate buyers pay several times a normal ticket.", go));
        foreach (var corner in club.Stands.Where(s => s.IsCorner && !s.IsBuilt && s.Status == StandStatus.Empty).Take(1))
            Recommendations.Add(new Recommendation($"Fill in the {corner.Name}", "Corners add seats without closing a stand, and lift the atmosphere of the stands either side.", go));
        foreach (var bare in club.Stands.Where(s => !s.IsCorner && s.IsBuilt && !s.Roof).OrderByDescending(s => s.Capacity).Take(1))
            Recommendations.Add(new Recommendation($"Put a roof on the {bare.Name}", $"A roof adds 25 points to the stand's atmosphere; it holds {bare.Capacity:N0}.", go));
        // ---- the training centre
        int squad = Clubhouse.Core.Clubs.TrainingCentre.Players(world, id), room = Clubhouse.Core.Clubs.TrainingCentre.Capacity(club);
        if (squad > room)
            Recommendations.Add(new Recommendation("More training pitches",
                $"The squad has {squad} players and the training pitches take {room}: crowded training slows the players' development.",
                new RelayCommand(() => shell.NavigateTo("Training centre")), "Training centre"));
        // ---- the estate's businesses: say which run at a loss
        foreach (var (_, t) in Clubhouse.Core.Estate.EstateRevenue.All(world, club).Where(t => t.Trade.AtALoss).OrderBy(t => t.Trade.Net))
            Recommendations.Add(new Recommendation($"The {t.Def.Name.ToLowerInvariant()} runs at a loss",
                $"It takes {Format.Money(t.Income)} a year ({t.Occupancy:0%} full) but costs {Format.Money(t.Costs + t.Upkeep)} to run, staff and keep up: "
                + $"{Format.Money(-t.Net)} down a year at today's demand.",
                new RelayCommand(() => shell.NavigateTo("Estate")), "Estate"));

        // ---- history: seasons and milestones
        int first = world.Fixtures.Where(f => f.Played).Select(f => f.SeasonYear).DefaultIfEmpty(world.SeasonYear).Min();
        var rows = new List<(int Season, int Capacity, int Crowd, long Gate)>();
        for (int season = first; season <= world.SeasonYear; season++)
        {
            var end = new DateOnly(season + 1, 6, 30);
            int capacity = StadiumRules.AsOf(world, id, end < world.Date ? end : world.Date).Sum(s => s.Capacity);
            var games = world.Fixtures.Where(f => f.Played && f.Home == id && f.SeasonYear == season).ToList();
            int crowd = games.Count == 0 ? 0 : (int)games.Average(f => f.Attendance);
            long takings = world.Finance.Where(t => t.Club == id && t.Category == FinanceCategory.GateReceipts && SeasonOf(t.Date) == season).Sum(t => t.Amount);
            rows.Add((season, capacity, crowd, takings));
        }
        double top = Math.Max(1, rows.Max(r => r.Capacity));
        foreach (var r in rows)
            Trend.Add(new TrendRow($"{r.Season}/{(r.Season + 1) % 100:00}", r.Capacity, r.Crowd, r.Gate, r.Capacity / top, r.Crowd / top));

        foreach (var m in History(world, id)) Milestones.Add(m);
        foreach (var h in world.Heritage.Where(h => h.Club == id))
            Heritage.Add(new HeritageRow(h.Year.ToString(inv), h.Text, h.Kind switch
            {
                HeritageKind.Founded => "Founded",
                HeritageKind.Honour => "Honour",
                HeritageKind.FormerGround => "Former ground",
                HeritageKind.HistoricPlayer => "Player",
                _ => "Manager",
            }));
        foreach (var r in TopRecords(world, id, 10)) Records.Add(r);
    }

    /// <summary>The club's players with the most appearances since the save began, all seasons added up.</summary>
    public static List<ClubRecordRow> TopRecords(World world, ClubId id, int count)
        => [.. world.PlayerRecords.Where(r => r.Club == id).GroupBy(r => r.Player)
            .Select(g => (Player: g.Key, Apps: g.Sum(r => r.Apps), Goals: g.Sum(r => r.Goals), Clean: g.Sum(r => r.CleanSheets),
                          First: g.Min(r => r.Season), Last: g.Max(r => r.Season)))
            .OrderByDescending(x => x.Apps).ThenByDescending(x => x.Goals).ThenBy(x => x.Player.Value).Take(count)
            .Select(x => new ClubRecordRow(world.FindPlayer(x.Player)?.Name ?? "Unknown",
                                           x.First == x.Last ? Season(x.First) : $"{Season(x.First)} to {Season(x.Last)}",
                                           x.Apps, x.Goals, world.FindPlayer(x.Player)?.Position == Position.GK ? x.Clean : 0))];

    static string Season(int year) => $"{year}/{(year + 1) % 100:00}";

    /// <summary>
    /// The ground's finished projects, newest first, with the capacities it passed marked as milestones (worked out by
    /// walking forward from the ground as it was before the first change).
    /// </summary>
    public static List<MilestoneRow> History(World world, ClubId id)
    {
        var changes = world.InfraChanges.Where(x => x.Club == id).ToList();
        var rows = new List<MilestoneRow>();
        if (changes.Count == 0) return rows;
        int total = StadiumRules.AsOf(world, id, changes[0].Date.AddDays(-1)).Sum(s => s.Capacity);
        foreach (var x in changes)
        {
            string name = Names.Stand(x.Stand);
            rows.Add(new MilestoneRow(Format.ShortDate(x.Date), x.Kind switch
            {
                InfraChangeKind.SecondTier => $"{name}: a second tier of {x.SeatsAfter - x.SeatsBefore:N0} seats",
                InfraChangeKind.Roof => $"{name}: a roof",
                InfraChangeKind.CornerFilled => $"{name} filled in: {x.SeatsAfter:N0} seats",
                InfraChangeKind.Floodlights => "New floodlights",
                InfraChangeKind.Screen => $"{name}: a video screen",
                InfraChangeKind.Exterior => "The ground's exterior is rebuilt",
                _ => $"{name} expanded by {x.SeatsAfter - x.SeatsBefore:N0} seats",
            }, false));
            int after = total + x.SeatsAfter - x.SeatsBefore;
            foreach (int t in Thresholds.Where(t => total < t && after >= t))
                rows.Add(new MilestoneRow(Format.ShortDate(x.Date), $"The ground holds {t:N0} for the first time", true));
            total = after;
        }
        rows.Reverse();
        return rows;
    }

    /// <summary>
    /// What it would cost to build the ground as it is today, written down by condition: each seat at its kind's cost,
    /// roofs, and fittings (floodlights, screens, exterior).
    /// </summary>
    public static long GroundValue(World world, Club club)
    {
        long perSeat = StadiumRules.CostPerSeat(world.Tier(club.Id));
        double value = 0;
        foreach (var s in club.Stands.Where(s => s.IsBuilt))
        {
            double seats = s.Sections.Sum(x => x.Seats * Catalogue.Current.Section(x.Kind).CostFactor * perSeat);
            double roof = s.Roof ? Math.Max(1_000, s.Capacity) * perSeat / 4.0 : 0;
            value += (seats + roof) * s.Condition;
        }
        return (long)value + StadiumRules.FittingsValue(world, club);
    }
}
