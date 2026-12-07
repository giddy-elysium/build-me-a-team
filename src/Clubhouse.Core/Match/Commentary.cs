using Clubhouse.Core.Domain;

namespace Clubhouse.Core.Match;

/// <summary>Renders text commentary purely from match events.</summary>
public static class Commentary
{
    private static readonly string[] GoalLines =
    [
        "GOAL! {p} finds the net for {t}!", "GOAL! {p} makes no mistake. {t} score!",
        "GOAL! A composed finish from {p}.", "GOAL! {p} fires it home for {t}!",
    ];
    private static readonly string[] SavedLines =
    [
        "{p} tests the keeper, but {o} saves.", "Good stop by {o} to deny {p}.", "{p}'s effort is held by {o}.",
    ];
    private static readonly string[] WideLines =
    [
        "{p} shoots wide.", "{p} drags it past the post.", "Over the bar from {p}.", "{p} snatches at it and misses the target.",
    ];

    /// <summary>Returns one line per narrated event (possession ticks are not narrated).</summary>
    public static IEnumerable<string> Render(MatchResult r, Func<PersonId, string> name, Func<ClubId, string> club)
    {
        int h = 0, a = 0;
        foreach (var e in r.Events)
        {
            if (e.Kind == MatchEventKind.Goal) { if (e.Side == 0) h++; else a++; }
            var line = Line(e, r, name, club, h, a);
            if (line is not null) yield return $"{e.Clock,-6} {line}";
        }
    }

    public static string? Line(MatchEvent e, MatchResult r, Func<PersonId, string> name, Func<ClubId, string> club, int h, int a)
    {
        string t = e.Side switch { 0 => club(r.Home), 1 => club(r.Away), _ => "" };
        string p = e.Player is { } pid ? name(pid) : "";
        string o = e.Other is { } oid ? name(oid) : "";
        int variant = (int)((uint)(e.Minute * 31 + e.Added * 7 + (int)e.Kind * 13 + (e.Player?.Value ?? 0)) % 997);
        return e.Kind switch
        {
            MatchEventKind.KickOff => $"Kick-off: {club(r.Home)} v {club(r.Away)}.",
            MatchEventKind.Goal => Pick(GoalLines, variant, p, t, o) + (e.Other is not null ? $" Assist: {o}." : "") + $" ({club(r.Home)} {h}-{a} {club(r.Away)})",
            MatchEventKind.ShotSaved => Pick(SavedLines, variant, p, t, o == "" ? "the keeper" : o) + $" [xG {e.Xg:0.00}]",
            MatchEventKind.ShotWide => Pick(WideLines, variant, p, t, o) + $" [xG {e.Xg:0.00}]",
            MatchEventKind.YellowCard => $"Yellow card: {p} ({t}) for a foul on {o}.",
            MatchEventKind.SecondYellow => $"Second yellow! {p} ({t}) is sent off.",
            MatchEventKind.RedCard => $"RED CARD! {p} ({t}) is sent off for {e.Detail}.",
            MatchEventKind.Injury => $"{p} ({t}) is down injured: looks like a {e.Detail?.Split('|')[1]}.",
            MatchEventKind.Substitution => $"Substitution {t}: {p} replaces {o} ({e.Detail}).",
            MatchEventKind.TacticChange => $"{t} change approach: {e.Detail}.",
            MatchEventKind.HalfTime => $"Half-time: {club(r.Home)} {h}-{a} {club(r.Away)}.",
            MatchEventKind.FullTime => $"Full-time: {club(r.Home)} {h}-{a} {club(r.Away)}.",
            _ => null, // Possession and plain fouls are not narrated
        };
    }

    private static string Pick(string[] lines, int variant, string p, string t, string o)
        => lines[variant % lines.Length].Replace("{p}", p).Replace("{t}", t).Replace("{o}", o);
}
