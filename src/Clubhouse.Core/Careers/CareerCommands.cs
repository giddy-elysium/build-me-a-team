using Clubhouse.Core.Clubs;
using Clubhouse.Core.Competition;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Random;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Core.Careers;

/// <param name="Match">Set when Continue stopped at kick-off of the player's match (<see cref="World.MatchesPending"/> is set).</param>
/// <param name="Reached">Set when Continue went to a date and got there.</param>
/// <param name="LastDay">Set when Continue to a date stopped because <paramref name="StoppedOn"/> lapse tomorrow.</param>
public sealed record ContinueResult(int DaysAdvanced, IReadOnlyList<InboxItem> StoppedOn, Fixture? Match = null, string? MatchTitle = null, DateOnly? Reached = null, bool LastDay = false)
{
    public string Reason => StoppedOn.Count == 0 && MatchTitle is null
        ? Reached is { } d ? $"Reached {d:d MMMM}." : "Reached the day limit."
        : string.Join("; ", StoppedOn.Select(i => LastDay ? $"Last day to decide: {i.Title}" : i.Title).Append(MatchTitle).OfType<string>());
}

/// <summary>Career-level player commands: start a career, apply for jobs, answer offers, and Continue.</summary>
public static class CareerCommands
{
    /// <summary>
    /// Start the player's career. With a club, the player replaces its current manager; without one, they start unemployed.
    /// </summary>
    public static PlayerCareer Start(World world, ClubId? club, string firstName = "Alex", string lastName = "Morgan", int? reputation = null)
    {
        if (world.Career is not null) throw new InvalidOperationException("This world already has a player career.");
        var rng = Rng.For(world.Seed, "career-start");
        int rep = reputation ?? (club is { } c0 ? (int)(world.Club(c0).Reputation * 0.8) : 1500);
        var m = new Manager
        {
            Id = new PersonId(world.NextPersonId()), FirstName = firstName, LastName = lastName,
            BirthDate = new DateOnly(world.Date.Year - 40, 1, 1), Reputation = rep, IsHuman = true, UnemployedSince = world.Date,
        };
        world.Managers[m.Id.Value] = m;
        world.Career = new PlayerCareer { Manager = m.Id };
        _ = rng;

        if (club is { } clubId)
        {
            var target = world.Club(clubId);
            if (target.Manager is { } previous && target.CurrentStint is { } si)
            {
                var stint = world.Stints[si];
                stint.End = world.Date; stint.EndReason = StintEnd.Resigned; stint.EndDetail = "Left by mutual consent";
                if (world.ActiveContract(previous) is { } pc) pc.Status = ContractStatus.Terminated;
                var pm = world.Manager(previous);
                pm.Club = null; pm.UnemployedSince = world.Date;
                target.Manager = null; target.CurrentStint = null;
            }
            ManagerMarket.Appoint(world, target, m);
        }
        else
        {
            Inbox.Add(world, InboxCategory.Jobs, "Looking for a club",
                $"You are out of work. {ManagerMarket.Vacancies(world).Count} clubs have vacancies; apply from the Jobs screen.", stops: true);
        }
        return world.Career;
    }

    /// <summary>Apply for a vacant manager's job. The board considers the application on its decision day.</summary>
    public static CommandResult Apply(World world, ClubId clubId)
    {
        var career = world.Career;
        if (career is null) return CommandResult.Fail("No player career.");
        if (career.Club is not null) return CommandResult.Fail("You already have a job.");
        var club = world.Club(clubId);
        if (club.Manager is not null || club.VacantSince is null) return CommandResult.Fail($"{club.Name} do not have a vacancy.");
        if (career.Offers.Any(o => o.Club == clubId)) return CommandResult.Fail("They have already offered you the job.");
        if (!career.Applications.Add(clubId.Value)) return CommandResult.Fail("You have already applied.");
        int required = ManagerMarket.RequiredReputation(club);
        int rep = world.Manager(career.Manager).Reputation;
        Inbox.Add(world, InboxCategory.Jobs, $"Application sent to {club.Name}",
            rep < required
                ? $"The board usually shortlists managers with a reputation of at least {required:N0}; yours is {rep:N0}."
                : "The board will consider your application with the other candidates.");
        return CommandResult.Success($"Applied to {club.Name}.");
    }

    internal static CommandResult AcceptOffer(World world, InboxItem item)
    {
        var career = world.Career!;
        var offer = career.Offers.FirstOrDefault(o => o.InboxId == item.Id);
        if (offer is null) return CommandResult.Fail("That offer is no longer open.");
        if (career.Club is not null) return CommandResult.Fail("You already have a job.");
        var club = world.Club(offer.Club);
        career.Offers.Remove(offer);
        item.Outcome = DecisionOutcome.Approved;
        ManagerMarket.Appoint(world, club, world.Manager(career.Manager));
        return CommandResult.Success($"You are the new manager of {club.Name}.");
    }

    internal static void DeclineOffer(World world, InboxItem item)
    {
        var career = world.Career!;
        var offer = career.Offers.FirstOrDefault(o => o.InboxId == item.Id);
        if (offer is null) return;
        career.Offers.Remove(offer);
        career.Applications.Remove(offer.Club.Value);
        var club = world.Club(offer.Club);
        if (club.Manager is null)
        {
            var best = ManagerMarket.RankCandidates(world, club).FirstOrDefault(c => !c.Manager.IsHuman);
            if (best is not null) ManagerMarket.Appoint(world, club, best.Manager);
        }
    }

    /// <summary>
    /// Continue: advance day by day until something needs the player (a decision, board feedback, an offer...)
    /// or the day limit is reached. Delegated, low-importance items never stop time. With
    /// <paramref name="stopForMatches"/>, it also stops at kick-off on the player's match days, with the day begun
    /// and its matches unplayed, so the match can be watched live. A match left waiting is played first.
    /// </summary>
    public static ContinueResult Continue(GameSimulator sim, int maxDays = 400, bool stopForMatches = false, DateOnly? until = null)
    {
        var w = sim.World;
        var career = w.Career ?? throw new InvalidOperationException("No player career.");
        List<InboxItem> NewStops(int from) => [.. career.Inbox.Skip(from).Where(i => i.StopsTime)];
        if (until is { } target) maxDays = Math.Clamp(target.DayNumber - w.Date.DayNumber, 0, maxDays);

        if (w.MatchesPending)
        {
            int before = career.Inbox.Count;
            sim.FinishDay();
            if (NewStops(before) is { Count: > 0 } stops) return new ContinueResult(0, stops);
        }
        for (int day = 1; day <= maxDays; day++)
        {
            // Continuing to a date stops on the last day of a decision, so it can still be answered.
            if (until is not null && day > 1 && LastDay(w, career) is { Count: > 0 } lapsing) return new ContinueResult(day - 1, lapsing, LastDay: true);
            int before = career.Inbox.Count;
            sim.BeginDay();
            if (stopForMatches && GameSimulator.PlayerFixtureToday(w) is { } match)
                return new ContinueResult(day, NewStops(before), match, $"Match day: {w.Club(match.Home).Name} v {w.Club(match.Away).Name}");
            sim.FinishDay();
            if (NewStops(before) is { Count: > 0 } stops) return new ContinueResult(day, stops);
        }
        return new ContinueResult(maxDays, [], Reached: until);
    }

    /// <summary>
    /// Decisions waiting for the player whose last day is today: they lapse when the date reaches
    /// <see cref="InboxItem.Expires"/>, so tomorrow is too late.
    /// </summary>
    public static List<InboxItem> LastDay(World w, PlayerCareer career) => [.. career.PendingDecisions.Where(i => i.Expires is { } e && e <= w.Date.AddDays(1))];

    /// <summary>Decisions waiting for the player that would lapse before <paramref name="date"/>.</summary>
    public static List<InboxItem> LapsingBefore(World w, DateOnly date) =>
        w.Career is { } c ? [.. c.PendingDecisions.Where(i => i.Expires is { } e && e <= date).OrderBy(i => i.Expires)] : [];
}
