using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Match;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Core.Careers;

/// <summary>
/// The player's delegates. Every action an AI club takes automatically goes through here for the player's club,
/// so the delegation mode and approval limit decide whether it happens, is proposed, or waits for the player.
/// </summary>
public static class Delegates
{
    public const int DecisionDays = 7;

    static bool IsPlayerClub(World world, ClubId club) => world.Career?.Club == club;

    static string DelegateName(World world, ClubId club, Department d)
    {
        var role = d switch { Department.FirstTeam => StaffRole.AssistantManager, Department.Recruitment => StaffRole.ChiefScout, _ => StaffRole.AssistantManager };
        return world.Club(club).StaffIn(role) is { } id ? world.PersonName(id) : $"(vacant {Staff.RoleName(role)})";
    }

    static void Log(World world, ClubId club, Department d, string action, string reason)
    {
        var career = world.Career!;
        career.DepartmentLog.Add(new DepartmentLogEntry(world.Date, d, DelegateName(world, club, d), action, reason));
        if (career[d].Mode == DelegationMode.Automatic)
            Inbox.Add(world, d switch { Department.FirstTeam => InboxCategory.FirstTeam, Department.Recruitment => InboxCategory.Recruitment, _ => InboxCategory.Contracts },
                      action, $"{DelegateName(world, club, d)}: {reason}");
    }

    // ---------------------------------------------------------------- team selection

    /// <summary>Team selection for any club. AI clubs: the assistant (quality affects fitness judgement). Player's club: by delegation.</summary>
    public static TeamSheet PickTeam(World world, Club club, DateOnly date)
    {
        double fitnessWeight = Staffing.SelectionFitnessWeight(world, club.Id);
        if (!IsPlayerClub(world, club.Id)) return Selection.Pick(world, club, date, fitnessWeight: fitnessWeight);

        var career = world.Career!;
        var mode = career[Department.FirstTeam].Mode;
        bool useOwn = mode == DelegationMode.Manual
                      || (mode == DelegationMode.AskMe && career.Inbox.Any(i => i.Decision == DecisionKind.ApproveSelection && i.Date == date.AddDays(-1) && i.Outcome == DecisionOutcome.Rejected));
        if (useOwn)
        {
            if (OwnSelection(world, club, date) is { } own)
            {
                career.DepartmentLog.Add(new DepartmentLogEntry(date, Department.FirstTeam, "You", "Team selected", "Your chosen line-up."));
                return own;
            }
            var fallback = Selection.Pick(world, club, date, fitnessWeight: fitnessWeight);
            career.DepartmentLog.Add(new DepartmentLogEntry(date, Department.FirstTeam, DelegateName(world, club.Id, Department.FirstTeam), "Team selected",
                "No valid line-up was set, so the assistant picked the team."));
            Inbox.Add(world, InboxCategory.FirstTeam, "The assistant picked the team", "No valid line-up was set for today's match, so your assistant picked it: " + Describe(world, fallback));
            return fallback;
        }
        var sheet = Selection.Pick(world, club, date, fitnessWeight: fitnessWeight);
        Log(world, club.Id, Department.FirstTeam, "Team selected", Describe(world, sheet));
        return sheet;
    }

    static TeamSheet? OwnSelection(World world, Club club, DateOnly date)
    {
        var career = world.Career!;
        if (career.SelectedStarters is not { Count: 11 } starters) return null;
        var players = starters.Select(id => world.Players[id.Value]).ToList();
        if (players.Any(p => p is null || p.Club != club.Id || !p.IsAvailable(date))) return null;
        if (players.Count(p => p!.Position == Position.GK) != 1) return null;
        var bench = (career.SelectedBench ?? []).Select(id => world.Players[id.Value])
            .Where(p => p is not null && p.Club == club.Id && p.IsAvailable(date) && !starters.Contains(p.Id)).Take(7).ToList();
        return new TeamSheet(club.Id, club.Tactic, players!, bench!);
    }

    public static string Describe(World world, TeamSheet s)
        => string.Join(", ", s.Starters.Select(p => $"{p.Name} ({p.Position})"));

    /// <summary>Player command: set the line-up used when selection is Manual (or after rejecting the assistant's).</summary>
    public static CommandResult SetSelection(World world, IReadOnlyList<PersonId> starters, IReadOnlyList<PersonId>? bench = null)
    {
        var career = world.Career;
        if (career?.Club is not { } clubId) return CommandResult.Fail("You are not managing a club.");
        if (starters.Count != 11 || starters.Distinct().Count() != 11) return CommandResult.Fail("Pick exactly 11 different starters.");
        foreach (var id in starters.Concat(bench ?? []))
            if (world.Players[id.Value] is not { } p || p.Club != clubId) return CommandResult.Fail($"{world.PersonName(id)} is not in your squad.");
        if (starters.Count(id => world.Player(id).Position == Position.GK) != 1) return CommandResult.Fail("Pick exactly one goalkeeper.");
        career.SelectedStarters = starters.ToList();
        career.SelectedBench = (bench ?? []).Where(b => !starters.Contains(b)).Take(7).ToList();
        foreach (var i in career.Inbox.Where(i => i.Decision == DecisionKind.PickTeam && i.Outcome == DecisionOutcome.Pending)) i.Outcome = DecisionOutcome.Approved;
        return CommandResult.Success("Line-up saved.");
    }

    // ---------------------------------------------------------------- recruitment (free agents in S1b; bids arrive in S1c)

    /// <summary>The recruitment delegate wants to sign this free agent for the player's club.</summary>
    public static void ProposeSigning(World world, ClubId clubId, Player p, long weeklyWage, int years)
    {
        var career = world.Career!;
        var del = career[Department.Recruitment];
        if (del.Mode == DelegationMode.Manual) return;
        if (career.PendingDecisions.Any(i => i.Decision == DecisionKind.SignPlayer)) return; // one proposal at a time
        // Do not re-propose a player the manager has recently turned down or let lapse.
        if (career.Inbox.Any(i => i.Decision == DecisionKind.SignPlayer && i.Subject == p.Id.Value && world.Date.DayNumber - i.Date.DayNumber < 60)) return;
        long cost = weeklyWage * 52;
        string what = $"{p.FullName} ({p.Position}, age {p.Age(world.Date)}, ability {p.Ability:0.0}) on £{weeklyWage:N0} a week for {years} years";
        if (del.Mode == DelegationMode.AskMe || cost > del.ApprovalLimit)
        {
            string why = del.Mode == DelegationMode.AskMe ? "The chief scout asks for your approval."
                : $"First-year cost £{cost:N0} is above your approval limit of £{del.ApprovalLimit:N0}.";
            var item = Inbox.Add(world, InboxCategory.Recruitment, $"Sign {p.Name}?", $"Proposal: {what}. {why}", decision: DecisionKind.SignPlayer, subject: p.Id.Value);
            item.Wage = weeklyWage; item.Years = years; item.Amount = cost; item.Expires = world.Date.AddDays(DecisionDays);
            career.DepartmentLog.Add(new DepartmentLogEntry(world.Date, Department.Recruitment, DelegateName(world, clubId, Department.Recruitment), $"Asked to sign {p.Name}", why));
            return;
        }
        world.Sign(p, clubId, new DateOnly(world.SeasonYear + years, 6, 30), weeklyWage);
        Log(world, clubId, Department.Recruitment, $"Signed {p.Name}", $"Signed {what}. First-year cost £{cost:N0}.");
    }

    /// <summary>Player command: sign a free agent personally.</summary>
    public static CommandResult SignFreeAgent(World world, PersonId playerId, long weeklyWage, int years)
    {
        var career = world.Career;
        if (career?.Club is not { } clubId) return CommandResult.Fail("You are not managing a club.");
        if (world.Players[playerId.Value] is not { Retired: false, Club: null } p) return CommandResult.Fail("That player is not a free agent.");
        if (!GameSimulator.InTransferWindow(world.Date)) return CommandResult.Fail("The transfer window is closed.");
        if (years is < 1 or > 5) return CommandResult.Fail("Contracts run for 1 to 5 years.");
        long asking = Economics.MarketWage(world, p.Ability, clubId);
        if (weeklyWage < asking) return CommandResult.Fail($"{p.Name} wants at least £{asking:N0} a week.");
        var club = world.Club(clubId);
        if (Economics.WeeklyWageBill(world, clubId) + weeklyWage > club.WageBudget)
            return CommandResult.Fail("That would take the wage bill over budget.");
        world.Sign(p, clubId, new DateOnly(world.SeasonYear + years, 6, 30), weeklyWage);
        return CommandResult.Success($"{p.Name} signed.");
    }

    // ---------------------------------------------------------------- contracts

    /// <summary>1 May: the contracts delegate's renewals for the player's club (AI logic chose the renewal terms).</summary>
    public static void ProposeRenewals(World world, ClubId clubId, IReadOnlyList<(Player Player, long Wage, int Years)> wanted, IReadOnlyList<Player> expiring)
    {
        var career = world.Career!;
        var del = career[Department.Contracts];
        if (del.Mode == DelegationMode.Manual)
        {
            if (expiring.Count > 0)
                Inbox.Add(world, InboxCategory.Contracts, $"{expiring.Count} contracts expire on 30 June",
                    "You run contracts yourself. Renew anyone you want to keep before 30 June:\n" +
                    string.Join("\n", expiring.Select(p => $"- {p.FullName} ({p.Position}, {p.Age(world.Date)}, ability {p.Ability:0.0}), £{world.ActiveContract(p.Id)?.WeeklyWage:N0}/wk")), stops: true);
            return;
        }
        foreach (var (p, wage, years) in wanted)
        {
            long cost = wage * 52;
            if (del.Mode == DelegationMode.AskMe || cost > del.ApprovalLimit)
            {
                var item = Inbox.Add(world, InboxCategory.Contracts, $"Renew {p.Name}?",
                    $"Offer {p.FullName} £{wage:N0} a week for {years} more years (first-year cost £{cost:N0}).",
                    decision: DecisionKind.RenewContract, subject: p.Id.Value);
                item.Wage = wage; item.Years = years; item.Amount = cost; item.Expires = new DateOnly(world.SeasonYear + 1, 6, 29);
                continue;
            }
            Renew(world, p, wage, years);
            Log(world, clubId, Department.Contracts, $"Renewed {p.Name}", $"New deal: £{wage:N0} a week until {world.ActiveContract(p.Id)!.End:yyyy}.");
        }
    }

    static void Renew(World world, Player p, long wage, int years)
    {
        var c = world.ActiveContract(p.Id)!;
        c.End = new DateOnly(world.SeasonYear + 1 + years, 6, 30);
        c.WeeklyWage = wage;
    }

    /// <summary>Player command: renew a player's contract personally.</summary>
    public static CommandResult RenewContract(World world, PersonId playerId, long weeklyWage, int years)
    {
        if (world.Career?.Club is not { } clubId) return CommandResult.Fail("You are not managing a club.");
        if (world.Players[playerId.Value] is not { } p || p.Club != clubId || world.ActiveContract(p.Id) is null) return CommandResult.Fail("Not one of your players.");
        long asking = Economics.MarketWage(world, p.Ability, clubId);
        if (weeklyWage < asking) return CommandResult.Fail($"{p.Name} wants at least £{asking:N0} a week.");
        if (years is < 1 or > 5) return CommandResult.Fail("Contracts run for 1 to 5 years.");
        Renew(world, p, weeklyWage, years);
        return CommandResult.Success($"{p.Name} renewed.");
    }

    // ---------------------------------------------------------------- daily

    /// <summary>Daily (before matches): expire stale decisions and prepare tomorrow's selection prompts.</summary>
    public static void Daily(World world)
    {
        var career = world.Career;
        if (career is null) return;
        foreach (var i in career.Inbox)
            if (i.NeedsAction && i.Decision != DecisionKind.JobOffer && i.Expires is { } e && e <= world.Date) i.Outcome = DecisionOutcome.Expired;

        if (career.Club is not { } clubId) return;
        var tomorrow = world.Date.AddDays(1);
        var fixture = world.Fixtures.FirstOrDefault(f => f.Date == tomorrow && !f.Played && (f.Home == clubId || f.Away == clubId));
        if (fixture is null) return;
        var club = world.Club(clubId);
        var opponent = world.Club(fixture.Home == clubId ? fixture.Away : fixture.Home);
        switch (career[Department.FirstTeam].Mode)
        {
            case DelegationMode.Manual when OwnSelection(world, club, tomorrow) is null:
                var pick = Inbox.Add(world, InboxCategory.FirstTeam, $"Pick your team for {opponent.ShortName}",
                    "You run team selection yourself and there is no valid line-up for tomorrow. Set one, or approve to let your assistant pick.",
                    decision: DecisionKind.PickTeam, subject: fixture.Id.Value);
                pick.Expires = tomorrow;
                break;
            case DelegationMode.AskMe:
                var proposal = Selection.Pick(world, club, tomorrow, fitnessWeight: Staffing.SelectionFitnessWeight(world, clubId));
                var ask = Inbox.Add(world, InboxCategory.FirstTeam, $"Assistant's team for {opponent.ShortName}",
                    "Proposed XI: " + Describe(world, proposal) + ". Reject to use your own line-up.", decision: DecisionKind.ApproveSelection, subject: fixture.Id.Value);
                ask.Expires = tomorrow;
                break;
        }
    }

    // ---------------------------------------------------------------- decisions

    /// <summary>Player command: answer a decision in the inbox.</summary>
    public static CommandResult Resolve(World world, int inboxId, bool approve)
    {
        var career = world.Career;
        if (career?.FindItem(inboxId) is not { } item) return CommandResult.Fail("No such inbox item.");
        if (!item.NeedsAction) return CommandResult.Fail("That item does not need a decision.");
        if (!approve)
        {
            item.Outcome = DecisionOutcome.Rejected;
            if (item.Decision == DecisionKind.JobOffer) CareerCommands.DeclineOffer(world, item);
            return CommandResult.Success("Rejected.");
        }

        CommandResult result;
        switch (item.Decision)
        {
            case DecisionKind.SignPlayer:
                if (career.Club is not { } clubId) return CommandResult.Fail("You are not managing a club.");
                if (world.Players[item.Subject] is not { Retired: false, Club: null } p) { item.Outcome = DecisionOutcome.Expired; return CommandResult.Fail("The player has signed elsewhere."); }
                world.Sign(p, clubId, new DateOnly(world.SeasonYear + item.Years, 6, 30), item.Wage);
                career.DepartmentLog.Add(new DepartmentLogEntry(world.Date, Department.Recruitment, "You", $"Approved signing {p.Name}", $"£{item.Wage:N0} a week."));
                result = CommandResult.Success($"{p.Name} signed.");
                break;
            case DecisionKind.RenewContract:
                if (world.Players[item.Subject] is not { } r || r.Club != career.Club || world.ActiveContract(r.Id) is null) { item.Outcome = DecisionOutcome.Expired; return CommandResult.Fail("No longer possible."); }
                Renew(world, r, item.Wage, item.Years);
                result = CommandResult.Success($"{r.Name} renewed.");
                break;
            case DecisionKind.JobOffer:
                result = CareerCommands.AcceptOffer(world, item);
                if (!result.Ok) return result;
                break;
            default:
                result = CommandResult.Success("Approved.");
                break;
        }
        item.Outcome = DecisionOutcome.Approved;
        return result;
    }

    /// <summary>Player command: change a department's delegation. Takes effect immediately.</summary>
    public static CommandResult SetDelegation(World world, Department d, DelegationMode mode, long? approvalLimit = null)
    {
        if (world.Career is not { } career) return CommandResult.Fail("No player career.");
        career[d].Mode = mode;
        if (approvalLimit is { } limit) career[d].ApprovalLimit = Math.Max(0, limit);
        foreach (var i in career.Inbox.Where(i => i.NeedsAction && DepartmentOf(i.Decision) == d && mode == DelegationMode.Manual)) i.Outcome = DecisionOutcome.Superseded;
        return CommandResult.Success($"{d}: {mode}, approval limit £{career[d].ApprovalLimit:N0}.");
    }

    static Department? DepartmentOf(DecisionKind k) => k switch
    {
        DecisionKind.SignPlayer => Department.Recruitment,
        DecisionKind.RenewContract => Department.Contracts,
        DecisionKind.ApproveSelection or DecisionKind.PickTeam => Department.FirstTeam,
        _ => null,
    };
}
