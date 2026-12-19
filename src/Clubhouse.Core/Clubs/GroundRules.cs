using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Core.Clubs;

/// <summary>
/// The leagues' ground rules (catalogue <see cref="Catalogue.GroundRules"/>). On the first of each month every ground is
/// checked against its division's rules. A rule it fails becomes an issue with a deadline (the rule's grace period). If
/// the ground still fails it by then, and no work to fix it is under way, the league enforces it: a safety rule cuts the
/// crowd the ground may hold, a rule about media, the pitch or access brings a fine every month, and too few seats or no
/// floodlights mean home matches at a shared ground. A club due promotion must meet the higher division's entry
/// minimums by the end of the season, or the next club up takes its place.
/// </summary>
/// <remarks>
/// A worn-out facility counts as a level lower. Clubs the computer runs fix what they fail, as far as their money and
/// board allow.
/// </remarks>
public static class GroundRules
{
    /// <summary>Each enforced safety rule cuts this share of the crowd the ground may hold.</summary>
    public const double CutPerRule = 0.15;
    /// <summary>However many safety rules are broken, the ground may hold at least this share.</summary>
    public const double MinimumShare = 0.5;
    /// <summary>The share of gate money a club that shares a ground pays as rent.</summary>
    public const double GroundShareRent = 0.4;

    /// <summary>The monthly fine for each enforced rule that carries one, by division.</summary>
    public static long Fine(int tier) => tier switch { 1 => 250_000, 2 => 50_000, 3 => 10_000, _ => 5_000 };

    /// <summary>Seats in the ground's built stands, open or not (seats closed for building work still count).</summary>
    public static int LicensedCapacity(Club club) => club.Stands.Where(s => s.IsBuilt).Sum(s => s.Capacity);

    /// <summary>A facility's level for the rules: a worn-out one counts a level lower.</summary>
    public static int RuleLevel(Club club, string key)
        => club.Facilities.FirstOrDefault(f => f.Key == key) is { } f ? f.Condition < FacilityMaintenance.WornOut ? f.Level - 1 : f.Level : 0;

    /// <summary>What the ground has, against a rule: seats, a floodlight level or a facility level.</summary>
    public static int Has(Club club, GroundRule rule) => rule.Kind switch
    {
        "capacity" => LicensedCapacity(club),
        "floodlights" => club.Ground.Floodlights,
        _ => rule.Facility is null ? 0 : RuleLevel(club, Catalogue.Current.Resolve(rule.Facility)),
    };

    /// <summary>Whether the ground meets a minimum.</summary>
    public static bool Meets(Club club, GroundRule rule, int minimum) => Has(club, rule) >= minimum;

    /// <summary>Work under way that would fix a rule: building seats, floodlights, or the facility.</summary>
    public static FacilityProject? Fixing(World world, ClubId clubId, GroundRule rule)
        => world.Projects.FirstOrDefault(p => p.Club == clubId && p.Status == ProjectStatus.InProgress && rule.Kind switch
        {
            "capacity" => p.Work is StadiumWork.Expand or StadiumWork.Tier or StadiumWork.Corner,
            "floodlights" => p.Work == StadiumWork.Floodlights,
            _ => p.Work == StadiumWork.Facility && rule.Facility is not null && p.Facility == Catalogue.Current.Resolve(rule.Facility),
        });

    /// <summary>What happens when a rule is enforced, in words.</summary>
    public static string Consequence(GroundRule rule, int tier) => rule.Consequence switch
    {
        "capacityCut" => $"the safety certificate cuts the crowd by {CutPerRule:0%}",
        "fine" => $"a fine of £{Fine(tier):N0} a month",
        _ => $"home matches at a shared ground, paying {GroundShareRent:0%} of the gate in rent",
    };

    /// <summary>
    /// A rule's title, made from what it checks so the two can't disagree: "At least 15,000 places",
    /// "Broadcast-standard floodlights", "Stewarding at level 6 (steward posts in every stand)". The catalogue's own
    /// name for a rule is only its key's reminder; players see this.
    /// </summary>
    public static string Title(GroundRule rule) => rule.Kind == "capacity" ? $"At least {Requirement(rule, rule.Value)}" : Requirement(rule, rule.Value);

    /// <summary>
    /// What a rule asks for, in words: "15,000 places" (every place in the built stands counts, standing or seated),
    /// "Broadcast-standard floodlights", "Stewarding at level 6 (steward posts in every stand)".
    /// </summary>
    public static string Requirement(GroundRule rule, int minimum) => rule.Kind switch
    {
        "capacity" => $"{minimum:N0} places",
        "floodlights" => minimum >= 2 ? "Broadcast-standard floodlights" : "Floodlights",
        _ => rule.Facility is not null && Catalogue.Current.Find(rule.Facility) is { } def
            ? $"{def.Name} at level {minimum} ({def.Level(minimum).Name.ToLowerInvariant()})" : $"Level {minimum}",
    };

    static string Lower(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];

    /// <summary>What the ground has against a rule, in words.</summary>
    public static string Have(Club club, GroundRule rule) => rule.Kind switch
    {
        "capacity" => $"{LicensedCapacity(club):N0} places",
        "floodlights" => club.Ground.Floodlights switch { 0 => "No floodlights", 1 => "Standard floodlights", _ => "Broadcast-standard floodlights" },
        _ => rule.Facility is not null && club.Facilities.FirstOrDefault(f => f.Key == Catalogue.Current.Resolve(rule.Facility)) is { } f
            ? f.Condition < FacilityMaintenance.WornOut ? $"Level {f.Level}, worn out (counts as {f.Level - 1})" : $"Level {f.Level}"
            : "None",
    };

    /// <summary>
    /// What meeting a rule would take (G10c): the next piece of work, what it costs and how long it takes at today's
    /// prices, the page it is ordered from, and whether more work follows it; or why it can't be quoted now.
    /// </summary>
    public sealed record Remedy(string Work, long Cost, int Days, string Page, bool More = false, string? Why = null);

    /// <summary>The first of next month: when the league next checks every ground against its rules.</summary>
    public static DateOnly NextInspection(DateOnly today) => new DateOnly(today.Year, today.Month, 1).AddMonths(1);

    /// <summary>
    /// What it would take for the ground to reach <paramref name="minimum"/> on a rule, or null if it already does:
    /// seats on the smallest open stand, the next set of floodlights, the facility's missing levels, or refurbishing a
    /// worn-out facility.
    /// </summary>
    public static Remedy? RemedyFor(World world, ClubId clubId, GroundRule rule, int minimum)
    {
        var club = world.Club(clubId);
        int has = Has(club, rule);
        if (has >= minimum) return null;
        switch (rule.Kind)
        {
            case "capacity":
                {
                    var (lo, hi) = Stadium.ExpansionLimits("seated");
                    int need = minimum - has;
                    int seats = Math.Clamp((need + 499) / 500 * 500, lo, hi);
                    var stand = club.Stands.Where(s => !s.IsCorner && s.Status == StandStatus.Open).MinBy(s => s.Capacity);
                    if (stand is null) return new Remedy($"{need:N0} more places", 0, 0, "Stadium", Why: "No stand is open to expand.");
                    var q = Stadium.Price(world, clubId, stand.Side, seats);
                    return new Remedy($"{seats:N0} more seats on the {stand.Name}", q.Cost, q.Days, "Stadium", More: seats < need);
                }
            case "floodlights":
                {
                    var (q, why) = Stadium.Plan(world, clubId, StandSide.West, StadiumWork.Floodlights);
                    string work = club.Ground.Floodlights == 0 ? "Floodlights" : "Broadcast-standard floodlights";
                    return q is null ? new Remedy(work, 0, 0, "Stadium", Why: why)
                        : new Remedy(work, q.Cost, q.Days, "Stadium", More: club.Ground.Floodlights + 1 < minimum);
                }
            default:
                {
                    if (rule.Facility is null || Catalogue.Current.Find(rule.Facility) is not { } def) return null;
                    string page = Catalogue.AcademyCategories.Any(c => c.Key == def.Category) ? "Youth academy"
                        : Catalogue.TrainingCategories.Any(c => c.Key == def.Category) ? "Training centre" : "Facilities";
                    int level = StadiumFacilities.LevelOf(club, def.Key);
                    if (level >= minimum)   // it is there but worn out: refurbishing brings it back
                    {
                        var (cost, days, refurbish) = FacilityMaintenance.RefurbishQuote(world, clubId, def.Key);
                        return new Remedy($"Refurbishing the {def.Name.ToLowerInvariant()}", cost, days, page, Why: refurbish);
                    }
                    var (next, why) = StadiumFacilities.Next(world, clubId, def.Key);
                    if (next is null) return new Remedy(StadiumFacilities.Describe(def, level + 1), 0, 0, page, Why: why);
                    return new Remedy(StadiumFacilities.Describe(def, level + 1), next.Cost, next.Days, page, More: level + 1 < minimum);
                }
        }
    }

    /// <summary>The share of its seats the ground may fill: less for each enforced safety rule.</summary>
    public static double CapacityShare(Club club)
    {
        int cut = 0;
        foreach (var i in club.GroundIssues)
            if (i.Enforced && Rule(i.Rule) is { Consequence: "capacityCut" }) cut++;
        return Math.Max(MinimumShare, 1 - CutPerRule * cut);
    }

    /// <summary>Whether the club plays its home matches at a shared ground.</summary>
    public static bool SharingGround(Club club) => club.GroundIssues.Any(i => i.Enforced && Rule(i.Rule) is { Consequence: "groundShare" });

    /// <summary>A rule by key, or null if the catalogue no longer has it.</summary>
    public static GroundRule? Rule(string key) => Catalogue.Current.GroundRules.FirstOrDefault(r => r.Key == key);

    /// <summary>The higher division's entry minimums the ground fails, counting work under way that would meet them.</summary>
    public static IReadOnlyList<GroundRule> FailsEntry(World world, ClubId clubId, int tier)
    {
        var club = world.Club(clubId);
        var fails = new List<GroundRule>();
        foreach (var rule in Catalogue.Current.RulesFor(tier).Where(r => r.Entry > 0))
        {
            int has = Has(club, rule);
            foreach (var p in world.Projects.Where(p => p.Club == clubId && p.Status == ProjectStatus.InProgress))
                if (rule.Kind == "capacity" && p.Work is StadiumWork.Expand or StadiumWork.Tier or StadiumWork.Corner) has += p.AddedSeats;
                else if (rule.Kind == "floodlights" && p.Work == StadiumWork.Floodlights) has++;
                else if (rule.Kind == "facility" && p.Work == StadiumWork.Facility && rule.Facility is not null && p.Facility == Catalogue.Current.Resolve(rule.Facility))
                    has = Math.Max(has, p.FacilityLevel);
            if (has < rule.Entry) fails.Add(rule);
        }
        return fails;
    }

    /// <summary>
    /// The first of the month: check every ground against its division's rules, start the clock on new failures, clear
    /// what has been fixed, enforce what is past its deadline (fining where the rule says), and let the clubs the computer
    /// runs fix what they can.
    /// </summary>
    public static void Monthly(World world)
    {
        var cat = Catalogue.Current;
        string month = $"{world.Date:yyyy-MM}";
        foreach (var club in world.Clubs)
        {
            int tier = world.Tier(club.Id);
            bool mine = world.Career?.Club == club.Id;
            var rules = cat.RulesFor(tier).ToList();
            var failing = rules.Where(r => !Meets(club, r, r.Value)).ToList();

            var met = club.GroundIssues.Where(i => failing.All(r => r.Key != i.Rule)).ToList();
            foreach (var i in met) club.GroundIssues.Remove(i);
            if (mine)
            {
                var fixedNames = met.Select(i => Rule(i.Rule)).Where(r => r is not null && r.Tier == tier).Select(r => r!.Name.ToLowerInvariant()).ToList();
                if (fixedNames.Count > 0)
                    Staffing.Notify(world, club.Id, InboxCategory.Finance, "Ground rules met", $"The ground now meets the league's rules on {string.Join(", ", fixedNames)}.");
            }

            var added = new List<GroundRule>();
            foreach (var r in failing.Where(r => club.GroundIssues.All(i => i.Rule != r.Key)))
            {
                club.GroundIssues.Add(new GroundIssue { Rule = r.Key, Since = world.Date, Deadline = world.Date.AddDays(r.GraceDays) });
                added.Add(r);
            }
            var order = rules.Select(r => r.Key).ToList();
            club.GroundIssues.Sort((a, b) => order.IndexOf(a.Rule).CompareTo(order.IndexOf(b.Rule)));
            if (mine && added.Count > 0)
                Staffing.Notify(world, club.Id, InboxCategory.Finance, "Ground rules: work needed",
                    "The league says the ground falls short: " + string.Join("; ", added.Select(r =>
                        $"{Lower(Title(r))} by {world.Date.AddDays(r.GraceDays):d MMM yyyy}, or {Consequence(r, tier)}")) + ".",
                    stops: true);

            var enforced = new List<GroundRule>();
            foreach (var i in club.GroundIssues)
            {
                var r = Rule(i.Rule)!;
                bool now = world.Date >= i.Deadline && Fixing(world, club.Id, r) is null;
                if (now && !i.Enforced) enforced.Add(r);
                i.Enforced = now;
            }
            if (mine && enforced.Count > 0)
                Staffing.Notify(world, club.Id, InboxCategory.Finance, "Ground rules enforced",
                    "The deadline has passed: " + string.Join("; ", enforced.Select(r => $"{Lower(Title(r))} means {Consequence(r, tier)}")) +
                    ". It lasts until the ground meets the rule, or work to meet it is under way.", stops: true);

            long fine = club.GroundIssues.Count(i => i.Enforced && Rule(i.Rule) is { Consequence: "fine" }) * Fine(tier);
            if (fine > 0) world.Post(club.Id, FinanceCategory.Fines, -fine, $"fines:{month}");

            if (!mine) AiFix(world, club, tier);
            else if (world.Date is { Month: 3, Day: 1 } && tier > 1 && FailsEntry(world, club.Id, tier - 1) is { Count: > 0 } missing)
                Staffing.Notify(world, club.Id, InboxCategory.Board, "Promotion: the ground isn't ready",
                    $"If we finish in the promotion places, the league will refuse us unless the ground has {string.Join(" and ", missing.Select(r => Requirement(r, r.Entry).ToLowerInvariant()))} by the end of the season. Work under way counts.");
        }
    }

    /// <summary>
    /// A club the computer runs fixes the rules it fails, and its division above's entry minimums, cheapest way first:
    /// one facility level, floodlights or an expansion at a time, within its authority (or with the board's yes) and a
    /// quarter of its money.
    /// </summary>
    static void AiFix(World world, Club club, int tier)
    {
        if (club.Balance <= 0) return;
        var cat = Catalogue.Current;
        var wanted = club.GroundIssues.Select(i => (Rule: Rule(i.Rule), Min: Rule(i.Rule)?.Value ?? 0)).Where(x => x.Rule is not null).ToList();
        if (tier > 1)
            foreach (var r in cat.RulesFor(tier - 1).Where(r => r.Entry > 0 && !Meets(club, r, r.Entry)))
                wanted.Add((r, r.Entry));
        foreach (var (rule, min) in wanted)
        {
            if (Fixing(world, club.Id, rule!) is not null) continue;
            long budget = club.Balance / 4;
            switch (rule!.Kind)
            {
                case "facility":
                    {
                        string key = cat.Resolve(rule.Facility!);
                        var f = club.Facilities.FirstOrDefault(x => x.Key == key);
                        if (f is not null && f.Level >= min && f.Condition < FacilityMaintenance.WornOut)
                        {
                            var (cost, _, why) = FacilityMaintenance.RefurbishQuote(world, club.Id, key);
                            if (why is null && cost <= budget) FacilityMaintenance.Refurbish(world, club.Id, key);
                        }
                        else if (StadiumFacilities.Next(world, club.Id, key).Next is { } next && next.Cost <= budget
                                 && (next.Cost <= Stadium.Authority(tier) || Stadium.BoardDecision(world, club.Id, next.Cost).Approved))
                            StadiumFacilities.Upgrade(world, club.Id, key, news: false);
                        break;
                    }
                case "floodlights":
                    if (Stadium.Plan(world, club.Id, StandSide.West, StadiumWork.Floodlights).Quote is { } q && q.Cost <= budget
                        && (q.Cost <= Stadium.Authority(tier) || Stadium.BoardDecision(world, club.Id, q.Cost).Approved))
                        Stadium.Build(world, club.Id, StandSide.West, StadiumWork.Floodlights);
                    break;
                case "capacity":
                    {
                        if (world.Projects.Any(p => p.Club == club.Id && p.Status == ProjectStatus.InProgress && Stadium.IsGroundProject(p))) break;
                        var (lo, hi) = Stadium.ExpansionLimits("seated");
                        int seats = Math.Clamp((min - LicensedCapacity(club) + 499) / 500 * 500, lo, hi);
                        var stand = club.Stands.Where(s => !s.IsCorner && s.Status == StandStatus.Open).MinBy(s => s.Capacity);
                        if (stand is null) break;
                        var quote = Stadium.Price(world, club.Id, stand.Side, seats);
                        if (quote.Cost <= budget && (quote.Cost <= Stadium.Authority(tier) || Stadium.BoardDecision(world, club.Id, quote.Cost).Approved))
                            Stadium.Expand(world, club.Id, stand.Side, seats);
                        break;
                    }
            }
        }
    }
}
