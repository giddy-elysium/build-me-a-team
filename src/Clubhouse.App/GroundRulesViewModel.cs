using System.Collections.ObjectModel;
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

/// <summary>
/// Ground rules: the rules of the club's division, each against the ground (met, to fix by a date, being fixed, or
/// enforced, and what that costs), and the minimums a ground must meet to be promoted into the division above.
/// </summary>
public sealed class GroundRulesViewModel(ShellViewModel shell) : PageViewModel
{
    public override string Title => "Ground rules";

    public ObservableCollection<StatTile> Tiles { get; } = [];
    public ObservableCollection<GroundRuleRow> Rules { get; } = [];
    public ObservableCollection<GroundRuleRow> Entry { get; } = [];
    public string DivisionTitle { get; private set; } = "";
    public string EntryTitle { get; private set; } = "";
    public string EntryNote { get; private set; } = "";
    public string? Empty { get; private set; }

    public override void Refresh(World world)
    {
        Tiles.Clear();
        Rules.Clear();
        Entry.Clear();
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
        Tiles.Add(new StatTile("To fix", (club.GroundIssues.Count - enforced).ToString(System.Globalization.CultureInfo.InvariantCulture),
            due is null ? "Nothing due" : $"First deadline {Format.ShortDate(due.Deadline)}"));
        Tiles.Add(new StatTile("Enforced", enforced.ToString(System.Globalization.CultureInfo.InvariantCulture),
            GroundRules.SharingGround(club) ? "Home matches at a shared ground"
            : share < 1 ? $"The crowd is cut to {share:0%} of the seats" : enforced > 0 ? "Fined every month" : "No penalties"));

        // promotion: the minimums of the division above
        var above = world.Competitions.FirstOrDefault(c => c.Tier == tier - 1);
        if (above is null)
        {
            EntryTitle = "Promotion";
            EntryNote = "This is the top division.";
            Tiles.Add(new StatTile("Promotion", "Top division", "No division above"));
        }
        else
        {
            var fails = GroundRules.FailsEntry(world, id, above.Tier);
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
        OnPropertyChanged(nameof(Empty));
        OnPropertyChanged(nameof(DivisionTitle));
        OnPropertyChanged(nameof(EntryTitle));
        OnPropertyChanged(nameof(EntryNote));
    }

    GroundRuleRow Row(GroundRule r, int minimum, Club club, string status, string kind, string penalty)
    {
        string page = r.Kind == "facility" ? "Facilities" : "Stadium";
        return new GroundRuleRow(GroundRules.Title(r), GroundRules.Requirement(r, minimum), GroundRules.Have(club, r), status, kind,
            ProjectRow.Capital(penalty), kind is "good" or "info" ? null : new RelayCommand(() => shell.NavigateTo(page)), page);
    }
}
