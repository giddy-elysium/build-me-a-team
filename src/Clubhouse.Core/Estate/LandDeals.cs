using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;

namespace Clubhouse.Core.Estate;

/// <summary>
/// Buying land round the ground. A plot on the market has an asking price (a tenth above its value). An offer at or
/// above the least the seller takes (between 85% and 100% of the asking price, fixed for each plot) is accepted; a lower
/// one is turned down, and the seller won't talk again for <see cref="CoolingOffDays"/> days. The money is paid at once,
/// and above the manager's authority the board decides, as for building work.
/// </summary>
public static class LandDeals
{
    public const int CoolingOffDays = 60;

    /// <summary>Whether the club owns a plot.</summary>
    public static bool Owns(Club club, int parcel) => club.Land.Any(l => l.Parcel == parcel);

    /// <summary>Why a plot can't be bought now, or null.</summary>
    public static string? CantBuy(World world, Club club, Parcel p)
    {
        if (Owns(club, p.Id)) return "The club already owns it.";
        if (!p.ForSale) return p.Protected ? "Protected land that isn't for sale." : "The owner isn't selling.";
        if (club.LandTalks.FirstOrDefault(t => t.Parcel == p.Id) is { } t && t.Until > world.Date)
            return $"The seller turned down our last offer and won't talk again until {t.Until:d MMM yyyy}.";
        return null;
    }

    /// <summary>Offer for a plot. The offer is paid at once if the seller (and, above your authority, the board) says yes.</summary>
    public static CommandResult Offer(World world, ClubId clubId, int parcel, long offer)
    {
        var club = world.Club(clubId);
        var map = EstateMap.Of(world, club);
        if (parcel < 0 || parcel >= map.Parcels.Count) return CommandResult.Fail("There is no such plot.");
        var p = map.Parcels[parcel];
        if (CantBuy(world, club, p) is { } why) return CommandResult.Fail(why);
        if (offer <= 0) return CommandResult.Fail("Offer something for it.");
        if (offer > club.Balance) return CommandResult.Fail($"The offer is £{offer:N0}; the club has £{club.Balance:N0}.");
        long asking = LandValue.Asking(world, club, map, p);
        string approval = "";
        if (offer > Stadium.Authority(world.Tier(clubId)))
        {
            var (ok, reason) = Stadium.BoardDecision(world, clubId, offer);
            if (!ok) return CommandResult.Fail(reason);
            approval = " " + reason;
        }
        if (offer < LandValue.Least(world, club, map, p))
        {
            var until = world.Date.AddDays(CoolingOffDays);
            club.LandTalks.RemoveAll(t => t.Parcel == parcel);
            club.LandTalks.Add(new LandTalk { Parcel = parcel, Until = until });
            return CommandResult.Fail($"The seller turns down £{offer:N0} (asking £{asking:N0}) and won't talk again until {until:d MMM yyyy}.");
        }
        string op = $"land:{club.Id.Value}:{parcel}";
        world.Ledger.Run(op, () =>
        {
            world.Post(club.Id, FinanceCategory.LandPurchase, -offer, op);
            club.Land.Add(new LandHolding { Parcel = parcel, Price = offer, Bought = world.Date });
            club.LandTalks.RemoveAll(t => t.Parcel == parcel);
            world.News.Add($"{world.Date:d MMM yyyy}: {club.Name} buy {p.Area} squares of {EstateMap.Name(p.Use).ToLowerInvariant()} next to their ground (£{offer:N0}).");
        });
        return CommandResult.Success($"Bought: {EstateMap.Name(p.Use).ToLowerInvariant()}, {p.Area} squares, for £{offer:N0}.{approval}");
    }

    /// <summary>The club's land (not the ground itself) at today's values.</summary>
    public static long Value(World world, Club club)
    {
        if (club.Land.Count == 0) return 0;
        var map = EstateMap.Of(world, club);
        return club.Land.Sum(l => LandValue.Of(world, club, map, map.Parcels[l.Parcel]));
    }
}
