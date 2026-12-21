using System.Collections.ObjectModel;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Estate;
using Clubhouse.Core.Infrastructure;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StadiumRules = Clubhouse.Core.Clubs.Stadium;

namespace Clubhouse.App;

/// <summary>
/// One part of the club's grounds on the Overview (G10a): its headline figure, a sentence on where it stands, a few
/// facts, a badge kind, and a link to its page.
/// </summary>
public sealed record HqPanel(string Title, string Headline, string Detail, IReadOnlyList<string> Facts, string Kind, IRelayCommand Go, string Where);

/// <summary>A line of the grounds' money this season (G10a): what it is, the amount, and whether it came in or went out.</summary>
public sealed record MoneyLine(string Name, string Amount, string Kind);

/// <summary>
/// The Overview as the grounds' headquarters (G10a): the ground drawn as it stands, a panel for each part of the
/// grounds, and the money the grounds made and cost this season, each with a link to where it is managed.
/// </summary>
public sealed partial class InfrastructureViewModel
{
    /// <summary>The stadium's panel, shown beside the drawing of the ground.</summary>
    [ObservableProperty] public partial HqPanel? StadiumPanel { get; set; }
    /// <summary>The ground as it stands today.</summary>
    [ObservableProperty] public partial GroundDrawing? GroundNow { get; set; }
    /// <summary>The other parts of the grounds: facilities, training centre, academy, estate, projects, ground rules.</summary>
    public ObservableCollection<HqPanel> Panels { get; } = [];
    /// <summary>The grounds' money this season: what came in, what went out, and what is still to pay.</summary>
    public ObservableCollection<MoneyLine> Money { get; } = [];
    [ObservableProperty] public partial string MoneyNote { get; set; } = "";
    public IRelayCommand OpenFinances => _openFinances ??= new RelayCommand(() => shell.NavigateTo("Finances"));
    IRelayCommand? _openFinances;

    RelayCommand To(string page) => new(() => shell.NavigateTo(page));

    /// <summary>The page a facility is managed on.</summary>
    static string PageOf(FacilityDef def) => Catalogue.AcademyCategories.Any(c => c.Key == def.Category) ? "Youth academy"
        : Catalogue.TrainingCategories.Any(c => c.Key == def.Category) ? "Training centre" : "Facilities";

    void Headquarters(World world, Club club, int season)
    {
        var id = club.Id;
        Panels.Clear();
        Money.Clear();
        var cat = Catalogue.Current;
        int tier = world.Tier(id);

        // ---- the stadium, drawn
        var built = club.Stands.Where(s => s.IsBuilt).ToList();
        int seats = club.Stands.Sum(s => s.Capacity);
        int roofed = built.Count(s => s.Roof);
        GroundNow = GroundDrawing.Of(club, -1);
        StadiumPanel = new HqPanel("Stadium", $"{club.TotalOpenCapacity:N0} places",
            club.TotalOpenCapacity < seats ? $"{seats - club.TotalOpenCapacity:N0} of its {seats:N0} places are closed today." : $"{built.Count} stands, every place open.",
            [
                $"{built.Count} stands, {roofed} with a roof",
                $"Atmosphere {StadiumRules.Atmosphere(club) * 100:0} out of 100",
                club.Ground.Floodlights == 0 ? "No floodlights" : $"Floodlights, standard {club.Ground.Floodlights}",
                $"Worth {Format.Money(StadiumRules.GroundValue(world, club))}",
            ],
            club.Stands.Any(s => s.Status is StandStatus.Closed or StandStatus.UnderConstruction) ? "info" : "good", To("Stadium"), "Stadium");

        // ---- the ground's facilities
        var stadiumFacilities = club.Facilities.Where(f => cat.Find(f.Key) is { } d && PageOf(d) == "Facilities").ToList();
        var worn = club.Facilities.Where(f => f.Level > 0 && f.Condition < 0.5).ToList();
        int wornHere = worn.Count(f => cat.Find(f.Key) is { } d && PageOf(d) == "Facilities");
        Panels.Add(new HqPanel("Facilities", $"{stadiumFacilities.Count} facilities",
            stadiumFacilities.Count == 0 ? "The ground has no facilities of its own yet."
                : $"Average condition {stadiumFacilities.Average(f => f.Condition):0%}" + (wornHere > 0 ? $"; {wornHere} worn out." : "."),
            [
                $"Levels {stadiumFacilities.Sum(f => f.Level)} in all",
                $"Upkeep {Format.Money(FacilityEffects.UpkeepPerYear(club))} a year",
            ],
            wornHere > 0 ? "warn" : "good", To("Facilities"), "Facilities"));

        // ---- the training centre
        int squad = TrainingCentre.Players(world, id), room = TrainingCentre.Capacity(club);
        int training = TrainingCentre.Rating(world, id);
        Panels.Add(new HqPanel("Training centre", $"Rated {training} of 100",
            squad > room ? $"The squad of {squad} is more than the pitches take ({room})." : $"Room for {room} players; the squad has {squad}.",
            [
                $"Development {TrainingCentre.Change(TrainingCentre.DevelopmentFactor(world, id))}",
                $"Injuries {TrainingCentre.Change(TrainingCentre.InjuryRisk(world, id))}",
                $"Recovery {TrainingCentre.Change(TrainingCentre.RecoveryFactor(world, id))}",
            ],
            squad > room ? "warn" : "good", To("Training centre"), "Training centre"));

        // ---- the youth academy
        var grade = Academy.Grade(world, id);
        int academy = Academy.Rating(world, id);
        Panels.Add(new HqPanel("Youth academy", $"Rated {academy} of 100",
            grade is null ? "Below the lowest academy grade." : $"{grade.Name}: {grade.About}",
            [
                $"Scouts look {Academy.ReachMiles(world, id)} miles",
                grade is null || grade.Prospects == 0 ? "No extra prospects from its grade" : $"{grade.Prospects} extra {(grade.Prospects == 1 ? "prospect" : "prospects")} each intake",
            ],
            grade is null ? "warn" : "good", To("Youth academy"), "Youth academy"));

        // ---- the estate
        long land = LandDeals.Value(world, club);
        Panels.Add(new HqPanel("Estate", club.Land.Count == 0 ? "No land" : $"{club.Land.Count} {(club.Land.Count == 1 ? "plot" : "plots")}",
            club.Land.Count == 0 ? "The club owns only its ground; land round it can be bought on the Estate page."
                : $"Worth {Format.Money(land)} today, bought for {Format.Money(club.Land.Sum(l => l.Price))}.",
            [
                club.Buildings.Count == 0 ? "No buildings on it" : $"{club.Buildings.Count} {(club.Buildings.Count == 1 ? "building" : "buildings")}",
                $"Upkeep {Format.Money(EstateBuildings.UpkeepPerYear(club))} a year",
            ],
            "neutral", To("Estate"), "Estate"));

        // ---- projects
        var mine = world.Projects.Where(p => p.Club == id).ToList();
        int running = mine.Count(p => p.Status == ProjectStatus.InProgress);
        int scheduled = mine.Count(p => p.Status == ProjectStatus.Scheduled);
        var proposed = mine.Where(p => p.Status == ProjectStatus.Proposed).ToList();
        long owed = mine.Sum(p => p.Owed);
        var nextDone = mine.Where(p => p.Status == ProjectStatus.InProgress).OrderBy(p => p.End).FirstOrDefault();
        Panels.Add(new HqPanel("Projects", running == 0 ? "Nothing under way" : $"{running} under way",
            nextDone is null ? (scheduled > 0 ? $"{scheduled} planned to start later." : "No building work at the moment.")
                : $"Next ready: {Clubhouse.Core.Clubs.Projects.Describe(nextDone)}, {Format.ShortDate(nextDone.End)}.",
            [
                $"{scheduled} planned, {proposed.Count} proposed",
                owed == 0 ? "Nothing still to pay" : $"{Format.Money(owed)} still to pay",
            ],
            owed > club.Balance ? "warn" : running > 0 ? "info" : "neutral", To("Projects"), "Projects"));

        // ---- ground rules
        int rules = cat.RulesFor(tier).Count();
        int enforced = club.GroundIssues.Count(i => i.Enforced);
        var above = world.Competitions.FirstOrDefault(c => c.Tier == tier - 1);
        IReadOnlyList<GroundRule> fails = above is null ? [] : GroundRules.FailsEntry(world, id, above.Tier);
        Panels.Add(new HqPanel("Ground rules", club.GroundIssues.Count == 0 ? "Licensed" : enforced > 0 ? "Penalties" : "On conditions",
            $"Meets {rules - club.GroundIssues.Count} of {rules} rules of its division.",
            [
                above is null ? "Top division" : fails.Count == 0 ? $"Ready for {above.Name}" : $"Misses {fails.Count} of {above.Name}'s minimums",
                $"Next inspection {Format.ShortDate(GroundRules.NextInspection(world.Date))}",
            ],
            enforced > 0 ? "bad" : club.GroundIssues.Count > 0 || fails.Count > 0 ? "warn" : "good", To("Ground rules"), "Ground rules"));

        // ---- the money this season
        long Sum(FinanceCategory c) => world.Finance.Where(t => t.Club == id && t.Category == c && SeasonOf(t.Date) == season).Sum(t => t.Amount);
        void Line(string name, long amount)
        {
            if (amount != 0) Money.Add(new MoneyLine(name, Format.Money(Math.Abs(amount)), amount > 0 ? "good" : "bad"));
        }
        Line("Gate receipts", Sum(FinanceCategory.GateReceipts));
        Line("Matchday spending", Sum(FinanceCategory.MatchdaySpending));
        Line("Commercial", Sum(FinanceCategory.Commercial));
        Line("Building work", Sum(FinanceCategory.Construction));
        Line("Stadium maintenance", Sum(FinanceCategory.Maintenance));
        Line("Facility upkeep", Sum(FinanceCategory.FacilityUpkeep));
        Line("Land bought", Sum(FinanceCategory.LandPurchase));
        Line("League fines", Sum(FinanceCategory.Fines));
        Money.Add(new MoneyLine("Balance today", Format.Money(club.Balance), club.Balance < 0 ? "bad" : "neutral"));
        Money.Add(new MoneyLine("Still to pay on projects", Format.Money(owed), owed > club.Balance ? "bad" : "neutral"));
        if (proposed.Count > 0) Money.Add(new MoneyLine("Proposals, if all submitted", Format.Money(proposed.Sum(p => p.Cost)), "neutral"));
        MoneyNote = $"The {SeasonName(season)} season so far: what the ground brought in and what the grounds cost, from the club's accounts.";
    }

    /// <summary>
    /// What else is worth doing about the grounds (G10a), beyond the stadium: promotion's minimums, the academy's next
    /// grade, worn-out facilities, proposals waiting, and payments due beyond the balance. Each says why and links to
    /// its page.
    /// </summary>
    void MoreRecommendations(World world, Club club)
    {
        var id = club.Id;
        var cat = Catalogue.Current;
        int tier = world.Tier(id);

        if (world.Competitions.FirstOrDefault(c => c.Tier == tier - 1) is { } above
            && GroundRules.FailsEntry(world, id, above.Tier) is { Count: > 0 } fails)
            Recommendations.Add(new Recommendation($"Get the ground ready for {above.Name}",
                $"A club promoted with a ground that misses {above.Name}'s minimums stays down. It misses {fails.Count}: "
                + string.Join(", ", fails.Select(f => GroundRules.Requirement(f, f.Entry).ToLowerInvariant())) + ".", To("Ground rules"), "Ground rules"));

        // the academy's next grade, if it is close
        var grade = Academy.Grade(world, id);
        var better = cat.AcademyGrades.Where(g => grade is null || g.Grade < grade.Grade).OrderByDescending(g => g.Grade).FirstOrDefault();
        if (better is not null)
        {
            var missing = Academy.Missing(club, better);
            bool head = !better.NeedsHead || club.StaffIn(StaffRole.HeadOfYouth) is not null;
            if (missing.Count is > 0 and <= 2 && head)
                Recommendations.Add(new Recommendation($"Raise the academy to {better.Name}",
                    $"It needs {string.Join(" and ", missing.Select(m => $"{m.Def.Name.ToLowerInvariant()} at level {m.Need} (it has {m.Have})"))}. "
                    + (better.Prospects > (grade?.Prospects ?? 0) ? $"{better.Name} adds {better.Prospects} prospects to each intake." : "Its prospects start better."),
                    To("Youth academy"), "Youth academy"));
        }

        // the most worn-out facility
        var worst = club.Facilities.Where(f => f.Level > 0 && f.Condition < 0.5 && cat.Find(f.Key) is not null).MinBy(f => f.Condition);
        if (worst is not null && cat.Find(worst.Key) is { } def)
            Recommendations.Add(new Recommendation($"Refurbish the {def.Name.ToLowerInvariant()}",
                $"At {worst.Condition:0%} condition it gives {FacilityMaintenance.EffectShare(worst.Condition):0%} of what it would new.",
                To(PageOf(def)), PageOf(def)));

        // the masterplan and the payments
        var mine = world.Projects.Where(p => p.Club == id).ToList();
        var proposed = mine.Where(p => p.Status == ProjectStatus.Proposed).ToList();
        if (proposed.Count > 0)
            Recommendations.Add(new Recommendation("Decide on the masterplan",
                $"{proposed.Count} {(proposed.Count == 1 ? "proposal waits" : "proposals wait")} to be submitted, {Format.Money(proposed.Sum(p => p.Cost))} at their quotes; nothing is built or paid until then.",
                To("Projects"), "Projects"));
        long owed = mine.Sum(p => p.Owed);
        if (owed > club.Balance)
            Recommendations.Add(new Recommendation("Find the money for the building work",
                $"{Format.Money(owed)} is still to pay on approved projects and the club has {Format.Money(club.Balance)}.",
                To("Projects"), "Projects"));
    }
}
