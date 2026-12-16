namespace Clubhouse.Core.Domain;

/// <summary>
/// One player's season at one club: appearances (starts plus those off the bench), starts, minutes, goals and, for
/// goalkeepers, clean sheets. Built match by match, so a player who moves mid-season has a row at each club. Honours
/// are not stored here: they are the club's honours for that season (see <see cref="World.Honours"/>).
/// </summary>
public sealed class PlayerClubSeason
{
    public required PersonId Player { get; init; }
    public required ClubId Club { get; init; }
    public required int Season { get; init; }
    public int Apps, Starts, Minutes, Goals, CleanSheets;
}

/// <summary>Kinds of club history.</summary>
public enum HeritageKind : byte { Founded, Honour, FormerGround, HistoricPlayer, HistoricManager }

/// <summary>
/// A piece of a club's history: its founding, an old honour, a ground it used to play at, or a player or manager of
/// note. <paramref name="BeforeSave"/> marks history from before the save began (generated, not played).
/// </summary>
public sealed record HeritageItem(ClubId Club, int Year, HeritageKind Kind, string Text, bool BeforeSave = true);
