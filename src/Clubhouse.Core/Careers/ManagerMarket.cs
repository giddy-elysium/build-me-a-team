using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Random;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Core.Careers;

/// <summary>
/// Manager appointments, vacancies, candidate scoring and the jobs market. The player's manager is one candidate
/// among the AI managers, scored by the same formula.
/// </summary>
public static class ManagerMarket
{
    public const int OfferDays = 7, MinPool = 12;

    public sealed record Vacancy(ClubId Club, string ClubName, string Division, int Tier, int ClubReputation, int RequiredReputation, DateOnly Since);

    /// <summary>The minimum reputation a club's board will shortlist.</summary>
    public static int RequiredReputation(Club club) => (int)(club.Reputation * 0.6);

    /// <summary>World generation: contracts and career records for the starting managers.</summary>
    public static void GenerateInitial(World world)
    {
        var rng = Rng.For(world.Seed, "manager-contracts");
        foreach (var club in world.Clubs)
            if (club.Manager is { } mid)
            {
                club.Manager = null;
                world.Manager(mid).Club = null;
                Appoint(world, club, world.Manager(mid), new DateOnly(world.SeasonYear + 1 + rng.Next(0, 3), 6, 30), quiet: true);
            }
        foreach (var m in world.Managers.ToList()) // snapshot: a vacancy adds fresh candidates
            if (m is { Club: null }) m.UnemployedSince = world.Date;
    }

    /// <summary>Appoint a manager: contract, career record, fresh board relationship.</summary>
    public static void Appoint(World world, Club club, Manager m, DateOnly? contractEnd = null, bool quiet = false)
    {
        int tier = world.Tier(club.Id);
        var end = contractEnd ?? new DateOnly(world.SeasonYear + 2, 6, 30);
        var c = new Contract
        {
            Id = new ContractId(world.Contracts.Count), Person = m.Id, Club = club.Id, Start = world.Date, End = end,
            WeeklyWage = Economics.ManagerWage(m.Reputation, tier), Kind = ContractKind.Manager,
        };
        world.Contracts.Add(c);
        world.InvalidateRosters();

        club.Manager = m.Id; m.Club = club.Id; m.UnemployedSince = null;
        club.Caretaker = null; club.VacantSince = null; club.HireDecisionDate = null;
        world.Stints.Add(new ManagerStint { Manager = m.Id, Club = club.Id, Start = world.Date, Tier = tier });
        club.CurrentStint = world.Stints.Count - 1;

        var b = club.Board;
        b.Confidence = 60; b.RecentPoints.Clear(); b.MatchesInCharge = 0; b.UltimatumMatchesLeft = null; b.WarningSent = false;
        b.WageBillAtAppointment = Economics.WeeklyWageBill(world, club.Id);
        b.WageWarningSent = false; b.WageBreachMonths = 0;

        if (m.IsHuman && world.Career is { } career)
        {
            career.Club = club.Id;
            career.Applications.Clear();
            foreach (var o in career.Offers)
                if (career.FindItem(o.InboxId) is { Outcome: DecisionOutcome.Pending } item) item.Outcome = DecisionOutcome.Superseded;
            career.Offers.Clear();
            career.SelectedStarters = null; career.SelectedBench = null;
            var comp = world.Competition(club.Competition);
            Inbox.Add(world, InboxCategory.Welcome, $"Welcome to {club.Name}",
                $"You are the new manager of {club.Name} ({comp.Name}), on £{c.WeeklyWage:N0} a week until {end:d MMM yyyy}.\n" +
                $"Balance £{club.Balance:N0}; wage budget £{club.WageBudget:N0} a week (current bill £{Economics.WeeklyWageBill(world, club.Id):N0}).\n" +
                "Board objectives:\n" + string.Join("\n", b.Objectives.Select(o => $"- {o.Text} ({o.Importance})")), stops: true);
        }
        else if (!quiet) world.News.Add($"{world.Date:d MMM yyyy}: {club.Name} appoint {m.Name}.");
    }

    /// <summary>The manager's job is now vacant: caretaker today, a permanent appointment in 7–21 days.</summary>
    public static void Vacate(World world, Club club)
    {
        bool playerWasManager = club.Manager is { } outgoing && world.Manager(outgoing).IsHuman;
        if (club.Manager is { } mid)
        {
            var m = world.Manager(mid);
            m.Club = null; m.UnemployedSince = world.Date;
            if (m.IsHuman && world.Career is { } career)
            {
                career.Club = null;
                career.SelectedStarters = null; career.SelectedBench = null;
                foreach (var i in career.Inbox)
                    if (i.NeedsAction && i.Decision != DecisionKind.JobOffer) i.Outcome = DecisionOutcome.Superseded;
            }
        }
        club.Manager = null; club.CurrentStint = null;
        club.Caretaker = club.StaffIn(StaffRole.AssistantManager) ?? club.StaffIn(StaffRole.FirstTeamCoach);
        club.VacantSince = world.Date;
        var rng = Rng.For(world.Seed, "vacancy", club.Id.Value, world.Date.DayNumber);
        club.HireDecisionDate = world.Date.AddDays(rng.Next(7, 22));

        // A fresh AI candidate joins the market for every vacancy.
        for (int i = 0; i < 1; i++)
        {
            var m = WorldGenerator.NewManager(world, rng, (int)Math.Clamp(club.Reputation * (0.6 + rng.NextDouble() * 0.5), 300, 9_500));
            m.UnemployedSince = world.Date;
        }

        // An unemployed player whose reputation comfortably fits is approached (never by the club that just let them go).
        if (!playerWasManager && world.Career is { Club: null } k && world.Manager(k.Manager).Reputation >= RequiredReputation(club) + 1000 && k.Applications.Add(club.Id.Value))
            Inbox.Add(world, InboxCategory.Jobs, $"{club.Name} have asked about you",
                $"{club.Name} are looking for a manager and have added you to their list of candidates.", stops: true);
    }

    public static IReadOnlyList<Vacancy> Vacancies(World world)
        => world.Clubs.Where(c => c.Manager is null && c.VacantSince is not null)
                      .Select(c => new Vacancy(c.Id, c.Name, world.Competition(c.Competition).Name, world.Tier(c.Id), c.Reputation, RequiredReputation(c), c.VacantSince!.Value))
                      .ToList();

    /// <summary>Daily: boards decide on vacancies whose decision day has come; offers to the player expire.</summary>
    public static void Daily(World world)
    {
        var career = world.Career;
        if (career is not null)
        {
            foreach (var o in career.Offers.ToList())
            {
                if (o.Expires > world.Date) continue;
                career.Offers.Remove(o);
                if (career.FindItem(o.InboxId) is { Outcome: DecisionOutcome.Pending } item) item.Outcome = DecisionOutcome.Expired;
                var club = world.Club(o.Club);
                if (club.Manager is null) HireBestAi(world, club);
            }
        }
        foreach (var club in world.Clubs)
        {
            if (club.Manager is not null || club.HireDecisionDate is not { } day || day > world.Date) continue;
            if (career is not null && career.Offers.Any(o => o.Club == club.Id)) continue;
            Decide(world, club);
        }
    }

    private static void Decide(World world, Club club)
    {
        var ranked = RankCandidates(world, club);
        if (ranked.Count == 0) return;
        var best = ranked[0].Manager;
        if (best.IsHuman && world.Career is { } career)
        {
            club.HireDecisionDate = null;
            var item = Inbox.Add(world, InboxCategory.Jobs, $"Job offer: {club.Name}",
                $"The board of {club.Name} ({world.Competition(club.Competition).Name}) offers you the manager's job, " +
                $"on £{Economics.ManagerWage(best.Reputation, world.Tier(club.Id)):N0} a week. The offer is open for {OfferDays} days.",
                decision: DecisionKind.JobOffer, subject: club.Id.Value);
            item.Expires = world.Date.AddDays(OfferDays);
            career.Offers.Add(new JobOffer(club.Id, item.Expires.Value, item.Id));
            return;
        }
        Appoint(world, club, best);
    }

    private static void HireBestAi(World world, Club club)
    {
        var best = RankCandidates(world, club).FirstOrDefault(c => !c.Manager.IsHuman);
        if (best is not null) Appoint(world, club, best.Manager);
    }

    public sealed record Candidate(Manager Manager, double Score);

    /// <summary>
    /// score = reputationFit + recordVsExpectation + experience + recentForm − unemploymentDecay + noise.
    /// Only candidates at or above the club's required reputation are shortlisted; the player only if they applied or were approached.
    /// </summary>
    public static List<Candidate> RankCandidates(World world, Club club)
    {
        int required = RequiredReputation(club), tier = world.Tier(club.Id);
        var career = world.Career;
        var list = new List<Candidate>();
        foreach (var m in world.Managers.ToList()) // snapshot: a vacancy adds fresh candidates
        {
            if (m is null || m.Retired || m.Club is not null || m.Reputation < required) continue;
            if (m.IsHuman && (career is null || !career.Applications.Contains(club.Id.Value))) continue;
            if (!m.IsHuman && m.Reputation > club.Reputation * 2 + 1000) continue; // AI managers don't step far down
            if (world.Stints.Any(s => s.Manager == m.Id && s.Club == club.Id && s.EndReason == StintEnd.Dismissed
                                      && s.End is { } e && world.Date.DayNumber - e.DayNumber < 730)) continue; // not someone this board sacked recently
            list.Add(new Candidate(m, Score(world, club, tier, m)));
        }
        return list.OrderByDescending(c => c.Score).ThenBy(c => c.Manager.Id.Value).ToList();
    }

    public static double Score(World world, Club club, int tier, Manager m)
    {
        // Fit peaks at the club's own level: below it counts heavily against, above it only a little.
        double gap = m.Reputation - club.Reputation;
        double repFit = 3 - (gap < 0 ? -gap / 600.0 : gap / 1500.0);
        var stints = world.Stints.Where(s => s.Manager == m.Id && s.Played > 0).ToList();
        int played = stints.Sum(s => s.Played);
        double record = played == 0 ? 0 : Math.Clamp(stints.Sum(s => s.PpgVsExpected * s.Played) / played * 2.5, -2.5, 2.5);
        double experience = Math.Min(2, played / 100.0) + (stints.Any(s => s.Tier <= tier) ? 0.5 : 0);
        var last = stints.Where(s => s.End is not null).OrderByDescending(s => s.End).FirstOrDefault();
        double recent = last is not null && world.Date.DayNumber - last.End!.Value.DayNumber < 730 ? Math.Clamp(last.PpgVsExpected * 1.5, -1, 1) : 0;
        double decay = m.UnemployedSince is { } u ? Math.Min(2, (world.Date.DayNumber - u.DayNumber) / 30.0 * 0.15) : 0;
        double noise = Rng.For(world.Seed, "candidate", club.Id.Value, (long)world.Date.DayNumber << 24 | (uint)m.Id.Value).NextGaussian() * 0.6;
        return repFit + record + experience + recent - decay + noise;
    }

    /// <summary>30 June: manager contracts ending today are renewed for two years.</summary>
    public static void RenewContracts(World world)
    {
        foreach (var club in world.Clubs)
        {
            if (club.Manager is not { } mid || world.ActiveContract(mid) is not { } c || c.End > world.Date) continue;
            c.End = new DateOnly(world.SeasonYear + 2, 6, 30);
            c.WeeklyWage = Math.Max(c.WeeklyWage, Economics.ManagerWage(world.Manager(mid).Reputation, world.Tier(club.Id)));
            if (world.Manager(mid).IsHuman)
                Staffing.Notify(world, club.Id, InboxCategory.Board, "Contract extended",
                    $"The board has extended your contract to {c.End:d MMM yyyy} on £{c.WeeklyWage:N0} a week.");
        }
    }

    /// <summary>30 June: old managers retire (employed ones leave a vacancy); long-term unemployed AI managers leave the game.</summary>
    public static void Retirements(World world)
    {
        foreach (var m in world.Managers.ToList()) // snapshot: a vacancy adds fresh candidates
        {
            if (m is null || m.Retired || m.IsHuman) continue;
            int age = m.Age(world.Date);
            if (m.Club is { } clubId && age >= 70)
            {
                var club = world.Club(clubId);
                if (club.CurrentStint is { } si) { world.Stints[si].End = world.Date; world.Stints[si].EndReason = StintEnd.Retired; }
                if (world.ActiveContract(m.Id) is { } c) c.Status = ContractStatus.Expired;
                Vacate(world, club);
                m.Retired = true;
            }
            else if (m.Club is null && (age >= 68 || (m.UnemployedSince is { } u && world.Date.DayNumber - u.DayNumber > 540)))
                m.Retired = true;
        }
        var rng = Rng.For(world.Seed, "manager-pool", world.SeasonYear);
        int pool = world.Managers.Count(m => m is { Club: null, Retired: false, IsHuman: false });
        for (int i = pool; i < MinPool; i++) NewUnemployed(world, rng, rng.Next(500, 5000));
    }

    private static void NewUnemployed(World world, Rng rng, int rep)
    {
        var m = WorldGenerator.NewManager(world, rng, rep);
        m.UnemployedSince = world.Date;
    }
}
