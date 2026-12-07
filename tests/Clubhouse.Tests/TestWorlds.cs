using Clubhouse.Core.Careers;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Tests;

internal static class TestWorlds
{
    public static (World World, GameSimulator Sim) New(ulong seed = 1234, bool parallel = true)
    {
        var w = WorldGenerator.Generate(seed);
        return (w, new GameSimulator(w, new SimulationOptions(parallel)));
    }

    /// <summary>A new world where the player manages the first club of the second tier, with every department Automatic.</summary>
    public static (World World, GameSimulator Sim, Club Club) WithCareer(ulong seed = 1234)
    {
        var (w, sim) = New(seed);
        var club = w.Club(w.Competitions[1].Clubs[0]);
        CareerCommands.Start(w, club.Id);
        return (w, sim, club);
    }

    /// <summary>A world advanced to the day before the 1 June rollover of its first season.</summary>
    public static (World World, GameSimulator Sim) AtSeasonEnd(ulong seed = 1234)
    {
        var (w, sim) = New(seed);
        sim.AdvanceTo(new DateOnly(2027, 5, 31));
        return (w, sim);
    }
}
