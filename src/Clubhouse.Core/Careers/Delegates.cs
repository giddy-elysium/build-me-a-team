using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Market;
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
        var (sheet, record) = ChooseTeam(world, club, date);
        record?.Invoke();
        return sheet;
    }

    /// <summary>
    /// The team a club will field, without writing anything: the live match centre shows it before kick-off, and
    /// <see cref="PickTeam"/> plays the same eleven. <c>Record</c> writes the delegates' log and any inbox note.
    /// </summary>
    public static (TeamSheet Sheet, Action? Record) ChooseTeam(World world, Club club, DateOnly date)
    {
        double fitnessWeight = Staffing.SelectionFitnessWeight(world, club.Id);
        if (!IsPlayerClub(world, club.Id)) return (Selection.Pick(world, club, date, fitnessWeight: fitnessWeight), null);

        var career = world.Career!;
        var mode = career[Department.FirstTeam].Mode;
        bool useOwn = mode == DelegationMode.Manual
                      || (mode == DelegationMode.AskMe && career.Inbox.Any(i => i.Decision == DecisionKind.ApproveSelection && i.Date == date.AddDays(-1) && i.Outcome == DecisionOutcome.Rejected));
        if (useOwn)
        {
            if (OwnSelection(world, club, date) is { } own)
                return (own, () => career.DepartmentLog.Add(new DepartmentLogEntry(date, Department.FirstTeam, "You", "Team selected", "Your chosen line-up.")));
            var fallback = Selection.Pick(world, club, date, fitnessWeight: fitnessWeight);
            return (fallback, () =>
            {
                career.DepartmentLog.Add(new DepartmentLogEntry(date, Department.FirstTeam, DelegateName(world, club.Id, Department.FirstTeam), "Team selected",
                    "No valid line-up was set, so the assistant picked the team."));
                Inbox.Add(world, InboxCategory.FirstTeam, "The assistant picked the team", "No valid line-up was set for today's match, so your assistant picked it: " + Describe(world, fallback));
            }
            );
        }
        var sheet = Selection.Pick(world, club, date, fitnessWeight: fitnessWeight);
        return (sheet, () => Log(world, club.Id, Department.FirstTeam, "Team selected", Describe(world, sheet)));
    }

    static TeamSheet? OwnSelection(World world, Club club, DateOnly date)
    {
        var career = world.Career!;
        if (career.SelectedStarters is not { Count: 11 } starters) return null;
        var players = starters.Select(id => world.FindPlayer(id)).ToList();
        if (players.Any(p => p is null || p.Club != club.Id || !p.IsAvailable(date))) return null;
        if (players.Count(p => p!.Position == Position.GK) != 1) return null;
        var bench = (career.SelectedBench ?? []).Select(id => world.FindPlayer(id))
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
            if (world.FindPlayer(id) is not { } p || p.Club != clubId) return CommandResult.Fail($"{world.PersonName(id)} is not in your squad.");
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
        Transfers.RecordFree(world, p, clubId);
        Log(world, clubId, Department.Recruitment, $"Signed {p.Name}", $"Signed {what}. First-year cost £{cost:N0}.");
    }

    /// <summary>Player command: sign a free agent personally.</summary>
    public static CommandResult SignFreeAgent(World world, PersonId playerId, long weeklyWage, int years)
    {
        var career = world.Career;
        if (career?.Club is not { } clubId) return CommandResult.Fail("You are not managing a club.");
        if (world.FindPlayer(playerId) is not { Retired: false, Club: null } p) return CommandResult.Fail("That player is not a free agent.");
        // Free agents can be signed at any time, inside or outside the transfer window.
        if (years is < 1 or > 5) return CommandResult.Fail("Contracts run for 1 to 5 years.");
        long asking = Economics.MarketWage(world, p.Ability, clubId);
        if (weeklyWage < asking) return CommandResult.Fail($"{p.Name} wants at least £{asking:N0} a week.");
        var club = world.Club(clubId);
        if (Economics.WeeklyWageBill(world, clubId) + weeklyWage > club.WageBudget)
            return CommandResult.Fail("That would take the wage bill over budget.");
        world.Sign(p, clubId, new DateOnly(world.SeasonYear + years, 6, 30), weeklyWage);
        Transfers.RecordFree(world, p, clubId);
        return CommandResult.Success($"{p.Name} signed.");
    }

    // ---------------------------------------------------------------- transfers and loans (S1c)

    /// <summary>Player command: bid for a contracted player at another club.</summary>
    public static BidResult MakeBid(World world, PersonId playerId, long fee, long weeklyWage, int years)
    {
        if (world.Career?.Club is not { } clubId) return new(BidOutcome.Refused, "You are not managing a club.");
        var result = Transfers.Bid(world, clubId, playerId, fee, weeklyWage, years);
        world.Career.DepartmentLog.Add(new DepartmentLogEntry(world.Date, Department.Recruitment, "You", $"Bid £{fee:N0} for {world.PersonName(playerId)}", result.Reason));
        return result;
    }

    /// <summary>Player command: put a player on, or take him off, the transfer list.</summary>
    public static CommandResult SetListed(World world, PersonId playerId, bool listed)
    {
        if (world.Career?.Club is not { } clubId) return CommandResult.Fail("You are not managing a club.");
        if (world.FindPlayer(playerId) is not { } p || world.ContractClub(p) != clubId) return CommandResult.Fail("Not one of your players.");
        p.Listed = listed;
        return CommandResult.Success(listed ? $"{p.Name} is transfer-listed." : $"{p.Name} is no longer listed.");
    }

    /// <summary>Player command: ask to borrow a player until the end of the season.</summary>
    public static CommandResult LoanIn(World world, PersonId playerId, double wageShare)
        => world.Career?.Club is { } clubId ? Transfers.RequestLoan(world, clubId, playerId, wageShare) : CommandResult.Fail("You are not managing a club.");

    /// <summary>Player command: loan one of your players to a club that has room for him.</summary>
    public static CommandResult LoanOut(World world, PersonId playerId, ClubId to, double wageShare)
    {
        if (world.Career?.Club is not { } clubId) return CommandResult.Fail("You are not managing a club.");
        if (world.FindPlayer(playerId) is not { } p || world.ContractClub(p) != clubId) return CommandResult.Fail("Not one of your players.");
        if (world.Squad(to).Count >= SquadLifecycle.MaxSquad - 4) return CommandResult.Fail($"{world.Club(to).Name} have no room in their squad.");
        return Transfers.StartLoan(world, p, to, wageShare);
    }

    /// <summary>The recruitment delegate wants to bid for a player for the player's club.</summary>
    public static void ProposeBid(World world, ClubId clubId, Player p, long fee, long weeklyWage, int years)
    {
        var career = world.Career!;
        var del = career[Department.Recruitment];
        if (del.Mode == DelegationMode.Manual) return;
        if (career.PendingDecisions.Any(i => i.Decision == DecisionKind.MakeBid)) return;
        if (career.Inbox.Any(i => i.Decision == DecisionKind.MakeBid && i.Subject == p.Id.Value && world.Date.DayNumber - i.Date.DayNumber < 30)) return;
        if (career.DepartmentLog.Any(e => e.Department == Department.Recruitment && e.Action.EndsWith(p.Name, StringComparison.Ordinal) && world.Date.DayNumber - e.Date.DayNumber < 30)) return;
        string what = $"£{fee:N0} for {p.FullName} ({p.Position}, age {p.Age(world.Date)}, {world.Club(world.ContractClub(p)!.Value).Name}), offering £{weeklyWage:N0} a week for {years} years";
        if (del.Mode == DelegationMode.AskMe || fee > del.ApprovalLimit)
        {
            string why = del.Mode == DelegationMode.AskMe ? "The chief scout asks for your approval."
                : $"The fee is above your approval limit of £{del.ApprovalLimit:N0}.";
            var item = Inbox.Add(world, InboxCategory.Recruitment, $"Bid for {p.Name}?", $"Proposal: bid {what}. {why}", decision: DecisionKind.MakeBid, subject: p.Id.Value);
            item.Amount = fee; item.Wage = weeklyWage; item.Years = years; item.Expires = world.Date.AddDays(DecisionDays);
            career.DepartmentLog.Add(new DepartmentLogEntry(world.Date, Department.Recruitment, DelegateName(world, clubId, Department.Recruitment), $"Asked to bid for {p.Name}", why));
            return;
        }
        var result = Transfers.Bid(world, clubId, p.Id, fee, weeklyWage, years);
        Log(world, clubId, Department.Recruitment, result.Ok ? $"Signed {p.Name}" : $"Bid rejected for {p.Name}", $"Bid {what}. {result.Reason}");
    }

    /// <summary>Another club bids for one of the player's players: the recruitment delegate answers or asks.</summary>
    public static BidResult IncomingBid(World world, ClubId buyerId, Player p, long fee, long weeklyWage, int years)
    {
        var career = world.Career!;
        var clubId = career.Club!.Value;
        var buyer = world.Club(buyerId);
        long asking = Valuation.AskingPrice(world, p);
        var del = career[Department.Recruitment];
        if (del.Mode is DelegationMode.Manual or DelegationMode.AskMe)
        {
            if (career.PendingDecisions.Any(i => i.Decision == DecisionKind.SellPlayer && i.Subject == p.Id.Value))
                return new(BidOutcome.Rejected, $"{world.Club(clubId).Name} are already considering a bid for {p.Name}.");
            var item = Inbox.Add(world, InboxCategory.Recruitment, $"£{fee:N0} bid for {p.Name}",
                $"{buyer.Name} offer £{fee:N0} for {p.FullName}. We value him at £{Valuation.Value(world, p):N0}. Accept to sell.",
                decision: DecisionKind.SellPlayer, subject: p.Id.Value);
            item.Amount = fee; item.Wage = weeklyWage; item.Years = years; item.Other = buyerId.Value; item.Expires = world.Date.AddDays(DecisionDays);
            return new(BidOutcome.Pending, $"{world.Club(clubId).Name} will reply within {DecisionDays} days.");
        }
        bool key = Valuation.IsKey(world, p);
        if (key || fee < asking)
        {
            string why = key ? $"{p.Name} is one of our three best players." : $"£{fee:N0} is below our asking price of £{asking:N0}.";
            Log(world, clubId, Department.Recruitment, $"Rejected a bid for {p.Name}", $"{buyer.Name} offered £{fee:N0}. {why}");
            return new(BidOutcome.Rejected, $"{world.Club(clubId).Name} reject the bid. {why}", key ? null : asking);
        }
        Transfers.Complete(world, p, buyerId, fee, weeklyWage, years);
        Log(world, clubId, Department.Recruitment, $"Sold {p.Name}", $"Accepted £{fee:N0} from {buyer.Name} (asking price £{asking:N0}).");
        return new(BidOutcome.Accepted, $"{p.Name} joins {buyer.Name} for £{fee:N0}.");
    }

    /// <summary>Another club asks to borrow one of the player's players.</summary>
    public static CommandResult IncomingLoanRequest(World world, ClubId borrower, Player p, double wageShare)
    {
        var career = world.Career!;
        var clubId = career.Club!.Value;
        var del = career[Department.Recruitment];
        if (del.Mode is DelegationMode.Manual or DelegationMode.AskMe)
        {
            if (career.PendingDecisions.Any(i => i.Decision == DecisionKind.LoanOut && i.Subject == p.Id.Value)) return CommandResult.Fail("Already being considered.");
            var item = Inbox.Add(world, InboxCategory.Recruitment, $"Loan request for {p.Name}",
                $"{world.Club(borrower).Name} ask to borrow {p.FullName} until the end of the season, paying {wageShare:0%} of his wages.",
                decision: DecisionKind.LoanOut, subject: p.Id.Value);
            item.Other = borrower.Value; item.Share = wageShare; item.Expires = world.Date.AddDays(DecisionDays);
            return CommandResult.Success("The request has been passed to the manager.");
        }
        if (!Transfers.WillLoanOut(world, p) || wageShare < 0.5)
        {
            Log(world, clubId, Department.Recruitment, $"Refused a loan of {p.Name}", $"{world.Club(borrower).Name} asked; he is needed here or the wage share ({wageShare:0%}) is too low.");
            return CommandResult.Fail($"{world.Club(clubId).Name} want to keep {p.Name}.");
        }
        var r = Transfers.StartLoan(world, p, borrower, wageShare);
        if (r.Ok) Log(world, clubId, Department.Recruitment, $"Loaned out {p.Name}", $"To {world.Club(borrower).Name}, who pay {wageShare:0%} of his wages.");
        return r;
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
        if (world.FindPlayer(playerId) is not { } p || p.Club != clubId || world.ActiveContract(p.Id) is null) return CommandResult.Fail("Not one of your players.");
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
                if (world.FindPlayer(new PersonId(item.Subject)) is not { Retired: false, Club: null } p) { item.Outcome = DecisionOutcome.Expired; return CommandResult.Fail("The player has signed elsewhere."); }
                world.Sign(p, clubId, new DateOnly(world.SeasonYear + item.Years, 6, 30), item.Wage);
                career.DepartmentLog.Add(new DepartmentLogEntry(world.Date, Department.Recruitment, "You", $"Approved signing {p.Name}", $"£{item.Wage:N0} a week."));
                result = CommandResult.Success($"{p.Name} signed.");
                break;
            case DecisionKind.RenewContract:
                if (world.FindPlayer(new PersonId(item.Subject)) is not { } r || r.Club != career.Club || world.ActiveContract(r.Id) is null) { item.Outcome = DecisionOutcome.Expired; return CommandResult.Fail("No longer possible."); }
                Renew(world, r, item.Wage, item.Years);
                result = CommandResult.Success($"{r.Name} renewed.");
                break;
            case DecisionKind.MakeBid:
                var bid = Transfers.Bid(world, career.Club ?? default, new PersonId(item.Subject), item.Amount, item.Wage, item.Years);
                career.DepartmentLog.Add(new DepartmentLogEntry(world.Date, Department.Recruitment, "You", $"Approved a bid for {world.PersonName(new PersonId(item.Subject))}", bid.Reason));
                result = new CommandResult(bid.Ok, bid.Reason);
                break;
            case DecisionKind.SellPlayer:
                if (world.FindPlayer(new PersonId(item.Subject)) is not { } sold || world.ContractClub(sold) != career.Club) { item.Outcome = DecisionOutcome.Expired; return CommandResult.Fail("He is no longer yours to sell."); }
                var buyerClub = world.Club(new ClubId(item.Other));
                if (item.Amount > buyerClub.TransferBudget || !GameSimulator.InTransferWindow(world.Date)) { item.Outcome = DecisionOutcome.Expired; return CommandResult.Fail($"{buyerClub.Name} can no longer complete the deal."); }
                Transfers.Complete(world, sold, buyerClub.Id, item.Amount, item.Wage, item.Years);
                result = CommandResult.Success($"{sold.Name} sold to {buyerClub.Name}.");
                break;
            case DecisionKind.LoanOut:
                if (world.FindPlayer(new PersonId(item.Subject)) is not { } loaned || world.ContractClub(loaned) != career.Club) { item.Outcome = DecisionOutcome.Expired; return CommandResult.Fail("He is no longer yours to loan."); }
                result = Transfers.StartLoan(world, loaned, new ClubId(item.Other), item.Share);
                if (!result.Ok) { item.Outcome = DecisionOutcome.Expired; return result; }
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
        DecisionKind.SignPlayer or DecisionKind.MakeBid or DecisionKind.SellPlayer or DecisionKind.LoanOut => Department.Recruitment,
        DecisionKind.RenewContract => Department.Contracts,
        DecisionKind.ApproveSelection or DecisionKind.PickTeam => Department.FirstTeam,
        _ => null,
    };
}
