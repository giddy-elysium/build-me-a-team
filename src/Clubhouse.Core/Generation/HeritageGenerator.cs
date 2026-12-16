using System.Globalization;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Random;

namespace Clubhouse.Core.Generation;

/// <summary>
/// Each club's history before the save began: when it was founded, a few old honours, the grounds it played at
/// before, and some players and managers of note. Made from the world's seed and each club's id and name alone, so a
/// save made before heritage existed gets the same history as a new world would.
/// </summary>
public static class HeritageGenerator
{
    /// <summary>The first season any world plays (2026/27): generated history ends before it.</summary>
    public const int FirstSeason = 2026;

    static readonly string[] Streets = ["Station", "Mill", "Church", "Victoria", "Albert", "Brook", "Chapel", "Castle", "Market", "Priory", "Bridge", "Forge"];
    static readonly string[] Grounds = ["Road", "Lane", "Park", "Meadow", "Field", "Recreation Ground"];
    static readonly string[] Roles = ["goalkeeper", "defender", "midfielder", "forward"];

    /// <summary>Generate every club's history, in club order, each club's oldest first.</summary>
    public static void Generate(World world)
    {
        world.Heritage.Clear();
        // Club ids are given out division by division, top first, and never change: the earlier the id, the bigger
        // the club was when the world began, whatever has happened since.
        int n = world.Clubs.Count;
        foreach (var club in world.Clubs)
        {
            int size = club.Id.Value < n / 4 ? 1 : club.Id.Value < n / 2 ? 2 : 3;
            world.Heritage.AddRange(For(world.Seed, club, size));
        }
    }

    static string Season(int year) => string.Create(CultureInfo.InvariantCulture, $"{year}/{(year + 1) % 100:00}");

    static List<HeritageItem> For(ulong seed, Club club, int size)
    {
        var rng = Rng.For(seed, "heritage", club.Id.Value);
        var items = new List<HeritageItem>();
        int founded = 1865 + rng.Next(0, 60);
        items.Add(new HeritageItem(club.Id, founded, HeritageKind.Founded, $"{club.Name} founded"));

        // Grounds before this one: one or two, each left for the next.
        int grounds = rng.Next(1, 3), year = founded;
        for (int i = 0; i < grounds; i++)
        {
            int left = Math.Min(FirstSeason - 1, year + rng.Next(8, 40));
            string name = $"{rng.Pick(Streets)} {rng.Pick(Grounds)}";
            items.Add(new HeritageItem(club.Id, left, HeritageKind.FormerGround, $"Played at {name} from {year} until {left}"));
            year = left;
        }

        // Honours: more for clubs with a bigger past.
        int honours = size switch { 1 => rng.Next(2, 6), 2 => rng.Next(1, 4), _ => rng.Next(0, 3) };
        var won = new SortedSet<int>();
        while (won.Count < honours) won.Add(rng.Next(founded + 20, FirstSeason));
        foreach (int y in won)
        {
            string what = rng.PickWeighted([3.0, 2.0, 3.0, 2.0]) switch { 0 => "League champions", 1 => "League runners-up", 2 => "Cup winners", _ => "Promoted" };
            items.Add(new HeritageItem(club.Id, y, HeritageKind.Honour, $"{what}, {Season(y)}"));
        }

        // Players of note: a long career at the club, ending at the latest a few seasons before the save.
        int players = rng.Next(3, 6);
        for (int i = 0; i < players; i++)
        {
            int from = rng.Next(founded + 10, FirstSeason - 12), to = Math.Min(FirstSeason - 2, from + rng.Next(6, 16));
            int role = rng.PickWeighted([1.0, 3.0, 3.0, 3.0]);
            int apps = (to - from) * rng.Next(25, 42);
            int goals = role switch { 0 => 0, 1 => apps / rng.Next(15, 40), 2 => apps / rng.Next(5, 12), _ => apps / rng.Next(2, 4) };
            string name = $"{rng.Pick(WorldGenerator.FirstNames)} {rng.Pick(WorldGenerator.LastNames)}";
            // Invariant numbers: the text is part of the world's hash, which must not depend on the machine's language.
            string record = role == 0
                ? string.Create(CultureInfo.InvariantCulture, $"{apps:N0} appearances")
                : string.Create(CultureInfo.InvariantCulture, $"{apps:N0} appearances and {goals:N0} goals");
            items.Add(new HeritageItem(club.Id, from, HeritageKind.HistoricPlayer, $"{name}, {Roles[role]}, {from} to {to}: {record}"));
        }

        // Managers of note.
        int managers = rng.Next(1, 3);
        for (int i = 0; i < managers; i++)
        {
            int from = rng.Next(founded + 20, FirstSeason - 6), to = Math.Min(FirstSeason - 1, from + rng.Next(4, 15));
            string name = $"{rng.Pick(WorldGenerator.FirstNames)} {rng.Pick(WorldGenerator.LastNames)}";
            items.Add(new HeritageItem(club.Id, from, HeritageKind.HistoricManager, $"{name}, manager from {from} to {to}"));
        }

        return [.. items.OrderBy(x => x.Year).ThenBy(x => x.Kind)];
    }
}
