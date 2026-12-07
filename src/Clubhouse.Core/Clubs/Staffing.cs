using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Random;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Core.Clubs;

public sealed record CommandResult(bool Ok, string Message)
{
    public static CommandResult Success(string message) => new(true, message);
    public static CommandResult Fail(string message) => new(false, message);
}

/// <summary>Key staff: generation, hiring, dismissal with severance, contracts and department quality.</summary>
public static class Staffing
{
    /// <summary>Department quality used when a role is vacant: well below any competent professional.</summary>
    public const double VacancyQuality = 4;
    public const int PoolPerRole = 6;
    public const int MaxSeveranceWeeks = 52;

    /// <summary>Quality (1..20) of the department run by this role at this club; a vacancy gives <see cref="VacancyQuality"/>.</summary>
    public static double Quality(World world, ClubId club, StaffRole role)
        => world.Club(club).StaffIn(role) is { } id ? world.StaffMember(id).Quality : VacancyQuality;

    /// <summary>Injury lay-off multiplier from the medical department: a vacancy is 1.5×, an elite physio 0.8×.</summary>
    public static double RecoveryMultiplier(World world, ClubId club)
        => world.Club(club).StaffIn(StaffRole.HeadPhysio) is null ? 1.5 : 1.3 - 0.025 * Quality(world, club, StaffRole.HeadPhysio);

    /// <summary>Player development multiplier from the first-team coach (1.0 at quality 10).</summary>
    public static double TrainingMultiplier(World world, ClubId club) => 0.75 + 0.025 * Quality(world, club, StaffRole.FirstTeamCoach);

    /// <summary>How much the assistant weighs fitness when picking a team: poor assistants pick tired players.</summary>
    public static double SelectionFitnessWeight(World world, ClubId club) => 0.1 + 0.025 * Quality(world, club, StaffRole.AssistantManager);

    /// <summary>Youth intake level bonus from the head of youth development (0 at quality 10).</summary>
    public static double YouthBonus(World world, ClubId club) => (Quality(world, club, StaffRole.HeadOfYouth) - 10) * 0.08;

    public static Staff NewStaff(World world, Rng rng, StaffRole role, double level)
    {
        var s = new Staff
        {
            Id = new PersonId(world.NextPersonId()), FirstName = rng.Pick(WorldGenerator.FirstNames), LastName = rng.Pick(WorldGenerator.LastNames),
            BirthDate = new DateOnly(world.Date.Year - rng.Next(30, 64), rng.Next(1, 13), rng.Next(1, 29)), Role = role,
        };
        byte A(double v) => (byte)Math.Clamp((int)Math.Round(v + rng.NextGaussian() * 1.5), 1, 20);
        double off = level - 3;
        s.Coaching = A(role is StaffRole.FirstTeamCoach or StaffRole.AssistantManager ? level : off);
        s.Tactical = A(role == StaffRole.AssistantManager ? level + 0.5 : off);
        s.Judging = A(role == StaffRole.ChiefScout ? level : off);
        s.Medical = A(role == StaffRole.HeadPhysio ? level : off - 3);
        s.Youth = A(role == StaffRole.HeadOfYouth ? level + 0.5 : off);
        world.Staff[s.Id.Value] = s;
        return s;
    }

    /// <summary>Typical staff quality for a club in this tier.</summary>
    public static double TierStaffLevel(int tier) => tier switch { 1 => 13.5, 2 => 11, 3 => 9, _ => 7.5 };

    /// <summary>World generation: every club gets a full staff, plus a pool of unemployed candidates per role.</summary>
    public static void GenerateInitial(World world)
    {
        var rng = Rng.For(world.Seed, "staff-generate");
        foreach (var club in world.Clubs)
        {
            int tier = world.Tier(club.Id);
            foreach (var role in Staff.Roles)
            {
                var s = NewStaff(world, rng, role, TierStaffLevel(tier) + rng.NextGaussian() * 1.2);
                var end = new DateOnly(world.SeasonYear + 1 + rng.Next(0, 3), 6, 30);
                Appoint(world, club, s, Economics.StaffMarketWage(s.Quality, tier), end);
            }
        }
        TopUpPool(world);
    }

    /// <summary>Keeps a pool of unemployed candidates for every role (1 July each year).</summary>
    public static void TopUpPool(World world)
    {
        var rng = Rng.For(world.Seed, "staff-pool", world.Date.DayNumber);
        foreach (var role in Staff.Roles)
        {
            int have = world.Staff.Count(s => s is { Club: null, Retired: false } && s.Role == role);
            for (int i = have; i < PoolPerRole; i++)
            {
                int tier = rng.Next(1, world.Competitions.Max(c => c.Tier) + 1);
                var s = NewStaff(world, rng, role, TierStaffLevel(tier) + rng.NextGaussian() * 1.5);
                s.UnemployedSince = world.Date;
            }
        }
    }

    public static IEnumerable<Staff> Candidates(World world, StaffRole role)
        => world.Staff.Where(s => s is { Club: null, Retired: false } && s.Role == role).Select(s => s!)
                      .OrderByDescending(s => s.Quality).ThenBy(s => s.Id.Value);

    /// <summary>The wage a candidate asks for at this club.</summary>
    public static long AskingWage(World world, ClubId club, Staff s) => Economics.StaffMarketWage(s.Quality, world.Tier(club));

    /// <summary>Hire a candidate into a vacant role (player command; AI uses it too).</summary>
    public static CommandResult Hire(World world, ClubId clubId, PersonId candidate, long weeklyWage, int years)
    {
        var club = world.Club(clubId);
        if (world.Staff[candidate.Value] is not { } s) return CommandResult.Fail("That person is not a staff member.");
        if (s.Retired || s.Club is not null) return CommandResult.Fail($"{s.Name} is not available.");
        if (club.StaffIn(s.Role) is { } current)
            return CommandResult.Fail($"{Staff.RoleName(s.Role)} is already filled by {world.PersonName(current)}. Dismiss them first.");
        if (years is < 1 or > 5) return CommandResult.Fail("Contracts run for 1 to 5 years.");
        long asking = AskingWage(world, clubId, s);
        if (weeklyWage < asking) return CommandResult.Fail($"{s.Name} wants at least £{asking:N0} a week.");
        long bill = Economics.WeeklyWageBill(world, clubId);
        if (bill + weeklyWage > club.WageBudget)
            return CommandResult.Fail($"Over the wage budget: £{bill + weeklyWage:N0} a week against £{club.WageBudget:N0}.");

        var end = new DateOnly(world.SeasonYear + years, 6, 30);
        Appoint(world, club, s, weeklyWage, end);
        Notify(world, clubId, InboxCategory.Staff, $"{s.Name} joins as {Staff.RoleName(s.Role)}",
               $"{s.Name} (quality {s.Quality:0.0}) signed until {end:d MMM yyyy} on £{weeklyWage:N0} a week.");
        return CommandResult.Success($"{s.Name} hired as {Staff.RoleName(s.Role)}.");
    }

    private static void Appoint(World world, Club club, Staff s, long weeklyWage, DateOnly end)
    {
        var c = new Contract { Id = new ContractId(world.Contracts.Count), Person = s.Id, Club = club.Id, Start = world.Date, End = end, WeeklyWage = weeklyWage, Kind = ContractKind.Staff };
        world.Contracts.Add(c);
        world.InvalidateRosters();
        s.Club = club.Id; s.UnemployedSince = null;
        club.StaffByRole[(int)s.Role] = s.Id;
    }

    /// <summary>Severance owed: the remaining contract, capped at <see cref="MaxSeveranceWeeks"/> weeks, at 100%.</summary>
    public static long Severance(Contract c, DateOnly today)
    {
        int weeks = Math.Max(0, (c.End.DayNumber - today.DayNumber) / 7);
        return Math.Min(weeks, MaxSeveranceWeeks) * c.WeeklyWage;
    }

    /// <summary>Dismiss a staff member: terminate the contract, pay severance once, leave the role vacant.</summary>
    public static CommandResult Dismiss(World world, ClubId clubId, PersonId staffId)
    {
        var club = world.Club(clubId);
        if (world.Staff[staffId.Value] is not { } s || s.Club != clubId) return CommandResult.Fail("That person does not work here.");
        var contract = world.ActiveContract(staffId);
        long severance = contract is null ? 0 : Severance(contract, world.Date);
        world.Ledger.Run($"severance:{contract?.Id}", () =>
        {
            if (severance > 0) world.Post(clubId, FinanceCategory.Severance, -severance, $"severance:{contract!.Id}");
            if (contract is not null) contract.Status = ContractStatus.Terminated;
            club.StaffByRole[(int)s.Role] = null;
            s.Club = null; s.UnemployedSince = world.Date;
            world.InvalidateRosters();
        });
        Notify(world, clubId, InboxCategory.Staff, $"{s.Name} dismissed",
               $"{Staff.RoleName(s.Role)} is now vacant. Severance paid: £{severance:N0}. " +
               $"Until the role is filled, the department runs at reduced quality.");
        return CommandResult.Success($"{s.Name} dismissed; severance £{severance:N0}.");
    }

    /// <summary>
    /// 30 June: staff contracts ending today. AI clubs renew; the player's club renews unless contracts are run manually,
    /// in which case the person leaves and the role becomes vacant.
    /// </summary>
    public static void Expiries(World world)
    {
        var rng = Rng.For(world.Seed, "staff-expiry", world.SeasonYear);
        var career = world.Career;
        foreach (var club in world.Clubs)
        {
            foreach (var role in Staff.Roles)
            {
                if (club.StaffIn(role) is not { } id) continue;
                var c = world.ActiveContract(id);
                if (c is null || c.End > world.Date) continue;
                bool human = career?.Club == club.Id;
                if (human && career![Department.Contracts].Mode == DelegationMode.Manual)
                {
                    c.Status = ContractStatus.Expired;
                    var s = world.StaffMember(id);
                    club.StaffByRole[(int)role] = null; s.Club = null; s.UnemployedSince = world.Date;
                    Notify(world, club.Id, InboxCategory.Staff, $"{s.Name} has left", $"{s.Name}'s contract as {Staff.RoleName(role)} expired. The role is vacant.", stops: true);
                }
                else
                {
                    c.End = new DateOnly(world.SeasonYear + 1 + rng.Next(1, 3), 6, 30);
                    c.WeeklyWage = Math.Max(c.WeeklyWage, AskingWage(world, club.Id, world.StaffMember(id)));
                }
            }
        }
        world.InvalidateRosters();
    }

    /// <summary>Weekly: AI clubs fill vacant roles with the best candidate they can afford. Never acts for the player's club.</summary>
    public static void FillAiVacancies(World world)
    {
        foreach (var club in world.Clubs)
        {
            if (world.Career?.Club == club.Id) continue;
            foreach (var role in Staff.Roles)
            {
                if (club.StaffIn(role) is not null) continue;
                long headroom = Math.Max(club.WageBudget - Economics.WeeklyWageBill(world, club.Id), Economics.StaffMarketWage(TierStaffLevel(world.Tier(club.Id)) - 2, world.Tier(club.Id)));
                var pick = Candidates(world, role).FirstOrDefault(s => AskingWage(world, club.Id, s) <= headroom)
                           ?? Candidates(world, role).LastOrDefault();
                if (pick is null) continue;
                Appoint(world, club, pick, AskingWage(world, club.Id, pick), new DateOnly(world.SeasonYear + 2, 6, 30));
            }
        }
    }

    /// <summary>30 June: unemployed staff over 66, or out of work for two years, retire.</summary>
    public static void Retirements(World world)
    {
        foreach (var s in world.Staff)
        {
            if (s is null || s.Retired || s.Club is not null) continue;
            if (s.BirthDate.AddYears(66) <= world.Date || (s.UnemployedSince is { } u && world.Date.DayNumber - u.DayNumber > 730)) s.Retired = true;
        }
    }

    /// <summary>Weekly (player's club): a reminder for every vacant role.</summary>
    public static void WarnVacancies(World world)
    {
        if (world.Career?.Club is not { } clubId) return;
        var club = world.Club(clubId);
        foreach (var role in Staff.Roles)
        {
            if (club.StaffIn(role) is not null) continue;
            string effect = role switch
            {
                StaffRole.HeadPhysio => "Injured players will take longer to recover.",
                StaffRole.FirstTeamCoach => "Players will develop more slowly.",
                StaffRole.AssistantManager => "Team selection by the caretaker staff will ignore fitness.",
                StaffRole.HeadOfYouth => "Next youth intake will be weaker.",
                _ => "Recruitment judgement suffers.",
            };
            Notify(world, clubId, InboxCategory.Staff, $"Vacancy: {Staff.RoleName(role)}", $"The {Staff.RoleName(role)} role is vacant. {effect}");
        }
    }

    /// <summary>Post an inbox item if this club is the player's club.</summary>
    public static InboxItem? Notify(World world, ClubId club, InboxCategory cat, string title, string body, bool stops = false)
        => world.Career?.Club == club ? Inbox.Add(world, cat, title, body, stops) : null;
}

/// <summary>The player's inbox.</summary>
public static class Inbox
{
    public static InboxItem Add(World world, InboxCategory cat, string title, string body, bool stops = false,
                                DecisionKind decision = DecisionKind.None, int subject = -1)
    {
        var career = world.Career ?? throw new InvalidOperationException("No player career.");
        var item = new InboxItem
        {
            Id = career.NextInboxId++, Date = world.Date, Category = cat, Title = title, Body = body,
            StopsTime = stops || decision != DecisionKind.None, Decision = decision, Subject = subject,
        };
        career.Inbox.Add(item);
        return item;
    }
}
