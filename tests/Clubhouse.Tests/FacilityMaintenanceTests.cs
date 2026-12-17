using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;
using Clubhouse.Core.Sessions;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 2c: facilities wear, are repaired and refurbished, and the operations team looks after them.</summary>
public sealed class FacilityMaintenanceTests
{
    /// <summary>A career club (second division) with money and a happy board, every facility as new.</summary>
    static (World World, Clubhouse.Core.Simulation.GameSimulator Sim, Club Club) Rich()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        foreach (var f in club.Facilities) f.Condition = 1;
        return (w, sim, club);
    }

    static (Facility Facility, FacilityDef Def) First(Club club)
    {
        var f = club.Facilities.First(f => f.Level > 0);
        return (f, Catalogue.Current.Facility(f.Key));
    }

    [Fact(DisplayName = "2c Facilities wear every month, faster with less care, and never below the floor")]
    public void Facilities_wear()
    {
        var (w, _, club) = Rich();
        club.MaintenanceDelegated = false;
        var (f, def) = First(club);

        FacilityMaintenance.Monthly(w);
        double standard = FacilityMaintenance.MonthlyWear(def, f.Level, MaintenanceLevel.Standard);
        Assert.Equal(Math.Round(1 - standard, 4), f.Condition, 6);
        // standard care wears from new to worn out over the level's lifespan
        Assert.Equal(1 - FacilityMaintenance.WornOut, standard * 12 * def.Level(f.Level).Lifespan, 6);
        Assert.Equal(2 * standard, FacilityMaintenance.MonthlyWear(def, f.Level, MaintenanceLevel.Minimal), 9);
        Assert.Equal(standard / 2, FacilityMaintenance.MonthlyWear(def, f.Level, MaintenanceLevel.Thorough), 9);

        f.Condition = FacilityMaintenance.Floor + 0.0001;
        FacilityMaintenance.Monthly(w);
        Assert.Equal(FacilityMaintenance.Floor, f.Condition, 6);
    }

    [Fact(DisplayName = "2c A facility going out of repair gives less, down to two thirds when worn out; care changes the upkeep")]
    public void Wear_costs_effect_and_care_costs_upkeep()
    {
        var (_, _, club) = Rich();
        club.Facilities.Clear();
        club.Facilities.Add(new Facility { Key = "solar", Level = 10, Condition = 1 });
        double full = FacilityEffects.Of(club, "costs.operating");
        club.Facilities[0].Condition = 0.4;
        Assert.Equal(full * 0.64, FacilityEffects.Of(club, "costs.operating"), 9);
        Assert.Equal(full * 0.64, FacilityEffects.All(club)["costs.operating"], 9);

        long standard = StadiumFacilities.UpkeepPerYear(club);
        club.Maintenance = MaintenanceLevel.Minimal;
        Assert.Equal((long)Math.Round(standard * 0.6), StadiumFacilities.UpkeepPerYear(club));
        club.Maintenance = MaintenanceLevel.Thorough;
        Assert.Equal((long)Math.Round(standard * 1.5), StadiumFacilities.UpkeepPerYear(club));
    }

    [Fact(DisplayName = "2c A repair brings a facility back to new at once, for a price that grows with the wear")]
    public void Repair()
    {
        var (w, _, club) = Rich();
        var (f, def) = First(club);
        Assert.Equal("In good repair.", FacilityMaintenance.RepairQuote(w, club.Id, f.Key).Why);

        f.Condition = 0.6;
        var (cost, why) = FacilityMaintenance.RepairQuote(w, club.Id, f.Key);
        Assert.Null(why);
        Assert.Equal(Math.Max(100, (long)Math.Round(def.Level(f.Level).Cost * 0.4 * 0.5 / 100) * 100), cost);
        long before = club.Balance;
        var r = FacilityMaintenance.Repair(w, club.Id, f.Key);
        Assert.True(r.Ok, r.Message);
        Assert.Equal((1.0, before - cost), (f.Condition, club.Balance));

        f.Condition = 0.3;
        Assert.StartsWith("Worn out at 30%", FacilityMaintenance.Repair(w, club.Id, f.Key).Message);
        Assert.Equal(0.3, f.Condition);
    }

    [Fact(DisplayName = "2c Refurbishing a worn facility is a project that keeps its level and brings it back to new")]
    public void Refurbish()
    {
        var (w, sim, club) = Rich();
        var (f, def) = First(club);
        int level = f.Level;
        var built = f.Built;
        Assert.StartsWith("In fair repair", FacilityMaintenance.Refurbish(w, club.Id, f.Key).Message);

        f.Condition = 0.3;
        var (cost, days, why) = FacilityMaintenance.RefurbishQuote(w, club.Id, f.Key);
        Assert.Null(why);
        Assert.Equal(Math.Max(7, def.Level(level).Days / 2), days);
        long before = club.Balance;
        var r = FacilityMaintenance.Refurbish(w, club.Id, f.Key);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(before - cost, club.Balance);
        var p = Assert.Single(w.Projects, x => x.Work == StadiumWork.Facility);
        Assert.Equal((FacilityMaintenance.Refurbishment, level), (p.Section, p.FacilityLevel));
        Assert.StartsWith("refurbishing the", StadiumFacilities.Describe(p));
        Assert.StartsWith("Being refurbished", StadiumFacilities.Next(w, club.Id, f.Key).Why);
        Assert.StartsWith("Being refurbished", FacilityMaintenance.Repair(w, club.Id, f.Key).Message);

        sim.AdvanceDays(days);
        Assert.Equal(ProjectStatus.Complete, p.Status);
        Assert.Equal((level, built), (f.Level, f.Built));
        Assert.True(f.Condition > 0.99);
        Assert.Contains(w.Career!.Inbox, i => i.Title == $"{def.Name} refurbished");
    }

    [Fact(DisplayName = "2c The operations team repairs worn facilities; without them the inbox says when one wears out")]
    public void Delegated_care()
    {
        var (w, _, club) = Rich();
        var (f, _) = First(club);
        f.Condition = 0.6;
        long before = club.Balance;
        FacilityMaintenance.Monthly(w);
        Assert.True(f.Condition > 0.99);
        Assert.True(club.Balance < before);
        Assert.Contains(w.Career!.Inbox, i => i.Title == "Facilities looked after");

        Assert.True(FacilityMaintenance.Set(w, club.Id, MaintenanceLevel.Minimal, delegated: false).Ok);
        f.Condition = FacilityMaintenance.WornOut + 0.0001;
        FacilityMaintenance.Monthly(w);
        Assert.True(f.Condition < FacilityMaintenance.WornOut);
        Assert.Contains(w.Career!.Inbox, i => i.Title == "Facilities worn out");
        Assert.DoesNotContain(w.Projects, p => p.Club == club.Id);
    }

    [Fact(DisplayName = "2c Each summer clubs the computer runs add a level or two to their facilities; yours is left alone")]
    public void Computer_clubs_upgrade()
    {
        var (w, _, club) = Rich();
        foreach (var c in w.Clubs.Where(c => c.Id != club.Id)) c.Balance = 50_000_000;
        FacilityMaintenance.AiUpgrades(w);
        var started = w.Projects.Where(p => p.Work == StadiumWork.Facility).GroupBy(p => p.Club).ToList();
        Assert.NotEmpty(started);
        Assert.All(started, g => Assert.InRange(g.Count(), 1, 2));
        Assert.DoesNotContain(started, g => g.Key == club.Id);
        Assert.All(started.SelectMany(g => g), p => Assert.True(p.Cost <= Stadium.Authority(w.Tier(p.Club))));
    }

    [Fact(DisplayName = "2c The level of care is saved and read back, older saves get standard care, and the commands replay")]
    public void Saved_and_replayed()
    {
        using var dir = new TempDir();
        var (w, _, club) = Rich();
        var session = new GameSession(w);
        Assert.True(session.Execute(new SetMaintenance(MaintenanceLevel.Thorough, false)).Ok);
        club.Facilities.First(f => f.Level > 0).Condition = 0.5;
        Assert.True(session.Execute(new RepairFacility(club.Facilities.First(f => f.Level > 0).Key)).Ok);
        var meta = SaveFile.Write(w, dir.File("c.db"), "test", new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc));
        var (back, _) = SaveFile.Read(dir.File("c.db"));
        Assert.Equal(meta.WorldHash, back.ComputeHash());
        Assert.Null(WorldComparer.FirstDifference(w, back));
        Assert.Equal((MaintenanceLevel.Thorough, false), (back.Club(club.Id).Maintenance, back.Club(club.Id).MaintenanceDelegated));

        foreach (var (command, name) in new (GameCommand, string)[]
                 {
                     (new RepairFacility("solar"), "repair-facility"), (new RefurbishFacility("solar"), "refurbish-facility"),
                     (new SetMaintenance(MaintenanceLevel.Minimal, true), "set-maintenance"),
                 })
        {
            string json = System.Text.Json.JsonSerializer.Serialize(command);
            Assert.Contains(name, json);
            Assert.Equal(command, System.Text.Json.JsonSerializer.Deserialize<GameCommand>(json));
        }

        string old = dir.File("old.db");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "golden", "v2-infra-1a.db"), old);
        var (migrated, _) = SaveFile.Read(old);
        Assert.All(migrated.Clubs, c => Assert.Equal((MaintenanceLevel.Standard, true), (c.Maintenance, c.MaintenanceDelegated)));
    }

    [Fact(DisplayName = "2c The Facilities page repairs and refurbishes the chosen facility and sets the level of care")]
    public async Task Facilities_page()
    {
        using var dir = new TempDir();
        using var worker = new GameWorker();
        var (shell, _) = await AppTests.NewCareer(new CareerStore(dir.Path), worker);
        using var _shell = shell;
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        var f = club.Facilities.First(f => f.Level > 0);
        f.Condition = 0.5;
        var page = shell.Facilities;
        shell.NavigateTo("Facilities");
        page.Refresh(shell.World);

        Assert.Contains("due a repair", page.Wearing);
        Assert.Equal("Standard", page.CareLevel?.Name);
        Assert.True(page.Delegated);
        page.Groups.SelectMany(g => g.Rows).Single(r => r.Key == f.Key).Pick!.Execute(null);
        Assert.True(page.CanRepair);
        Assert.True(page.CanRefurbish);
        Assert.Equal("warn", page.CareKind);
        Assert.StartsWith("Worn at 50%", page.CareNote);

        await page.RepairCommand.ExecuteAsync(null);
        Assert.Equal("good", page.FeedbackKind);
        Assert.Equal(1.0, f.Condition);
        Assert.False(page.CanRepair);

        page.CareLevel = page.CareLevels.Single(c => c.Name == "Thorough");
        page.Delegated = false;
        await page.ApplyCareCommand.ExecuteAsync(null);
        Assert.Equal("good", page.FeedbackKind);
        Assert.Equal((MaintenanceLevel.Thorough, false), (club.Maintenance, club.MaintenanceDelegated));
    }
}
