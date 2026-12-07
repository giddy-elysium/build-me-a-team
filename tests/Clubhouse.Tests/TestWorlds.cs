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

    /// <summary>A world advanced to the day before the 1 June rollover of its first season.</summary>
    public static (World World, GameSimulator Sim) AtSeasonEnd(ulong seed = 1234)
    {
        var (w, sim) = New(seed);
        sim.AdvanceTo(new DateOnly(2027, 5, 31));
        return (w, sim);
    }
}
