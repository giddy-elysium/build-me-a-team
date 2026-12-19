using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Estate;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Tests;

/// <summary>Grounds 2.0 slice G7c: football-operations buildings on the estate.</summary>
public sealed class EstateFootballTests
{
    static BuildingDef Def(string key) => Catalogue.Current.FindBuilding(key)!;

    [Fact(DisplayName = "G7c A reserve ground, a scouting headquarters and player accommodation work through channels the game already uses")]
    public void Catalogue_entries()
    {
        foreach (var key in new[] { "reserve-ground", "scouting-hq", "player-accommodation" })
        {
            var def = Def(key);
            Assert.Equal("football", def.Category);
            Assert.Null(def.Revenue);
            Assert.NotEmpty(def.Gives);
            Assert.All(def.Gives, e => Assert.Contains(e.Channel, FacilityEffects.Live));
        }
        Assert.Empty(Catalogue.Current.Check());
    }

    [Theory(DisplayName = "G7c Each football building, once open, lifts what it feeds for the club that has it")]
    [InlineData("reserve-ground")]
    [InlineData("scouting-hq")]
    [InlineData("player-accommodation")]
    public void Effects(string key)
    {
        var (w, _, club) = TestWorlds.WithCareer();
        var def = Def(key);
        var specs = new[] { TrainingCentre.Development, TrainingCentre.Injuries, Academy.Quality, Academy.Reach, Academy.Retention }
            .Where(s => def.Gives.Any(e => e.Channel == s.Channel)).ToList();
        Assert.NotEmpty(specs);
        var before = specs.Select(s => ChannelCurve.Gain(w, club.Id, s)).ToList();
        var map = EstateMap.Of(w, club);
        club.Buildings.Add(new EstateBuilding { Key = key, X = map.Ground.X, Y = map.Ground.Y - 5, Built = w.Date, Condition = 1 });
        for (int i = 0; i < specs.Count; i++)
            Assert.True(ChannelCurve.Gain(w, club.Id, specs[i]) > before[i], $"{key} {specs[i].Channel}");
        Assert.Equal(def.Upkeep, EstateBuildings.UpkeepPerYear(club));
    }
}
