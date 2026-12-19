using Clubhouse.Core.Domain;

namespace Clubhouse.Core.Clubs;

/// <summary>
/// When and how a project starts and is paid for. By default, work starts today and is paid in full at the start, as it
/// always was. Work can instead be scheduled to start on a later date (nothing is paid and no stand closes until then),
/// and paid in stages: a deposit when work starts, a stage each month, and the rest on completion.
/// </summary>
/// <param name="StartOn">The day work starts; null, today or earlier means today.</param>
/// <param name="Staged">Pay in stages rather than in full at the start.</param>
public readonly record struct ProjectTerms(DateOnly? StartOn = null, bool Staged = false);

/// <summary>
/// The project lifecycle shared by every kind of work: the stands, facilities, the training ground and the estate.
/// Approved work is scheduled or starts at once; it is under construction until its end date, then complete. The club
/// can cancel it before then: what was paid is spent, and stages not yet due are never paid.
/// </summary>
public static class Projects
{
    /// <summary>The share of the cost paid as a deposit when staged work starts.</summary>
    public const double DepositShare = 0.2;
    /// <summary>Days between stage payments.</summary>
    public const int StageDays = 30;

    /// <summary>One payment for a project: the deposit (0), a monthly stage, or the last, on completion.</summary>
    public sealed record Stage(int Index, DateOnly Due, long Amount, string Label);

    /// <summary>A project's payments, in order; they add up to its cost.</summary>
    public static IReadOnlyList<Stage> Stages(FacilityProject p)
    {
        if (!p.Staged) return [new Stage(0, p.Start, p.Cost, "Paid in full")];
        long deposit = (long)Math.Round(p.Cost * DepositShare);
        int days = Math.Max(1, p.End.DayNumber - p.Start.DayNumber);
        int n = Math.Max(1, (days + StageDays - 1) / StageDays);
        long rest = p.Cost - deposit, each = rest / n;
        var stages = new List<Stage>(n + 1) { new(0, p.Start, deposit, "Deposit") };
        for (int i = 1; i <= n; i++)
        {
            bool last = i == n;
            stages.Add(new Stage(i, last ? p.End : p.Start.AddDays(StageDays * i), last ? rest - each * (n - 1) : each,
                last ? "On completion" : $"Stage {i}"));
        }
        return stages;
    }

    /// <summary>The ledger key of a project's payment: a stage posted twice is refused.</summary>
    public static string Key(FacilityProject p, int stage) => p.Staged ? $"project:{p.Id}:stage:{stage}" : $"project:{p.Id}";

    /// <summary>The project's next payment still to come, if any.</summary>
    public static Stage? NextPayment(World world, FacilityProject p)
        => p.Booked ? Stages(p).FirstOrDefault(s => !world.Ledger.Contains(Key(p, s.Index))) : null;

    /// <summary>The work starts later than today, so it is scheduled rather than begun.</summary>
    public static bool Later(World world, ProjectTerms terms) => terms.StartOn is { } d && d > world.Date;

    /// <summary>Why work can't be scheduled for that day, or null if it can.</summary>
    public static string? CantSchedule(World world, ProjectTerms terms)
        => terms.StartOn is { } d && d > world.Date.AddYears(2) ? "Work can be scheduled up to two years ahead." : null;

    /// <summary>
    /// Commit an approved project: scheduled for later, or started today (paid in full or its deposit, and its stand
    /// closed). <paramref name="started"/> runs when work starts today, as part of the same ledger operation: the news,
    /// and anything else the kind of work does at its start.
    /// </summary>
    public static void Commit(World world, FacilityProject p, ProjectTerms terms, Action? started = null)
    {
        p.Staged = terms.Staged;
        if (Later(world, terms))
        {
            int days = p.End.DayNumber - p.Start.DayNumber;
            p.Start = terms.StartOn!.Value;
            p.End = p.Start.AddDays(days);
            p.Status = ProjectStatus.Scheduled;
            world.Ledger.Run($"project:{p.Id}:scheduled", () =>
            {
                world.Projects.Add(p);
                var club = world.Club(p.Club);
                world.News.Add($"{world.Date:d MMM yyyy}: {club.Name} plan {Describe(p)}, to start on {p.Start:d MMM yyyy} (£{p.Cost:N0}).");
            });
            return;
        }
        p.Status = ProjectStatus.InProgress;
        world.Ledger.Run($"project:{p.Id}:start", () =>
        {
            Close(world, p);
            world.Projects.Add(p);
            Pay(world, p);
            started?.Invoke();
        });
    }

    /// <summary>
    /// Daily, before projects finish: scheduled work whose day has come starts, and staged work pays each stage that is
    /// due. The last stage falls on the end date, so it is paid before the work is finished.
    /// </summary>
    public static void Daily(World world)
    {
        foreach (var p in world.Projects)
        {
            if (p.Status == ProjectStatus.Scheduled && p.Start <= world.Date) Begin(world, p);
            if (p.Status == ProjectStatus.InProgress && p.Staged) Pay(world, p);
        }
    }

    static void Begin(World world, FacilityProject p)
    {
        world.Ledger.Run($"project:{p.Id}:start", () =>
        {
            p.Status = ProjectStatus.InProgress;
            Close(world, p);
            Pay(world, p);
            var club = world.Club(p.Club);
            world.News.Add($"{world.Date:d MMM yyyy}: {club.Name} start work on {Describe(p)} (£{p.Cost:N0}).");
            if (world.Career?.Club == p.Club)
                Staffing.Notify(world, p.Club, InboxCategory.Finance, $"Work starts: {Describe(p)}",
                    $"Work on {Describe(p)} has started as planned, and should be finished by {p.End:d MMM yyyy}."
                    + (p.Staged ? $" The deposit of £{Stages(p)[0].Amount:N0} is paid; the rest follows month by month." : $" £{p.Cost:N0} is paid."));
        });
    }

    /// <summary>Pay every stage due by today and not yet paid, never more than the project's cost.</summary>
    static void Pay(World world, FacilityProject p)
    {
        foreach (var s in Stages(p))
        {
            if (s.Due > world.Date) break;
            string key = Key(p, s.Index);
            world.Ledger.Run(key, () =>
            {
                long amount = Math.Min(s.Amount, p.Cost - p.Paid);
                if (amount <= 0) return;
                world.Post(p.Club, FinanceCategory.Construction, -amount, key);
                p.Paid += amount;
            });
        }
    }

    /// <summary>Stand work closes part of its stand while it is under way.</summary>
    static void Close(World world, FacilityProject p)
    {
        if (!Stadium.IsStandWork(p.Work)) return;
        var stand = Stadium.StandOf(world.Club(p.Club), p.Stand);
        stand.Status = StandStatus.UnderConstruction;
        stand.ClosedSeats = p.ClosedSeats;
    }

    /// <summary>
    /// Cancel one of the club's projects that is scheduled or under construction. What has been paid is spent; stages
    /// not yet due are not paid. A stand closed for the work reopens as it was.
    /// </summary>
    public static CommandResult Cancel(World world, ClubId clubId, int projectId)
    {
        if (projectId < 0 || projectId >= world.Projects.Count || world.Projects[projectId] is not { } p || p.Club != clubId)
            return CommandResult.Fail("The club has no such project.");
        if (!p.Booked) return CommandResult.Fail(p.Status == ProjectStatus.Complete ? "That work is finished." : "That work isn't going ahead.");
        bool started = p.Status == ProjectStatus.InProgress;
        long saved = p.Cost - p.Paid;
        world.Ledger.Run($"project:{p.Id}:cancel", () =>
        {
            p.Status = ProjectStatus.Cancelled;
            if (started && Stadium.IsStandWork(p.Work))
            {
                var stand = Stadium.StandOf(world.Club(clubId), p.Stand);
                stand.Status = StandStatus.Open;
                stand.ClosedSeats = 0;
            }
            p.End = world.Date;
            if (p.Work == StadiumWork.Facility && p.Facility is { } key) Campus.Release(world.Club(clubId), key);
            world.News.Add($"{world.Date:d MMM yyyy}: {world.Club(clubId).Name} call off {Describe(p)}.");
        });
        string what = Describe(p);
        if (!started) return CommandResult.Success($"Cancelled {what} before it started: nothing was paid.");
        return CommandResult.Success(p.Paid == 0 ? $"Cancelled {what}." : saved > 0
            ? $"Cancelled {what}. The £{p.Paid:N0} paid is spent; the £{saved:N0} still to pay won't be."
            : $"Cancelled {what}. It was paid for in full, and that money is spent.");
    }

    /// <summary>What a project builds, in words: "a roof on the West Stand", "the gym (level 3)".</summary>
    public static string Describe(FacilityProject p)
        => StadiumFacilities.Describe(p) ?? (Stadium.IsGroundWide(p.Work)
            ? Stadium.Describe(p.Work, p.AddedSeats, p.Section)
            : $"{Stadium.Describe(p.Work, p.AddedSeats, p.Section)} on the {Names.Stand(p.Stand)}");
}
