using Clubhouse.Core.Boards;
using Clubhouse.Core.Careers;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Competition;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Random;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Core.Generation;

/// <summary>
/// Generates the fictional starting database. A starting database is separate from career state:
/// a career begins from a copy of its output and never writes back to it.
/// </summary>
public static class WorldGenerator
{
    public sealed record Options(int[] DivisionSizes, int SquadSize = 26, int FreeManagers = 20)
    {
        public static readonly Options Default = new([20, 24, 24]);
    }

    private static readonly string[] Prefixes =
    [
        "Ash", "Bram", "Cal", "Dun", "Elm", "Fen", "Gar", "Hal", "Ivel", "Kel", "Lang", "Mar", "Nor", "Oak",
        "Pen", "Quarr", "Red", "Sal", "Thorn", "Ux", "Wen", "Yar", "Brack", "Corr", "Dray", "Eld", "Frith",
        "Glen", "Holm", "Ingle", "Kirk", "Lyn", "Mill", "Ness", "Ock", "Pell", "Rook", "Stan", "Tarn", "Vale",
    ];
    private static readonly string[] Suffixes =
    [
        "bridge", "ford", "ham", "ton", "wick", "mouth", "field", "by", "stead", "worth", "combe", "minster", "dale", "port",
    ];
    private static readonly string[] ClubSuffixes =
    [
        "United", "Town", "City", "Rovers", "Athletic", "Wanderers", "Rangers", "County", "FC", "Borough", "Harriers", "Villa",
    ];
    internal static readonly string[] FirstNames =
    [
        "Aaron", "Adam", "Alfie", "Ben", "Callum", "Charlie", "Connor", "Dan", "Declan", "Dylan", "Eddie", "Ethan", "Finn",
        "Fraser", "George", "Harry", "Isaac", "Jack", "Jacob", "Jamie", "Jay", "Joe", "Jordan", "Josh", "Kai", "Kieran",
        "Leo", "Lewis", "Liam", "Luke", "Marcus", "Mason", "Max", "Nathan", "Noah", "Oliver", "Oscar", "Owen", "Reece",
        "Rhys", "Ryan", "Sam", "Scott", "Sean", "Theo", "Toby", "Tom", "Tyler", "Will", "Zach", "Andre", "Bruno", "Dario",
        "Emil", "Hugo", "Ivan", "Jonas", "Karim", "Lars", "Mateo", "Nico", "Rafael", "Sami", "Tomas", "Yusuf",
    ];
    internal static readonly string[] LastNames =
    [
        "Abbott", "Archer", "Bailey", "Barker", "Bennett", "Bishop", "Booth", "Bradley", "Brooks", "Carter", "Chapman",
        "Clarke", "Cole", "Cooper", "Dawson", "Dixon", "Doyle", "Ellis", "Fisher", "Fletcher", "Ford", "Foster", "Gibson",
        "Grant", "Hall", "Hayes", "Holt", "Hughes", "Hunt", "Jennings", "Kemp", "Knight", "Lane", "Lawson", "Lloyd",
        "Marsh", "Mason", "Mills", "Moss", "Nash", "Newman", "Norris", "Owens", "Palmer", "Parry", "Pearce", "Price",
        "Quinn", "Read", "Reeves", "Rowe", "Sharp", "Shaw", "Slater", "Stone", "Sutton", "Tate", "Thorne", "Tucker",
        "Vaughan", "Wade", "Walsh", "Warren", "Webb", "Wells", "West", "Wilde", "Wood", "Wright", "Yates", "Varga",
        "Novak", "Moreau", "Lindqvist", "Okafor", "Silva", "Kowalski", "Haddad", "Petrov", "Jansen",
    ];

    public static World Generate(ulong seed, Options? options = null)
    {
        options ??= Options.Default;
        var rng = Rng.For(seed, "generate");
        var world = new World { Seed = seed, Date = new DateOnly(2026, 7, 1), SeasonYear = 2026 };

        string[] divNames = ["Premier Division", "Championship Division", "First Division", "Second Division", "Third Division"];
        for (int t = 0; t < options.DivisionSizes.Length; t++)
        {
            world.Competitions.Add(new LeagueCompetition
            {
                Id = new CompetitionId(t), Name = divNames[t], Tier = t + 1,
                Rules = new CompetitionRules { Size = options.DivisionSizes[t] },
                Economics = Economics.ForTier(t + 1),
            });
            if (t > 0) world.Movements.Add(new MovementRule(new CompetitionId(t - 1), new CompetitionId(t), 3, 3));
        }

        var usedNames = new HashSet<string>();
        foreach (var comp in world.Competitions)
        {
            for (int i = 0; i < comp.Rules.Size; i++)
            {
                string town;
                do town = rng.Pick(Prefixes) + rng.Pick(Suffixes); while (!usedNames.Add(town));
                var id = new ClubId(world.Clubs.Count);
                // Club strength within the tier: 0 (weak) .. 1 (strong)
                double strength = rng.NextDouble();
                var econ = comp.Economics;
                int rep = econ.ReputationFloor + (int)(strength * 2000) + rng.Next(0, 300);
                var club = new Club
                {
                    Id = id, Name = $"{town} {rng.Pick(ClubSuffixes)}", ShortName = town, Competition = comp.Id, Reputation = rep,
                    Tactic = new Tactic((Formation)rng.Next(0, 5), (Pressing)rng.Next(0, 3), (Tempo)rng.Next(0, 3), (DefensiveLine)rng.Next(0, 3)),
                };
                int capacity = (int)(econ.BaseDemand * (0.7 + strength * 0.9));
                int[] sideSeats = [(int)(capacity * 0.3), (int)(capacity * 0.2), (int)(capacity * 0.3), (int)(capacity * 0.2)];
                DressGround(club, comp.Tier, sideSeats, Rng.For(seed, "ground", id.Value));
                club.Setting = Estate.EstateGenerator.SettingFor(seed, id, comp.Tier);
                world.Clubs.Add(club);
                comp.Clubs.Add(id);

                double level = Economics.TierLevel(comp.Tier) + (strength - 0.5) * 2.0;
                GenerateSquad(world, club, comp.Tier, level, options.SquadSize, rng);

                var mgr = NewManager(world, rng, rep);
                mgr.Club = id; club.Manager = mgr.Id;
            }
        }
        for (int i = 0; i < options.FreeManagers; i++) NewManager(world, rng, rng.Next(500, 5000));

        // S1b: key staff, manager contracts and careers, then budgets (which cover them), then boards and objectives.
        // Each uses its own random stream, so player and club generation above is unchanged.
        Staffing.GenerateInitial(world);
        ManagerMarket.GenerateInitial(world);
        foreach (var club in world.Clubs) Economics.SetBudgets(world, club, initial: true);
        foreach (var comp in world.Competitions)
            foreach (var f in FixtureGenerator.Generate(comp, world.SeasonYear, seed, world.NextFixtureId))
                world.Fixtures.Add(f);
        world.Ledger.Restore(world.Competitions.Select(c => $"fixtures:{world.SeasonYear}:{c.Id}"));
        world.InvalidateRosters();
        BoardRoom.GenerateInitial(world);
        Economics.UpdateDivisionLevels(world);
        world.Ledger.Restore([$"board:objectives:{world.SeasonYear}", $"staffpool:{world.SeasonYear}", $"levels:{world.SeasonYear}"]);
        Kits.Assign(world);
        HeritageGenerator.Generate(world);
        return world;
    }

    /// <summary>
    /// Roofs, second tiers and filled corners, more of them in higher divisions; the corners are added after the four sides.
    /// Uses its own random stream, so the rest of the world doesn't change with the ground.
    /// </summary>
    private static void DressGround(Club club, int tier, int[] sideSeats, Rng rng)
    {
        double roof = tier switch { 1 => 1.0, 2 => 0.6, 3 => 0.3, _ => 0.15 };
        double second = tier switch { 1 => 0.6, 2 => 0.2, _ => 0.0 };
        double corner = tier switch { 1 => 0.6, 2 => 0.3, 3 => 0.1, _ => 0.0 };
        var sides = new List<Stand>();
        for (int i = 0; i < 4; i++)
        {
            var s = new Stand { Side = (StandSide)i, Roof = rng.Chance(roof) };
            bool twoTiers = s.Side is StandSide.North or StandSide.South && rng.Chance(second);
            Seat(s, sideSeats[i], twoTiers, tier);
            sides.Add(s);
        }
        club.Stands =
        [
            .. sides,
            .. Stadium.Layout.Skip(4).Select(side =>
            {
                var (a, b) = Stadium.Neighbours(side);
                int seats = (sideSeats[(int)a] + sideSeats[(int)b]) / 10 / 100 * 100;
                if (!rng.Chance(corner) || seats < 300) return new Stand { Side = side, Status = StandStatus.Empty, Condition = 1 };
                var s = new Stand { Side = side, Roof = rng.Chance(roof) };
                s.Add("seated", 1, seats);
                return s;
            }),
        ];
        // Fittings by division: every league ground has floodlights; screens and a better exterior higher up.
        club.Ground = tier switch
        {
            1 => new GroundFeatures { Floodlights = 2, Screens = (1 << (int)StandSide.North) | (1 << (int)StandSide.South), Exterior = 2 },
            2 => new GroundFeatures { Floodlights = 2, Screens = 1 << (int)StandSide.South, Exterior = 1 },
            3 => new GroundFeatures { Floodlights = 1, Exterior = 1 },
            _ => new GroundFeatures { Floodlights = 1 },
        };
        // Facilities by division, in the condition of the stands.
        var built = club.Stands.Where(s => s.IsBuilt).ToList();
        double condition = built.Count == 0 ? 0.9 : Math.Round(built.Average(s => s.Condition), 2);
        club.Facilities = StadiumFacilities.Starting(tier, condition);
        // Grounds whose training centre or academy has outgrown the stadium start with a training ground.
        club.TrainingGround = TrainingGround.NeedsOne(club) ? TrainingGround.Founded : null;
        Campus.PlaceAll(null, club);
    }

    /// <summary>
    /// Split a side's seats into sections. The main (West) stand has the premium seats and, higher up the pyramid, the
    /// boxes; lower-division ends are partly terraced; every stand has some accessible seating. A second tier is seated.
    /// </summary>
    private static void Seat(Stand stand, int total, bool twoTiers, int tier)
    {
        int lower = twoTiers ? total * 5 / 8 : total;
        int Share(double f) => (int)(lower * f) / 10 * 10;
        int accessible = Math.Max(10, Share(stand.Side == StandSide.West ? 0.02 : 0.01));
        int premium = stand.Side == StandSide.West ? Share(tier switch { 1 => 0.08, 2 => 0.05, _ => 0.03 }) : 0;
        int boxes = stand.Side == StandSide.West ? Share(tier switch { 1 => 0.02, 2 => 0.01, _ => 0 }) : 0;
        int terrace = stand.Side is StandSide.North or StandSide.South ? Share(tier switch { 1 or 2 => 0, 3 => 0.4, _ => 0.7 }) : 0;
        stand.Add("terrace", 1, terrace);
        stand.Add("seated", 1, lower - accessible - premium - boxes - terrace);
        stand.Add("premium", 1, premium);
        stand.Add("boxes", 1, boxes);
        stand.Add("accessible", 1, accessible);
        stand.Add("seated", 2, total - lower);
    }

    private static void GenerateSquad(World world, Club club, int tier, double level, int size, Rng rng)
    {
        // 3 GK, ~35% DF, ~30% MF, rest FW
        int gk = 3, df = (int)Math.Round(size * 0.35), mf = (int)Math.Round(size * 0.3), fw = size - gk - df - mf;
        var positions = Enumerable.Repeat(Position.GK, gk).Concat(Enumerable.Repeat(Position.DF, df))
            .Concat(Enumerable.Repeat(Position.MF, mf)).Concat(Enumerable.Repeat(Position.FW, fw));
        foreach (var pos in positions)
        {
            int age = 17 + (int)Math.Round(Math.Abs(rng.NextGaussian()) * 4.5 + rng.Next(0, 8));
            age = Math.Clamp(age, 17, 36);
            var p = NewPlayer(world, rng, pos, world.Date.Year - age, level + rng.NextGaussian() * 1.5 - (age < 21 ? (21 - age) * 0.6 : 0));
            var end = new DateOnly(world.SeasonYear + 1 + rng.Next(0, 4), 6, 30);
            world.Sign(p, club.Id, end, Economics.MarketWage(p.Ability, tier));
        }
    }

    public static Player NewPlayer(World world, Rng rng, Position pos, int birthYear, double level)
    {
        var p = new Player
        {
            Id = new PersonId(world.NextPersonId()), FirstName = rng.Pick(FirstNames), LastName = rng.Pick(LastNames),
            BirthDate = new DateOnly(birthYear, rng.Next(1, 13), rng.Next(1, 29)), Position = pos,
        };
        byte A(double v) => (byte)Math.Clamp((int)Math.Round(v + rng.NextGaussian() * 1.4), 1, 20);
        double key = level, off = level - 3;
        p.Finishing = A(pos == Position.FW ? key + 0.5 : pos == Position.MF ? off + 1.5 : off - 1);
        p.Passing = A(pos is Position.MF ? key + 0.5 : off + 1);
        p.Tackling = A(pos is Position.DF ? key + 0.5 : pos == Position.MF ? off + 2 : off - 1);
        p.Pace = A(pos is Position.FW or Position.DF ? key : off + 1.5);
        p.Stamina = A(key - 0.5);
        p.Positioning = A(pos == Position.GK ? key - 1 : key);
        p.Goalkeeping = A(pos == Position.GK ? key + 1 : 2);
        p.Aggression = A(10 + rng.NextGaussian() * 2);
        int age = world.Date.Year - birthYear;
        double headroom = age < 24 ? (24 - age) * (0.15 + rng.NextDouble() * 0.45) : rng.NextDouble() * 0.5;
        p.Potential = Math.Min(20, p.Ability + headroom);
        p.Fitness = 90 + rng.Next(0, 11);
        world.Players[p.Id.Value] = p;
        return p;
    }

    public static Manager NewManager(World world, Rng rng, int rep)
    {
        var m = new Manager
        {
            Id = new PersonId(world.NextPersonId()), FirstName = rng.Pick(FirstNames), LastName = rng.Pick(LastNames),
            BirthDate = new DateOnly(world.Date.Year - rng.Next(35, 66), rng.Next(1, 13), rng.Next(1, 29)), Reputation = rep,
        };
        world.Managers[m.Id.Value] = m;
        return m;
    }
}
