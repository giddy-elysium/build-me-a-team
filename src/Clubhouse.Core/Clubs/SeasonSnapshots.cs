using System.Globalization;
using System.Text;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Estate;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Core.Clubs;

/// <summary>
/// Season snapshots (G10b): at the end of each season every club's figures are kept, one row per club, so its history
/// can be charted and its ground drawn as it was. Nothing is worked out backwards: what is shown for a past season is
/// what was recorded at its end.
/// </summary>
public static class SeasonSnapshots
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Season's end, from the rollover: record every club as it stands now.</summary>
    public static void Take(World world, int season)
    {
        var start = new DateOnly(season, 7, 1);
        var end = new DateOnly(season + 1, 6, 30);
        var revenue = new long[world.Clubs.Count];
        foreach (var t in world.Finance)
            if (t.Amount > 0 && t.Date >= start && t.Date <= end && IsRevenue(t.Category)) revenue[t.Club.Value] += t.Amount;
        var crowds = new (long Sum, int Games)[world.Clubs.Count];
        foreach (var f in world.Fixtures)
            if (f.Played && f.SeasonYear == season)
                crowds[f.Home.Value] = (crowds[f.Home.Value].Sum + f.Attendance, crowds[f.Home.Value].Games + 1);
        foreach (var club in world.Clubs)
        {
            var (sum, games) = crowds[club.Id.Value];
            world.SeasonSnapshots.Add(new SeasonSnapshot(season, club.Id, club.Stands.Sum(s => s.Capacity), games == 0 ? 0 : (int)(sum / games),
                club.Reputation, InfrastructureValue(world, club), TrainingCentre.Rating(world, club.Id), Academy.Rating(world, club.Id),
                revenue[club.Id.Value], Facilities(club), Ground(club)));
        }
    }

    /// <summary>Income from playing football: the gate and what the crowd spends, commercial deals, central and merit money.</summary>
    public static bool IsRevenue(FinanceCategory c) => c is FinanceCategory.GateReceipts or FinanceCategory.MatchdaySpending
        or FinanceCategory.Commercial or FinanceCategory.CentralDistribution or FinanceCategory.MeritPayment;

    /// <summary>
    /// What the club's grounds and buildings are worth today: the ground (seats, roofs and fittings), the facilities
    /// (what their levels cost to build), the land round the ground, and the buildings on it, each by its condition.
    /// </summary>
    public static long InfrastructureValue(World world, Club club)
    {
        var cat = Catalogue.Current;
        double facilities = 0;
        foreach (var f in club.Facilities)
            if (cat.Find(f.Key) is { } def)
            {
                long cost = 0;
                for (int level = 1; level <= Math.Min(f.Level, def.MaxLevel); level++) cost += def.Level(level).Cost;
                facilities += cost * Math.Clamp(f.Condition, 0, 1);
            }
        double buildings = club.Buildings.Sum(b => (cat.FindBuilding(b.Key)?.Cost ?? 0) * Math.Clamp(b.Condition, 0, 1));
        return Stadium.GroundValue(world, club) + (long)facilities + LandDeals.Value(world, club) + (long)buildings;
    }

    /// <summary>The club's facility levels, compactly: "drainage:2,gym:3", in the club's order; those at level 0 are left out.</summary>
    public static string Facilities(Club club)
        => string.Join(",", club.Facilities.Where(f => f.Level > 0).Select(f => $"{f.Key}:{f.Level.ToString(Inv)}"));

    /// <summary>Facility levels read back from <see cref="Facilities(Club)"/>: key to level.</summary>
    public static IReadOnlyDictionary<string, int> ReadFacilities(string text)
    {
        var levels = new Dictionary<string, int>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = part.LastIndexOf(':');
            if (colon > 0 && int.TryParse(part.AsSpan(colon + 1), NumberStyles.Integer, Inv, out int level)) levels[part[..colon]] = level;
        }
        return levels;
    }

    /// <summary>
    /// The ground, compactly, enough to draw it: the fittings ("floodlights.exterior.screens"), then each part of the
    /// ground by its side, with r for a roof and e for nothing built, and its seating as kind/tier/seats:
    /// "2.1.0|0r:seated/1/8000,premium/1/400;1:terrace/1/5000;4e:".
    /// </summary>
    public static string Ground(Club club)
    {
        var sb = new StringBuilder();
        sb.Append(Inv, $"{club.Ground.Floodlights}.{club.Ground.Exterior}.{club.Ground.Screens}|");
        for (int i = 0; i < club.Stands.Length; i++)
        {
            var s = club.Stands[i];
            if (i > 0) sb.Append(';');
            sb.Append(((int)s.Side).ToString(Inv));
            if (s.Roof) sb.Append('r');
            if (s.Status == StandStatus.Empty) sb.Append('e');
            sb.Append(':');
            sb.AppendJoin(',', s.Sections.Select(x => $"{x.Kind}/{x.Tier.ToString(Inv)}/{x.Seats.ToString(Inv)}"));
        }
        return sb.ToString();
    }

    /// <summary>
    /// The club's ground as a snapshot recorded it, ready to draw: a copy of the club (its name and colours) with that
    /// season's stands, seating, roofs, fittings and facility levels. Every part is shown open, as at a season's end.
    /// </summary>
    public static Club Rebuild(Club club, SeasonSnapshot snapshot)
    {
        var copy = Stadium.CopyGround(club);
        copy.KitPrimary = club.KitPrimary;
        copy.KitSecondary = club.KitSecondary;
        string[] halves = snapshot.Ground.Split('|');
        if (halves.Length == 2)
        {
            string[] fittings = halves[0].Split('.');
            copy.Ground = new GroundFeatures
            {
                Floodlights = Int(fittings, 0), Exterior = Int(fittings, 1), Screens = Int(fittings, 2),
            };
            var stands = new List<Stand>();
            foreach (var part in halves[1].Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = part.IndexOf(':');
                if (colon < 1) continue;
                string head = part[..colon];
                int digits = head.TakeWhile(char.IsDigit).Count();
                if (!int.TryParse(head.AsSpan(0, digits), NumberStyles.Integer, Inv, out int side)) continue;
                var stand = new Stand { Side = (StandSide)side, Roof = head.Contains('r'), Status = head.Contains('e') ? StandStatus.Empty : StandStatus.Open };
                foreach (var x in part[(colon + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] f = x.Split('/');
                    if (f.Length == 3) stand.Sections.Add(new StandSection { Kind = f[0], Tier = Int(f, 1), Seats = Int(f, 2) });
                }
                stands.Add(stand);
            }
            copy.Stands = [.. stands];
        }
        var levels = ReadFacilities(snapshot.Facilities);
        copy.Facilities = [.. levels.Select(l => new Facility { Key = l.Key, Level = l.Value, Condition = 1 })];
        return copy;
    }

    static int Int(string[] parts, int i) => i < parts.Length && int.TryParse(parts[i], NumberStyles.Integer, Inv, out int v) ? v : 0;

    /// <summary>The club's snapshots, oldest first.</summary>
    public static List<SeasonSnapshot> Of(World world, ClubId club) => [.. world.SeasonSnapshots.Where(s => s.Club == club).OrderBy(s => s.Season)];
}
