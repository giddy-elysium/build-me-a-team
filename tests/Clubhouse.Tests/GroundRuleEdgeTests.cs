using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Tests;

/// <summary>The ground rules' words and remedies at their edges: each division's fine, rules for no facility, worn-out facilities, closed stands.</summary>
public sealed class GroundRuleEdgeTests
{
    static (World World, Club Club) Career()
    {
        var (w, _, club) = TestWorlds.WithCareer(1357);
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        foreach (var f in club.Facilities) f.Condition = 1;
        return (w, club);
    }

    static GroundRule Shipped(string key) => GroundRules.Rule(key)!;

    static readonly int[] Tiers = [1, 2, 3, 4, 9];

    [Fact(DisplayName = "Ground rules: the monthly fine falls with the division, and the lowest serves every division below")]
    public void Fines_by_division()
    {
        Assert.Equal([250_000L, 50_000, 10_000, 5_000, 5_000], Tiers.Select(GroundRules.Fine));
        Assert.Null(GroundRules.Rule("t9-moat"));
    }

    [Fact(DisplayName = "Ground rules: a facility rule that names no facility, or one the catalogue lacks, asks for a bare level and has no remedy")]
    public void Rules_for_no_facility()
    {
        var (w, club) = Career();
        var none = new GroundRule("x", 2, "X", "facility", 3, "fine", 30);
        var unknown = none with { Facility = "moat" };
        Assert.Equal(0, GroundRules.Has(club, none));
        Assert.Equal("Level 3", GroundRules.Requirement(none, 3));
        Assert.Equal("Level 3", GroundRules.Requirement(unknown, 3));
        Assert.Equal("Level 3", GroundRules.Title(none));
        Assert.Equal("None", GroundRules.Have(club, none));
        Assert.Equal("None", GroundRules.Have(club, unknown));
        Assert.Null(GroundRules.RemedyFor(w, club.Id, none, 3));
        Assert.Null(GroundRules.RemedyFor(w, club.Id, unknown, 3));
        Assert.Null(GroundRules.Fixing(w, club.Id, none));
    }

    [Fact(DisplayName = "Ground rules: floodlights are described as none, standard or broadcast, and asked for as either")]
    public void Floodlight_words()
    {
        var (_, club) = Career();
        var rule = Shipped("t2-floodlights");
        Assert.Equal("Floodlights", GroundRules.Requirement(rule, 1));
        Assert.Equal("Broadcast-standard floodlights", GroundRules.Requirement(rule, 2));
        Assert.Equal("Broadcast-standard floodlights", GroundRules.Title(rule));
        foreach (var (level, words) in new[] { (0, "No floodlights"), (1, "Standard floodlights"), (2, "Broadcast-standard floodlights") })
        {
            club.Ground.Floodlights = level;
            Assert.Equal(words, GroundRules.Have(club, rule));
            Assert.Equal(level, GroundRules.Has(club, rule));
        }
        Assert.StartsWith("At least ", GroundRules.Title(Shipped("t2-capacity")), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Ground rules: a worn-out facility counts a level lower, says so, and its remedy is refurbishing it")]
    public void Worn_out_facility()
    {
        var (w, club) = Career();
        var rule = Shipped("t2-stewarding");
        var f = club.Facilities.FirstOrDefault(x => x.Key == "stewarding");
        if (f is null) club.Facilities.Add(f = new Facility { Key = "stewarding" });
        f.Level = rule.Value;
        f.Condition = 0.2;
        Assert.Equal(rule.Value - 1, GroundRules.RuleLevel(club, "stewarding"));
        Assert.Equal($"Level {rule.Value}, worn out (counts as {rule.Value - 1})", GroundRules.Have(club, rule));
        Assert.False(GroundRules.Meets(club, rule, rule.Value));
        var remedy = GroundRules.RemedyFor(w, club.Id, rule, rule.Value)!;
        Assert.StartsWith("Refurbishing the ", remedy.Work, StringComparison.Ordinal);
        Assert.Null(remedy.Why);
        Assert.Equal("Facilities", remedy.Page);
        Assert.True(remedy.Cost > 0);

        f.Condition = 1;
        Assert.Equal($"Level {rule.Value}", GroundRules.Have(club, rule));
        Assert.Null(GroundRules.RemedyFor(w, club.Id, rule, rule.Value));
        Assert.Equal(0, GroundRules.RuleLevel(club, "no-such-facility"));
    }

    [Fact(DisplayName = "Ground rules: a missing facility's remedy is its next level, and more work follows when it is levels short")]
    public void Missing_levels()
    {
        var (w, club) = Career();
        var rule = Shipped("t2-turnstiles");
        var f = club.Facilities.FirstOrDefault(x => x.Key == "turnstiles");
        if (f is null) club.Facilities.Add(f = new Facility { Key = "turnstiles" });
        f.Level = 1;
        var remedy = GroundRules.RemedyFor(w, club.Id, rule, rule.Value)!;
        Assert.True(remedy.More);
        Assert.True(remedy.Cost > 0);
        Assert.Null(remedy.Why);
        f.Level = rule.Value - 1;
        Assert.False(GroundRules.RemedyFor(w, club.Id, rule, rule.Value)!.More);

        // while it is being built the next level can't be quoted, and the work counts as fixing the rule
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, "turnstiles").Ok);
        var busy = GroundRules.RemedyFor(w, club.Id, rule, rule.Value)!;
        Assert.NotNull(busy.Why);
        Assert.Equal(0, busy.Cost);
        Assert.NotNull(GroundRules.Fixing(w, club.Id, rule));
    }

    [Fact(DisplayName = "Ground rules: with every stand closed there is no stand to expand; floodlights on order count as fixing the rule")]
    public void No_stand_and_floodlights_on_order()
    {
        var (w, club) = Career();
        var capacity = Shipped("t2-capacity") with { Value = 200_000 };
        var open = GroundRules.RemedyFor(w, club.Id, capacity, capacity.Value)!;
        Assert.Null(open.Why);
        Assert.True(open.More);
        foreach (var s in club.Stands) s.Status = StandStatus.UnderConstruction;
        var closed = GroundRules.RemedyFor(w, club.Id, capacity, capacity.Value)!;
        Assert.Equal("No stand is open to expand.", closed.Why);
        foreach (var s in club.Stands) s.Status = StandStatus.Open;

        var lights = Shipped("t2-floodlights");
        club.Ground.Floodlights = 0;
        var first = GroundRules.RemedyFor(w, club.Id, lights, 2)!;
        Assert.Equal(("Floodlights", true), (first.Work, first.More));
        club.Ground.Floodlights = 1;
        var second = GroundRules.RemedyFor(w, club.Id, lights, 2)!;
        Assert.Equal(("Broadcast-standard floodlights", false), (second.Work, second.More));
        Assert.True(Stadium.Build(w, club.Id, StandSide.West, StadiumWork.Floodlights).Ok);
        Assert.NotNull(GroundRules.Fixing(w, club.Id, lights));
        Assert.Null(GroundRules.Fixing(w, club.Id, capacity));
    }

    [Fact(DisplayName = "Ground rules: however many safety rules are enforced, the ground may still fill half its seats")]
    public void Capacity_share_floor()
    {
        var (_, club) = Career();
        Assert.Equal(1.0, GroundRules.CapacityShare(club));
        var cuts = Catalogue.Current.GroundRules.Where(r => r.Consequence == "capacityCut").ToList();
        Assert.True(cuts.Count >= 4);
        foreach (var r in cuts) club.GroundIssues.Add(new GroundIssue { Rule = r.Key, Enforced = true });
        club.GroundIssues.Add(new GroundIssue { Rule = "retired-rule", Enforced = true });
        Assert.Equal(GroundRules.MinimumShare, GroundRules.CapacityShare(club));
        Assert.False(GroundRules.SharingGround(club));
        club.GroundIssues.Add(new GroundIssue { Rule = "t2-capacity", Enforced = false });
        Assert.False(GroundRules.SharingGround(club));
        club.GroundIssues.Add(new GroundIssue { Rule = "t3-capacity", Enforced = true });
        Assert.True(GroundRules.SharingGround(club));
    }

    [Fact(DisplayName = "Ground rules: the next inspection is the first of next month, across the turn of the year")]
    public void Next_inspection()
    {
        Assert.Equal(new DateOnly(2027, 1, 1), GroundRules.NextInspection(new DateOnly(2026, 12, 31)));
        Assert.Equal(new DateOnly(2026, 9, 1), GroundRules.NextInspection(new DateOnly(2026, 8, 1)));
    }
}
