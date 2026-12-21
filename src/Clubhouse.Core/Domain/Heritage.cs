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

/// <summary>
/// A club as it stood at the end of a season (G10b), kept for its history: one row per club per season, taken at the
/// season's end. <paramref name="Facilities"/> holds the facility levels ("pitch-drainage:2,gym:3"), and
/// <paramref name="Ground"/> each part of the ground and its seating, so the ground can be drawn as it was (see
/// <c>SeasonSnapshots</c>).
/// </summary>
/// <param name="Season">The season's first year: 2026 is 2026/27.</param>
/// <param name="Capacity">Every seat and place in the ground's stands.</param>
/// <param name="AverageCrowd">The average home league crowd that season, 0 if no home games were played.</param>
/// <param name="InfrastructureValue">What the ground, the facilities, the land and the buildings on it were worth.</param>
/// <param name="Revenue">The season's income: gate, matchday spending, commercial, central and merit money (not player sales).</param>
public sealed record SeasonSnapshot(int Season, ClubId Club, int Capacity, int AverageCrowd, int Reputation, long InfrastructureValue,
    int TrainingRating, int AcademyRating, long Revenue, string Facilities, string Ground);
