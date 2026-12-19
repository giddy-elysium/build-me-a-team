using System.Collections.ObjectModel;
using System.Globalization;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using CommunityToolkit.Mvvm.Input;

namespace Clubhouse.App;

/// <summary>One ground rule against the ground: what it asks, what the ground has, where it stands and what breaking it costs.</summary>
public sealed record GroundRuleRow(string Name, string Needs, string Has, string Status, string StatusKind, string Penalty, IRelayCommand? Go = null, string Where = "")
{
    public bool HasGo => Go is not null;
}

/// <summary>A date the league looks at the ground (G10c): the monthly inspection, a deadline, the promotion check.</summary>
public sealed record InspectionRow(string Date, string Title, string Detail, string Kind);

/// <summary>One requirement now and in the division above, against what the ground has (G10c).</summary>
public sealed record CompareRow(string Name, string Now, string Next, string Has, string Status, string Kind);

/// <summary>
/// Something to do about a rule (G10c): the work and its quote, whether it is in time, and a link to the page where it is
/// ordered (or to Projects, for work already under way).
/// </summary>
public sealed record LicenceAction(string When, string Title, string Detail, string Kind, IRelayCommand Go, string Where);

/// <summary>
/// Ground rules as a licensing dashboard: whether the ground is licensed for its division, when the league next looks
/// at it, the division's rules against the ground (met, to fix by a date, being fixed, or enforced, and what that costs),
/// each requirement now against the division above, what to build to meet each rule with a quote and a link, and the
/// minimums a ground must meet to be promoted.
/// </summary>
public sealed class GroundRulesViewModel(ShellViewModel shell) : PageViewModel
{
    public override string Title => "Ground rules";

    public ObservableCollection<StatTile> Tiles { get; } = [];
    public ObservableCollection<GroundRuleRow> Rules { get; } = [];
    public ObservableCollection<GroundRuleRow> Entry { get; } = [];
    public ObservableCollection<InspectionRow> Inspections { get; } = [];
    public ObservableCollection<CompareRow> Compare { get; } = [];
    public ObservableCollection<LicenceAction> Actions { get; } = [];
    public string DivisionTitle { get; private set; } = "";
    public string EntryTitle { get; private set; } = "";
    public string EntryNote { get; private set; } = "";
    /// <summary>The ground's licence for its division, in a sentence, and its badge kind.</summary>
    public string Licence { get; private set; } = "";
    public string LicenceKind { get; private set; } = "good";
    public string CompareTitle { get; private set; } = "";
    public string CompareNote { get; private set; } = "";
    public bool HasCompare => Compare.Count > 0;
    public string? Empty { get; private set; }

    public override void Refresh(World world)
    {
        Tiles.Clear();
        Rules.Clear();
        Entry.Clear();
        Inspections.Clear();
        Compare.Clear();
        Actions.Clear();
        if (world.Career?.Club is not { } id)
        {
            Empty = "You are not managing a club.";
            OnPropertyChanged(nameof(Empty));
            return;
        }
        Empty = null;
        var club = world.Club(id);
        var comp = world.Competition(club.Competition);
        int tier = comp.Tier;
        var cat = Catalogue.Current;

        var rules = cat.RulesFor(tier).ToList();
        foreach (var r in rules)
        {
            var issue = club.GroundIssues.FirstOrDefault(i => i.Rule == r.Key);
            var fixing = GroundRules.Fixing(world, id, r);
            bool meets = GroundRules.Meets(club, r, r.Value);
            var (status, kind) = meets && issue is not { Enforced: true } ? ("Met", "good")
                : meets ? ("Met: the league lifts it on the 1st", "info")
                : issue is null ? ("Short: the league checks on the 1st", "warn")
                : issue.Enforced ? ("Enforced", "bad")
                : fixing is not null ? ($"Being fixed, ready {Format.ShortDate(fixing.End)}", "info")
                : ($"Fix by {Format.ShortDate(issue.Deadline)}", "warn");
            Rules.Add(Row(r, r.Value, club, status, kind, GroundRules.Consequence(r, tier)));
        }
        DivisionTitle = $"{comp.Name}: the league's rules";

        int enforced = club.GroundIssues.Count(i => i.Enforced);
        var due = club.GroundIssues.Where(i => !i.Enforced).OrderBy(i => i.Deadline).FirstOrDefault();
        double share = GroundRules.CapacityShare(club);
        Tiles.Add(new StatTile("Rules met", $"{rules.Count - club.GroundIssues.Count} of {rules.Count}", $"The rules of {comp.Name}"));
        Tiles.Add(new StatTile("To fix", (club.GroundIssues.Count - enforced).ToString(CultureInfo.InvariantCulture),
            due is null ? "Nothing due" : $"First deadline {Format.ShortDate(due.Deadline)}"));
        Tiles.Add(new StatTile("Enforced", enforced.ToString(CultureInfo.InvariantCulture),
            GroundRules.SharingGround(club) ? "Home matches at a shared ground"
            : share < 1 ? $"The crowd is cut to {share:0%} of the seats" : enforced > 0 ? "Fined every month" : "No penalties"));

        // ---- the licence, in a sentence
        int shortNow = rules.Count(r => !GroundRules.Meets(club, r, r.Value));
        (Licence, LicenceKind) = enforced > 0
            ? ($"Licensed with penalties: {enforced} of {comp.Name}'s rules {(enforced == 1 ? "is" : "are")} enforced against the ground until it meets {(enforced == 1 ? "it" : "them")}, or work to meet {(enforced == 1 ? "it" : "them")} is under way.", "bad")
            : shortNow > 0
                ? ($"Licensed on conditions: the ground falls short of {shortNow} of {comp.Name}'s rules" + (due is null ? ", which the league will note at its next inspection." : $", the first to be met by {Format.ShortDate(due.Deadline)}."), "warn")
                : ($"Licensed: the ground meets every one of {comp.Name}'s {rules.Count} rules.", "good");

        // promotion: the minimums of the division above
        var above = world.Competitions.FirstOrDefault(c => c.Tier == tier - 1);
        IReadOnlyList<GroundRule> fails = [];
        if (above is null)
        {
            EntryTitle = "Promotion";
            EntryNote = "This is the top division.";
            Tiles.Add(new StatTile("Promotion", "Top division", "No division above"));
        }
        else
        {
            fails = GroundRules.FailsEntry(world, id, above.Tier);
            EntryTitle = $"To be promoted to {above.Name}";
            EntryNote = "A club that finishes in the promotion places but whose ground misses one of these by the end of the season stays down, and the next club goes up. Work under way counts.";
            foreach (var r in cat.RulesFor(above.Tier).Where(r => r.Entry > 0))
            {
                bool ok = fails.All(f => f.Key != r.Key);
                Entry.Add(Row(r, r.Entry, club, ok ? "Met" : "Not met", ok ? "good" : "bad", "Promotion refused"));
            }
            Tiles.Add(new StatTile("Promotion", fails.Count == 0 ? "Ground ready" : "Ground not ready",
                fails.Count == 0 ? $"Meets {above.Name}'s minimums" : $"{fails.Count} of {above.Name}'s minimums missed"));
        }

        Dashboard(world, club, comp, rules, above, fails);
        OnPropertyChanged(nameof(Empty));
        OnPropertyChanged(nameof(DivisionTitle));
        OnPropertyChanged(nameof(EntryTitle));
        OnPropertyChanged(nameof(EntryNote));
        OnPropertyChanged(nameof(Licence));
        OnPropertyChanged(nameof(LicenceKind));
        OnPropertyChanged(nameof(CompareTitle));
        OnPropertyChanged(nameof(CompareNote));
        OnPropertyChanged(nameof(HasCompare));
    }

    /// <summary>The licensing dashboard: the league's dates, now against the division above, and what to do.</summary>
    void Dashboard(World world, Club club, Core.Competition.LeagueCompetition comp, List<GroundRule> rules, Core.Competition.LeagueCompetition? above,
                   IReadOnlyList<GroundRule> fails)
    {
        var id = club.Id;
        int tier = comp.Tier;
        var today = world.Date;

        // ---- inspections: the monthly check, each deadline, and the promotion dates
        var dates = new List<(DateOnly Date, InspectionRow Row)>();
        var next = GroundRules.NextInspection(today);
        int shortNow = rules.Count(r => !GroundRules.Meets(club, r, r.Value));
        dates.Add((next, new InspectionRow(Format.ShortDate(next), "Monthly inspection",
            shortNow == 0 ? $"The league checks the ground against {comp.Name}'s rules, as it does on the 1st of every month. Today it meets them all."
                          : $"The league checks the ground against {comp.Name}'s rules. Today it is short of {shortNow}; a new shortfall gets a deadline, and one past its deadline is enforced.",
            shortNow == 0 ? "good" : "warn")));
        foreach (var issue in club.GroundIssues)
        {
            if (GroundRules.Rule(issue.Rule) is not { } r) continue;
            var fixing = GroundRules.Fixing(world, id, r);
            string title = GroundRules.Title(r);
            if (issue.Enforced)
                dates.Add((issue.Deadline, new InspectionRow(Format.ShortDate(issue.Deadline), $"Enforced: {title}",
                    $"Past its deadline: {GroundRules.Consequence(r, tier)}, until the ground meets it or work to meet it is under way.", "bad")));
            else
                dates.Add((issue.Deadline, new InspectionRow(Format.ShortDate(issue.Deadline), $"Deadline: {title}",
                    fixing is not null ? $"Work under way ({Projects.Describe(fixing)}, ready {Format.ShortDate(fixing.End)}) holds off the penalty."
                                       : $"If the ground still falls short by then, {GroundRules.Consequence(r, tier)}.", fixing is not null ? "info" : "warn")));
        }
        if (above is not null)
        {
            var warning = new DateOnly(world.SeasonYear + 1, 3, 1);
            if (today < warning)
                dates.Add((warning, new InspectionRow(Format.ShortDate(warning), "Promotion warning",
                    $"The league tells clubs in the promotion race whose ground would miss {above.Name}'s minimums.", fails.Count == 0 ? "neutral" : "warn")));
            var end = new DateOnly(world.SeasonYear + 1, 6, 1);
            if (today < end)
                dates.Add((end, new InspectionRow(Format.ShortDate(end), "Promotion check",
                    fails.Count == 0 ? $"At the season's end the ground is checked against {above.Name}'s minimums. It meets them today."
                                     : $"At the season's end the ground is checked against {above.Name}'s minimums. Today it misses {fails.Count}: a club promoted with them missing stays down.",
                    fails.Count == 0 ? "good" : "bad")));
        }
        foreach (var (_, row) in dates.OrderBy(d => d.Date)) Inspections.Add(row);

        // ---- now against the division above: every requirement either division has
        if (above is null)
        {
            CompareTitle = "Now against the division above";
            CompareNote = $"{comp.Name} is the top division: there is no division above to compare with.";
        }
        else
        {
            CompareTitle = $"{comp.Name} now, against {above.Name}";
            CompareNote = $"What {above.Name} asks of a ground: its entry minimums to be promoted at all, and its full rules, to be met within their deadlines once there.";
            var upper = Catalogue.Current.RulesFor(above.Tier).ToList();
            var keys = rules.Concat(upper).Select(Key).Distinct().ToList();
            foreach (string key in keys)
            {
                var now = rules.FirstOrDefault(r => Key(r) == key);
                var up = upper.FirstOrDefault(r => Key(r) == key);
                var any = now ?? up!;
                bool meetsNow = now is null || GroundRules.Meets(club, now, now.Value);
                bool meetsEntry = up is null || up.Entry == 0 || GroundRules.Meets(club, up, up.Entry);
                bool meetsNext = up is null || GroundRules.Meets(club, up, up.Value);
                string nextText = up is null ? "No rule"
                    : up.Entry > 0 && up.Entry != up.Value ? $"{GroundRules.Requirement(up, up.Value)} (to be promoted: {GroundRules.Requirement(up, up.Entry)})"
                    : GroundRules.Requirement(up, up.Value) + (up.Entry > 0 ? " (also to be promoted)" : "");
                var (status, kind) = !meetsNow ? ("Short now", "bad")
                    : !meetsEntry ? ("Short for promotion", "bad")
                    : !meetsNext ? ("Short once promoted", "warn")
                    : ("Ready for both", "good");
                Compare.Add(new CompareRow(Name(any), now is null ? "No rule" : GroundRules.Requirement(now, now.Value), nextText,
                    GroundRules.Have(club, any), status, kind));
            }
        }

        // ---- what to do: the rules short now, then promotion's minimums, then the division above's rules
        var done = new Dictionary<string, int>();
        void Act(string when, GroundRule r, int minimum, DateOnly? deadline, string urgent)
        {
            if (done.TryGetValue(Key(r), out int had) && had >= minimum) return;
            done[Key(r)] = minimum;
            if (GroundRules.Fixing(world, id, r) is { } fixing && when == "Now")
            {
                Actions.Add(new LicenceAction(when, $"{GroundRules.Requirement(r, minimum)}: being built",
                    $"{ProjectRow.Capital(Projects.Describe(fixing))}, ready {Format.ShortDate(fixing.End)}. While it is under way the league holds off.",
                    "info", new RelayCommand(() => shell.NavigateTo("Projects")), "Projects"));
                return;
            }
            if (GroundRules.RemedyFor(world, id, r, minimum) is not { } fix) return;
            string detail;
            string kind = urgent;
            if (fix.Why is { } why) detail = $"{fix.Work}: {why}";
            else
            {
                var ready = today.AddDays(fix.Days);
                detail = $"{fix.Work}: {Format.Money(fix.Cost)}, {fix.Days} days, ready about {Format.ShortDate(ready)}"
                         + (fix.More ? ", with more work after it to reach the minimum" : "") + ".";
                if (deadline is { } by)
                    detail += ready <= by ? $" That is in time for {Format.ShortDate(by)}." : $" That is after {Format.ShortDate(by)}, but work under way holds off the penalty.";
                if (fix.Cost > club.Balance) detail += $" The club has {Format.Money(club.Balance)}.";
            }
            Actions.Add(new LicenceAction(when, $"{GroundRules.Requirement(r, minimum)} (the ground has {GroundRules.Have(club, r).ToLowerInvariant()})",
                detail, kind, new RelayCommand(() => shell.NavigateTo(fix.Page)), fix.Page));
        }
        foreach (var r in rules.Where(r => !GroundRules.Meets(club, r, r.Value)))
            Act("Now", r, r.Value, club.GroundIssues.FirstOrDefault(i => i.Rule == r.Key)?.Deadline, "bad");
        if (above is not null)
        {
            var end = new DateOnly(world.SeasonYear + 1, 6, 1);
            foreach (var r in fails) Act("For promotion", r, r.Entry, today < end ? end : null, "warn");
            foreach (var r in Catalogue.Current.RulesFor(above.Tier).Where(r => !GroundRules.Meets(club, r, r.Value)))
                Act($"In {above.Name}", r, r.Value, null, "neutral");
        }
    }

    /// <summary>What a rule is about, so a rule in one division can be matched with the same in another.</summary>
    static string Key(GroundRule r) => r.Kind == "facility" && r.Facility is { } f ? $"facility:{Catalogue.Current.Resolve(f)}" : r.Kind;

    static string Name(GroundRule r) => r.Kind switch
    {
        "capacity" => "Capacity",
        "floodlights" => "Floodlights",
        _ => r.Facility is not null && Catalogue.Current.Find(r.Facility) is { } def ? def.Name : r.Name,
    };

    GroundRuleRow Row(GroundRule r, int minimum, Club club, string status, string kind, string penalty)
    {
        string page = r.Kind == "facility" ? "Facilities" : "Stadium";
        return new GroundRuleRow(GroundRules.Title(r), GroundRules.Requirement(r, minimum), GroundRules.Have(club, r), status, kind,
            ProjectRow.Capital(penalty), kind is "good" or "info" ? null : new RelayCommand(() => shell.NavigateTo(page)), page);
    }
}
