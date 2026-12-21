using Clubhouse.Core.Careers;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Tests;

/// <summary>Repairs and refurbishment refused for each reason they can be.</summary>
public sealed class MaintenanceEdgeTests
{
    static (World World, Club Club) Rich()
    {
        var (w, _, club) = TestWorlds.WithCareer(2468);
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        foreach (var f in club.Facilities) f.Condition = 1;
        return (w, club);
    }

    static Facility Built(Club club) => club.Facilities.First(f => f.Level > 0 && f.Level < Catalogue.Current.Facility(f.Key).MaxLevel);

    [Fact(DisplayName = "Maintenance: a repair is refused for an unknown facility, one the ground lacks, one in good repair and one worn out")]
    public void Repair_refusals()
    {
        var (w, club) = Rich();
        Assert.Equal("There is no facility called 'moat'.", FacilityMaintenance.Repair(w, club.Id, "moat").Message);
        Assert.Equal("There is no facility called 'moat'.", FacilityMaintenance.Refurbish(w, club.Id, "moat").Message);

        var f = Built(club);
        club.Facilities.Remove(f);
        Assert.Equal("The ground doesn't have one yet.", FacilityMaintenance.Repair(w, club.Id, f.Key).Message);
        Assert.Equal("The ground doesn't have one yet.", FacilityMaintenance.Refurbish(w, club.Id, f.Key).Message);
        club.Facilities.Add(f);

        Assert.Equal("In good repair.", FacilityMaintenance.Repair(w, club.Id, f.Key).Message);
        f.Condition = 0.3;
        var worn = FacilityMaintenance.Repair(w, club.Id, f.Key);
        Assert.False(worn.Ok);
        Assert.EndsWith("it needs refurbishing, not repairs.", worn.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Maintenance: repairing and refurbishing are refused when the club can't pay, and refurbishing when a repair would do")]
    public void Money_and_fair_repair()
    {
        var (w, club) = Rich();
        var f = Built(club);
        f.Condition = 0.8;
        var fair = FacilityMaintenance.Refurbish(w, club.Id, f.Key);
        Assert.False(fair.Ok);
        Assert.StartsWith("In fair repair at", fair.Message, StringComparison.Ordinal);

        club.Balance = 0;
        Assert.StartsWith("It costs £", FacilityMaintenance.Repair(w, club.Id, f.Key).Message, StringComparison.Ordinal);
        f.Condition = 0.3;
        Assert.StartsWith("It costs £", FacilityMaintenance.Refurbish(w, club.Id, f.Key).Message, StringComparison.Ordinal);
        Assert.Equal(0.3, f.Condition);
    }

    [Fact(DisplayName = "Maintenance: a facility being built or refurbished can be neither repaired nor refurbished until the work is done")]
    public void Busy_facility()
    {
        var (w, club) = Rich();
        var f = Built(club);
        f.Condition = 0.3;
        Assert.True(FacilityMaintenance.Refurbish(w, club.Id, f.Key).Ok);
        Assert.StartsWith("Being refurbished, ready on", FacilityMaintenance.Repair(w, club.Id, f.Key).Message, StringComparison.Ordinal);
        Assert.StartsWith("Being refurbished, ready on", FacilityMaintenance.Refurbish(w, club.Id, f.Key).Message, StringComparison.Ordinal);

        var other = club.Facilities.First(o => o != f && StadiumFacilities.Next(w, club.Id, o.Key).Next is not null && o.Level > 0);
        other.Condition = 0.5;
        Assert.True(StadiumFacilities.Upgrade(w, club.Id, other.Key).Ok);
        Assert.StartsWith($"Level {other.Level + 1} is being built", FacilityMaintenance.Repair(w, club.Id, other.Key).Message, StringComparison.Ordinal);
        Assert.StartsWith($"Level {other.Level + 1} is being built", FacilityMaintenance.Refurbish(w, club.Id, other.Key).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Maintenance: refurbishing above the manager's authority asks the board, which can turn it down")]
    public void Refurbish_needs_the_board()
    {
        // a third-division club, whose manager's authority is smaller
        var (w, _) = TestWorlds.New(2468);
        var club = w.Clubs.First(c => w.Tier(c.Id) == 3);
        CareerCommands.Start(w, club.Id);
        club.Balance = 200_000_000;
        long authority = Stadium.Authority(w.Tier(club.Id));
        // the facility whose top level costs most, at its top level and worn out
        var def = Catalogue.Current.Facilities.MaxBy(d => d.Level(d.MaxLevel).Cost)!;
        var f = club.Facilities.FirstOrDefault(x => x.Key == def.Key);
        if (f is null) club.Facilities.Add(f = new Facility { Key = def.Key });
        f.Level = def.MaxLevel;
        f.Condition = 0.2;
        var (cost, _, why) = FacilityMaintenance.RefurbishQuote(w, club.Id, def.Key);
        Assert.Null(why);
        Assert.True(cost > authority, $"£{cost:N0} is within the £{authority:N0} authority");

        club.Board.Confidence = 10;
        var refused = FacilityMaintenance.Refurbish(w, club.Id, def.Key);
        Assert.False(refused.Ok);
        Assert.StartsWith("The board rejects it", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(w.Projects, p => p.Facility == def.Key);

        club.Board.Confidence = 80;
        var approved = FacilityMaintenance.Refurbish(w, club.Id, def.Key);
        Assert.True(approved.Ok, approved.Message);
        Assert.Contains("The board approves", approved.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Maintenance: each level of care is named, and costs and wears as it says")]
    public void Care_levels()
    {
        Assert.Equal(("Minimal", 0.6, 2.0), (FacilityMaintenance.Describe(MaintenanceLevel.Minimal).Name, FacilityMaintenance.CostFactor(MaintenanceLevel.Minimal), FacilityMaintenance.WearFactor(MaintenanceLevel.Minimal)));
        Assert.Equal(("Standard", 1.0, 1.0), (FacilityMaintenance.Describe(MaintenanceLevel.Standard).Name, FacilityMaintenance.CostFactor(MaintenanceLevel.Standard), FacilityMaintenance.WearFactor(MaintenanceLevel.Standard)));
        Assert.Equal(("Thorough", 1.5, 0.5), (FacilityMaintenance.Describe(MaintenanceLevel.Thorough).Name, FacilityMaintenance.CostFactor(MaintenanceLevel.Thorough), FacilityMaintenance.WearFactor(MaintenanceLevel.Thorough)));
        Assert.Equal(0.4, FacilityMaintenance.EffectShare(-1), 9);
        Assert.Equal(1.0, FacilityMaintenance.EffectShare(2), 9);
    }
}
