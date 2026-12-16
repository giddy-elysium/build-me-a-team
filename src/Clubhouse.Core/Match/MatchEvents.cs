using Clubhouse.Core.Domain;

namespace Clubhouse.Core.Match;

public enum MatchEventKind : byte
{
    KickOff, Possession, Chance, ShotSaved, ShotWide, Goal, Foul, YellowCard, SecondYellow, RedCard,
    Injury, Substitution, TacticChange, HalfTime, FullTime
}

/// <summary>
/// The single source of truth for a match. Commentary, statistics, discipline (bans) and injuries are all
/// derived from this stream, so they can never disagree.
/// </summary>
/// <param name="Side">0 = home, 1 = away, -1 = neutral.</param>
public readonly record struct MatchEvent(
    byte Minute, byte Added, MatchEventKind Kind, sbyte Side, PersonId? Player, PersonId? Other, float Xg, string? Detail)
{
    public string Clock => Added > 0 ? $"{Minute}+{Added}'" : $"{Minute}'";
}

/// <summary>
/// One change the manager makes during a match, at the engine step it takes effect (<see cref="MatchEngine.Tick"/>):
/// a substitution (<see cref="Off"/> and <see cref="On"/>) or a new tactic. Part of the journal's <c>play-match</c>
/// command, so a watched match replays exactly: never rename a property.
/// </summary>
public sealed record MatchOrder(int Tick, int? Off = null, int? On = null, Tactic? Tactic = null)
{
    public static MatchOrder Sub(int tick, int off, int on) => new(tick, off, on);
    public static MatchOrder Change(int tick, Tactic tactic) => new(tick, Tactic: tactic);
}

public sealed record TeamSheet(ClubId Club, Tactic Tactic, IReadOnlyList<Player> Starters, IReadOnlyList<Player> Bench);

public sealed class MatchResult
{
    public required ClubId Home { get; init; }
    public required ClubId Away { get; init; }
    public required IReadOnlyList<MatchEvent> Events { get; init; }
    public required TeamSheet HomeSheet { get; init; }
    public required TeamSheet AwaySheet { get; init; }
    /// <summary>Fitness at the end of the match per participating player (physical state, not an event).</summary>
    public required IReadOnlyDictionary<PersonId, double> FinalFitness { get; init; }

    public int HomeGoals => Events.Count(e => e.Kind == MatchEventKind.Goal && e.Side == 0);
    public int AwayGoals => Events.Count(e => e.Kind == MatchEventKind.Goal && e.Side == 1);
}

public sealed class TeamStats
{
    public int Goals, Shots, OnTarget, Fouls, Yellows, Reds, Injuries, Subs;
    public double Xg, Possession;
}

public static class MatchStats
{
    /// <summary>Derive both teams' statistics purely from the event stream.</summary>
    public static (TeamStats Home, TeamStats Away) From(IReadOnlyList<MatchEvent> events)
    {
        var s = new[] { new TeamStats(), new TeamStats() };
        int possMinutes = 0, homePoss = 0;
        foreach (var e in events)
        {
            if (e.Side < 0) continue;
            var t = s[e.Side];
            switch (e.Kind)
            {
                case MatchEventKind.Possession: possMinutes++; if (e.Side == 0) homePoss++; break;
                case MatchEventKind.Goal: t.Goals++; t.Shots++; t.OnTarget++; t.Xg += e.Xg; break;
                case MatchEventKind.ShotSaved: t.Shots++; t.OnTarget++; t.Xg += e.Xg; break;
                case MatchEventKind.ShotWide: t.Shots++; t.Xg += e.Xg; break;
                case MatchEventKind.Foul: t.Fouls++; break;
                case MatchEventKind.YellowCard: t.Yellows++; break;
                case MatchEventKind.SecondYellow: t.Yellows++; t.Reds++; break;
                case MatchEventKind.RedCard: t.Reds++; break;
                case MatchEventKind.Injury: t.Injuries++; break;
                case MatchEventKind.Substitution: t.Subs++; break;
            }
        }
        double hp = possMinutes == 0 ? 0.5 : homePoss / (double)possMinutes;
        s[0].Possession = Math.Round(hp * 100, 0);
        s[1].Possession = 100 - s[0].Possession;
        return (s[0], s[1]);
    }
}
