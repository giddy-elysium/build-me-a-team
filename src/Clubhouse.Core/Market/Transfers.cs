using Clubhouse.Core.Careers;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Core.Market;

public enum BidOutcome : byte { Accepted, Rejected, Refused, Pending }

/// <param name="CounterFee">When the selling club rejects a bid, the fee it would accept (if any).</param>
public sealed record BidResult(BidOutcome Outcome, string Reason, long? CounterFee = null)
{
    public bool Ok => Outcome == BidOutcome.Accepted;
}

/// <summary>Bids, completed transfers and loans. Each completed move is one atomic, ledgered operation.</summary>
public static class Transfers
{
    /// <summary>Share of each fee paid to agents and intermediaries: money that leaves football.</summary>
    public const double AgentFeeShare = 0.10;
    /// <summary>Share of a sale the board adds back to the seller's transfer budget.</summary>
    public const double SaleReinvestShare = 0.5;

    /// <summary>
    /// A bid for a contracted player. Checks run in the order a club would hit them: window, budget, wage budget,
    /// the player's terms and willingness, then the selling club. An AI seller answers at once; the player's club
    /// answers through its recruitment delegate (<see cref="BidOutcome.Pending"/> when it needs the player).
    /// </summary>
    public static BidResult Bid(World world, ClubId buyerId, PersonId playerId, long fee, long weeklyWage, int years)
    {
        if (world.FindPlayer(playerId) is not { Retired: false } p) return new(BidOutcome.Refused, "That player is not available.");
        if (p.Club is null) return new(BidOutcome.Refused, $"{p.Name} is a free agent: sign him without a fee.");
        if (world.ContractClub(p) == buyerId) return new(BidOutcome.Refused, $"{p.Name} already plays for you.");
        if (p.LoanId is not null) return new(BidOutcome.Refused, $"{p.Name} is on loan until {world.Loans[p.LoanId.Value].End:d MMM yyyy}.");
        if (!GameSimulator.InTransferWindow(world.Date))
            return new(BidOutcome.Refused, "The transfer window is closed. Free agents can still be signed.");
        if (years is < 1 or > 5) return new(BidOutcome.Refused, "Contracts run for 1 to 5 years.");
        var buyer = world.Club(buyerId);
        if (fee <= 0) return new(BidOutcome.Refused, "Offer a fee.");
        if (fee > buyer.TransferBudget)
            return new(BidOutcome.Refused, $"£{fee:N0} is more than the remaining transfer budget of £{buyer.TransferBudget:N0}.");
        long bill = Economics.WeeklyWageBill(world, buyerId);
        if (bill + weeklyWage > buyer.WageBudget)
            return new(BidOutcome.Refused, $"His wages would take the bill to £{bill + weeklyWage:N0} a week, over the £{buyer.WageBudget:N0} budget.");
        long asking = Economics.MarketWage(world, p.Ability, buyerId);
        if (weeklyWage < asking) return new(BidOutcome.Refused, $"{p.Name} wants at least £{asking:N0} a week.");
        if (!Valuation.WillingToJoin(world, p, buyerId))
            return new(BidOutcome.Refused, $"{p.Name} doesn't want to drop to the {world.Competition(buyer.Competition).Name}.");

        var sellerId = world.ContractClub(p)!.Value;
        if (world.Career?.Club == sellerId) return Delegates.IncomingBid(world, buyerId, p, fee, weeklyWage, years);
        return SellerDecides(world, buyerId, p, fee, weeklyWage, years);
    }

    /// <summary>An AI club's answer: accept at or above its asking price, unless it can't spare the player.</summary>
    private static BidResult SellerDecides(World world, ClubId buyerId, Player p, long fee, long weeklyWage, int years)
    {
        var sellerId = world.ContractClub(p)!.Value;
        var seller = world.Club(sellerId);
        long asking = Valuation.AskingPrice(world, p);
        int samePosition = world.ContractedPlayers(sellerId).Count(x => x.Position == p.Position && x.Id != p.Id);
        if (samePosition < SquadLifecycle.MinByPosition[p.Position])
            return new(BidOutcome.Rejected, $"{seller.Name} can't spare him: they would be short of {PositionName(p.Position)}.");
        if (fee < asking)
            return new(BidOutcome.Rejected, $"{seller.Name} reject £{fee:N0}. They would accept £{asking:N0}.", asking);
        Complete(world, p, buyerId, fee, weeklyWage, years);
        return new(BidOutcome.Accepted, $"{p.Name} joins {world.Club(buyerId).Name} from {seller.Name} for £{fee:N0}.");
    }

    static string PositionName(Position pos) => pos switch { Position.GK => "goalkeepers", Position.DF => "defenders", Position.MF => "midfielders", _ => "forwards" };

    /// <summary>
    /// Complete a permanent transfer atomically: fee from buyer to seller (once), agent fee, budgets, the old contract
    /// terminated and a new one signed, and the move recorded in history.
    /// </summary>
    public static void Complete(World world, Player p, ClubId buyerId, long fee, long weeklyWage, int years)
    {
        var sellerId = world.ContractClub(p)!.Value;
        int id = world.Transfers.Count;
        world.Ledger.Run($"transfer:{id}", () =>
        {
            var buyer = world.Club(buyerId);
            var seller = world.Club(sellerId);
            world.Post(buyerId, FinanceCategory.TransferFee, -fee, $"transfer:{id}");
            world.Post(sellerId, FinanceCategory.TransferFee, fee, $"transfer:{id}");
            long agent = (long)(fee * AgentFeeShare);
            if (agent > 0) world.Post(buyerId, FinanceCategory.SigningOn, -agent, $"transfer:{id}");
            buyer.TransferBudget = Math.Max(0, buyer.TransferBudget - fee);
            seller.TransferBudget += (long)(fee * SaleReinvestShare);
            p.Listed = false;
            world.Sign(p, buyerId, new DateOnly(world.SeasonYear + years, 6, 30), weeklyWage);
            world.Transfers.Add(new Transfer(id, world.Date, world.SeasonYear, p.Id, sellerId, buyerId, fee, TransferKind.Permanent));
            world.News.Add($"{world.Date:d MMM yyyy}: {p.FullName} moves from {seller.Name} to {buyer.Name} for £{fee:N0}.");
        });
        if (world.Career?.Club is { } mine && (mine == buyerId || mine == sellerId))
            Inbox.Add(world, InboxCategory.Recruitment, mine == buyerId ? $"{p.Name} signs" : $"{p.Name} sold",
                $"{p.FullName} {(mine == buyerId ? $"joins from {world.Club(sellerId).Name}" : $"leaves for {world.Club(buyerId).Name}")} for £{fee:N0}" +
                (mine == buyerId ? $" on £{weeklyWage:N0} a week." : "."));
    }

    /// <summary>Record a free-agent signing in transfer history.</summary>
    public static void RecordFree(World world, Player p, ClubId to)
        => world.Transfers.Add(new Transfer(world.Transfers.Count, world.Date, world.SeasonYear, p.Id, null, to, 0, TransferKind.Free));

    // ---------------------------------------------------------------- loans

    /// <summary>Loan a contracted player to another club until the end of the season.</summary>
    public static CommandResult StartLoan(World world, Player p, ClubId borrower, double wageShare)
    {
        if (p.Retired || world.ContractClub(p) is not { } parent) return CommandResult.Fail("That player is not under contract.");
        if (parent == borrower) return CommandResult.Fail("A club can't borrow its own player.");
        if (p.LoanId is not null) return CommandResult.Fail($"{p.Name} is already on loan.");
        if (!GameSimulator.InTransferWindow(world.Date)) return CommandResult.Fail("The transfer window is closed.");
        if (wageShare is < 0 or > 1) return CommandResult.Fail("The wage share is between 0% and 100%.");
        var contract = world.ActiveContract(p.Id)!;
        long share = (long)(contract.WeeklyWage * wageShare);
        var club = world.Club(borrower);
        if (Economics.WeeklyWageBill(world, borrower) + share > club.WageBudget) return CommandResult.Fail("The loan wages would take the borrower over its wage budget.");

        var loan = new Loan
        {
            Id = world.Loans.Count, Player = p.Id, Parent = parent, Borrower = borrower, Start = world.Date,
            End = new DateOnly(world.SeasonYear + 1, 6, 30), WageShare = wageShare,
        };
        world.Loans.Add(loan);
        p.LoanId = loan.Id; p.Club = borrower; p.Listed = false;
        world.InvalidateRosters();
        world.Transfers.Add(new Transfer(world.Transfers.Count, world.Date, world.SeasonYear, p.Id, parent, borrower, 0, TransferKind.Loan));
        foreach (var mine in new[] { parent, borrower })
            Staffing.Notify(world, mine, InboxCategory.Recruitment, mine == parent ? $"{p.Name} loaned out" : $"{p.Name} joins on loan",
                $"{p.FullName} {(mine == parent ? $"joins {club.Name}" : $"arrives from {world.Club(parent).Name}")} on loan until {loan.End:d MMM yyyy}. " +
                $"{club.Name} pay {wageShare:0%} of his £{contract.WeeklyWage:N0} weekly wage.");
        return CommandResult.Success($"{p.Name} loaned to {club.Name}.");
    }

    /// <summary>30 June: every loan ends and the players return to their parent clubs.</summary>
    public static void EndSeasonLoans(World world)
    {
        foreach (var loan in world.Loans.Where(l => l.Active).ToList())
        {
            var p = world.Player(loan.Player);
            world.EndLoan(p);
            world.Transfers.Add(new Transfer(world.Transfers.Count, world.Date, world.SeasonYear, p.Id, loan.Borrower, loan.Parent, 0, TransferKind.LoanReturn));
        }
    }

    /// <summary>Ask another club to loan a player. AI clubs agree for young or fringe players if the borrower pays at least half the wage.</summary>
    public static CommandResult RequestLoan(World world, ClubId borrower, PersonId playerId, double wageShare)
    {
        if (world.FindPlayer(playerId) is not { Retired: false } p || world.ContractClub(p) is not { } parent)
            return CommandResult.Fail("That player is not under contract.");
        if (world.Career?.Club == parent) return Delegates.IncomingLoanRequest(world, borrower, p, wageShare);
        if (!WillLoanOut(world, p)) return CommandResult.Fail($"{world.Club(parent).Name} want to keep {p.Name}.");
        if (wageShare < 0.5) return CommandResult.Fail($"{world.Club(parent).Name} want at least half of his wages paid.");
        return StartLoan(world, p, borrower, wageShare);
    }

    /// <summary>A parent club lets a player go on loan when he is young or outside its best 16.</summary>
    public static bool WillLoanOut(World world, Player p)
    {
        if (world.ContractClub(p) is not { } parent) return false;
        bool fringe = !world.ContractedPlayers(parent).OrderByDescending(x => x.Ability).ThenBy(x => x.Id.Value).Take(16).Any(x => x.Id == p.Id);
        return fringe || p.Listed || p.Age(world.Date) <= 21;
    }
}
