using Clubhouse.Core.Careers;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Market;
using Clubhouse.Core.Random;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Tests;

/// <summary>Given/When/Then acceptance criteria covered by slice S1c: transfers, loans, scouting and the stadium (IDs match the wiki).</summary>
public class MarketTests
{
    /// <summary>The player's club (tier 2) with money to spend, and a non-key midfielder at another tier-2 club.</summary>
    private static (World W, GameSimulator Sim, Club Club, Player Target) Buyer(long transferBudget = 50_000_000)
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        club.TransferBudget = transferBudget;
        club.WageBudget = Economics.WeeklyWageBill(w, club.Id) + 1_000_000;
        var seller = w.Competitions[1].Clubs[1];
        var target = w.ContractedPlayers(seller).OrderByDescending(p => p.Ability).ThenBy(p => p.Id.Value)
            .Skip(3).First(p => p.Position == Position.MF && p.Age(w.Date) < 30);
        Assert.False(Valuation.IsKey(w, target));
        return (w, sim, club, target);
    }

    private static long Wage(World w, Player p, ClubId club) => Economics.MarketWage(w, p.Ability, club);

    // ---------------------------------------------------------------- transfers

    [Fact(DisplayName = "AC-13 Permanent transfer: fee moves once, contracts swap, history records it")]
    public void AC13_permanent_transfer()
    {
        // Given a bid the selling club accepts and enough transfer budget
        var (w, _, club, target) = Buyer();
        var sellerId = w.ContractClub(target)!.Value;
        var seller = w.Club(sellerId);
        long fee = Valuation.AskingPrice(w, target), wage = Wage(w, target, club.Id);
        long buyerBefore = club.Balance, sellerBefore = seller.Balance, budgetBefore = club.TransferBudget;
        var oldContract = w.ActiveContract(target.Id)!;

        // When the transfer completes
        var result = Delegates.MakeBid(w, target.Id, fee, wage, 3);

        // Then the fee leaves the buyer and arrives at the seller exactly once
        Assert.True(result.Ok, result.Reason);
        long agent = (long)(fee * Transfers.AgentFeeShare);
        Assert.Equal(buyerBefore - fee - agent, club.Balance);
        Assert.Equal(sellerBefore + fee, seller.Balance);
        var t = Assert.Single(w.Transfers, x => x.Kind == TransferKind.Permanent);
        Assert.Single(w.Finance, f => f.Club == sellerId && f.OpKey == $"transfer:{t.Id}");
        Assert.Equal(2, w.Finance.Count(f => f.Club == club.Id && f.OpKey == $"transfer:{t.Id}")); // fee + agent
        Assert.False(w.Ledger.Run($"transfer:{t.Id}", () => throw new InvalidOperationException("replayed")));
        Assert.Equal(budgetBefore - fee, club.TransferBudget);

        // and the old contract is terminated and a new one is active
        Assert.Equal(ContractStatus.Terminated, oldContract.Status);
        var c = w.ActiveContract(target.Id)!;
        Assert.Equal(club.Id, c.Club);
        Assert.Equal(wage, c.WeeklyWage);
        Assert.Equal(new DateOnly(w.SeasonYear + 3, 6, 30), c.End);
        Assert.Equal(club.Id, target.Club);

        // and the transfer appears in history
        Assert.Equal((target.Id, (ClubId?)sellerId, club.Id, fee), (t.Player, t.From, t.To, t.Fee));
        Assert.Contains(w.News, n => n.Contains(target.FullName, StringComparison.Ordinal));
        Assert.Contains(w.Career!.Inbox, i => i.Title == $"{target.Name} signs");
    }

    [Fact(DisplayName = "AC-14 A bid larger than the remaining transfer budget is rejected with a reason")]
    public void AC14_budget_enforced()
    {
        var (w, _, club, target) = Buyer(transferBudget: 100_000);
        long balance = club.Balance;
        var result = Delegates.MakeBid(w, target.Id, 150_000, Wage(w, target, club.Id), 3);
        Assert.Equal(BidOutcome.Refused, result.Outcome);
        Assert.Contains("more than the remaining transfer budget of £100,000", result.Reason);
        Assert.Equal(balance, club.Balance);
        Assert.NotEqual(club.Id, target.Club);
        Assert.Empty(w.Transfers);
    }

    [Fact(DisplayName = "AC-15 Outside the window a bid is rejected, but free agents can still be signed")]
    public void AC15_window_enforced()
    {
        // Given the transfer window is closed
        var (w, _, club, target) = Buyer();
        w.Date = new DateOnly(2026, 10, 14);
        Assert.False(GameSimulator.InTransferWindow(w.Date));

        // When a bid for a contracted player is made, then it is rejected
        var result = Delegates.MakeBid(w, target.Id, Valuation.AskingPrice(w, target), Wage(w, target, club.Id), 3);
        Assert.Equal(BidOutcome.Refused, result.Outcome);
        Assert.Contains("window is closed", result.Reason);
        Assert.NotEqual(club.Id, target.Club);

        // and free agents can still be signed
        var free = WorldGenerator.NewPlayer(w, Rng.For(1, "test-free"), Position.FW, 1999, 10);
        free.FreeAgentSince = w.Date;
        w.InvalidateRosters();
        Assert.True(Delegates.SignFreeAgent(w, free.Id, Wage(w, free, club.Id), 2).Ok);
        Assert.Equal(club.Id, free.Club);
        Assert.Contains(w.Transfers, t => t.Player == free.Id && t.Kind == TransferKind.Free);
    }

    [Fact(DisplayName = "Bids are checked in order: player, window, terms, budgets, willingness, then the seller")]
    public void Bid_checks()
    {
        var (w, _, club, target) = Buyer();
        long fee = Valuation.AskingPrice(w, target), wage = Wage(w, target, club.Id);
        Assert.Contains("not available", Transfers.Bid(w, club.Id, new PersonId(w.Players.Count + 5), fee, wage, 3).Reason);
        var mine = w.ContractedPlayers(club.Id).First();
        Assert.Contains("already plays for you", Delegates.MakeBid(w, mine.Id, fee, wage, 3).Reason);
        Assert.Contains("1 to 5 years", Delegates.MakeBid(w, target.Id, fee, wage, 6).Reason);
        Assert.Contains("Offer a fee", Delegates.MakeBid(w, target.Id, 0, wage, 3).Reason);
        Assert.Contains("wants at least", Delegates.MakeBid(w, target.Id, fee, wage - 1, 3).Reason);
        club.WageBudget = Economics.WeeklyWageBill(w, club.Id);
        Assert.Contains("over the", Delegates.MakeBid(w, target.Id, fee, wage, 3).Reason);

        // A player clearly too good for a lower division won't drop down to it.
        var star = w.ContractedPlayers(w.Competitions[0].Clubs[0]).MaxBy(p => p.Ability)!;
        var low = w.Club(w.Competitions[^1].Clubs[0]);
        low.TransferBudget = 500_000_000; low.WageBudget = 100_000_000;
        var refused = Transfers.Bid(w, low.Id, star.Id, 400_000_000, Wage(w, star, low.Id), 3);
        Assert.Equal(BidOutcome.Refused, refused.Outcome);
        Assert.Contains("doesn't want to drop", refused.Reason);
    }

    [Fact(DisplayName = "An AI seller rejects below its asking price and names its price, and won't sell its last players in a position")]
    public void AI_seller()
    {
        var (w, _, club, target) = Buyer();
        long asking = Valuation.AskingPrice(w, target), wage = Wage(w, target, club.Id);
        var low = Delegates.MakeBid(w, target.Id, asking / 2, wage, 3);
        Assert.Equal(BidOutcome.Rejected, low.Outcome);
        Assert.Equal(asking, low.CounterFee);

        // The seller can't spare a goalkeeper when it has only the minimum.
        var sellerId = w.ContractClub(target)!.Value;
        var keepers = w.ContractedPlayers(sellerId).Where(p => p.Position == Position.GK).ToList();
        foreach (var gk in keepers.Skip(SquadLifecycle.MinByPosition[Position.GK])) { w.Release(gk, ContractStatus.Terminated); gk.Retired = true; }
        var keeper = keepers[0];
        var spare = Delegates.MakeBid(w, keeper.Id, Valuation.AskingPrice(w, keeper) * 2, Wage(w, keeper, club.Id), 3);
        Assert.Equal(BidOutcome.Rejected, spare.Outcome);
        Assert.Contains("short of goalkeepers", spare.Reason);
    }

    [Fact(DisplayName = "Valuation: young, long-contracted and key players cost more; listed and indebted sellers ask less")]
    public void Valuation_rules()
    {
        var (w, _, _, target) = Buyer();
        long value = Valuation.Value(w, target);
        Assert.Equal(0, value % 5_000);
        Assert.Equal((long)Math.Round(value * 1.15 / 5_000) * 5_000, Valuation.AskingPrice(w, target));
        target.Listed = true;
        Assert.True(Valuation.AskingPrice(w, target) < value);
        var key = w.ContractedPlayers(w.ContractClub(target)!.Value).MaxBy(p => p.Ability)!;
        Assert.True(Valuation.IsKey(w, key));
        Assert.True(Valuation.AskingPrice(w, key) >= Valuation.Value(w, key) * 3 / 2);
        long full = Valuation.AskingPrice(w, key);
        w.Club(w.ContractClub(key)!.Value).Balance = -1;
        Assert.True(Valuation.AskingPrice(w, key) < full);
        w.ActiveContract(key.Id)!.End = w.Date.AddDays(30);
        Assert.True(Valuation.Value(w, key) < Valuation.Value(w, target) * 10);
    }

    // ---------------------------------------------------------------- delegation of bids (AC-11, bid version)

    [Fact(DisplayName = "AC-11 (bid) Above the approval limit the chief scout asks before bidding, and Continue stops on it")]
    public void AC11_bid_approval_limit()
    {
        // Given transfers delegated with a £500k approval limit
        var (w, sim, club, _) = Buyer(transferBudget: 20_000_000);
        Delegates.SetDelegation(w, Department.Recruitment, DelegationMode.Automatic, 500_000);

        // When the delegate wants to bid more than the limit
        InboxItem? ask = null;
        while (ask is null && GameSimulator.InTransferWindow(w.Date))
            ask = CareerCommands.Continue(sim, 10).StoppedOn.FirstOrDefault(i => i.Decision == DecisionKind.MakeBid);

        // Then a decision is created instead of a bid, and Continue stopped on it
        Assert.NotNull(ask);
        Assert.True(ask.Amount > 500_000);
        Assert.Contains("above your approval limit of £500,000", ask.Body);
        var player = w.Player(new PersonId(ask.Subject));
        Assert.NotEqual(club.Id, player.Club);

        // and approving it makes the bid (accepted, or rejected with the seller's reason)
        var result = Delegates.Resolve(w, ask.Id, approve: true);
        Assert.False(string.IsNullOrEmpty(result.Message));
        Assert.Contains(w.Career!.DepartmentLog, e => e.Action == $"Approved a bid for {player.Name}");
        Assert.Equal(result.Ok, player.Club == club.Id);
    }

    [Fact(DisplayName = "Within the limit the chief scout bids himself and logs it; in Manual he does nothing")]
    public void Delegate_bids_within_limit()
    {
        var (w, _, club, target) = Buyer();
        long fee = Valuation.AskingPrice(w, target), wage = Wage(w, target, club.Id);
        Delegates.SetDelegation(w, Department.Recruitment, DelegationMode.Manual);
        Delegates.ProposeBid(w, club.Id, target, fee, wage, 3);
        Assert.NotEqual(club.Id, target.Club);

        Delegates.SetDelegation(w, Department.Recruitment, DelegationMode.Automatic, 100_000_000);
        Delegates.ProposeBid(w, club.Id, target, fee, wage, 3);
        Assert.Equal(club.Id, target.Club);
        Assert.Contains(w.Career!.DepartmentLog, e => e.Action == $"Signed {target.Name}");
    }

    // ---------------------------------------------------------------- bids for the player's players

    [Fact(DisplayName = "Ask me: a bid for one of your players waits for you; accepting sells him")]
    public void Incoming_bid_ask_me()
    {
        var (w, _, club, _) = Buyer();
        Delegates.SetDelegation(w, Department.Recruitment, DelegationMode.AskMe);
        var mine = w.ContractedPlayers(club.Id).OrderByDescending(p => p.Ability).Skip(5).First(p => p.Position == Position.MF);
        var buyer = w.Club(w.Competitions[0].Clubs[0]);
        buyer.TransferBudget = 100_000_000; buyer.WageBudget = 100_000_000;
        long fee = Valuation.AskingPrice(w, mine), balance = club.Balance;

        var bid = Transfers.Bid(w, buyer.Id, mine.Id, fee, Wage(w, mine, buyer.Id), 3);
        Assert.Equal(BidOutcome.Pending, bid.Outcome);
        var ask = Assert.Single(w.Career!.PendingDecisions, i => i.Decision == DecisionKind.SellPlayer);
        Assert.Equal(BidOutcome.Rejected, Transfers.Bid(w, buyer.Id, mine.Id, fee, Wage(w, mine, buyer.Id), 3).Outcome); // one at a time

        Assert.True(Delegates.Resolve(w, ask.Id, approve: true).Ok);
        Assert.Equal(buyer.Id, mine.Club);
        Assert.Equal(balance + fee, club.Balance);
        Assert.Contains(w.Career.Inbox, i => i.Title == $"{mine.Name} sold");
    }

    [Fact(DisplayName = "Automatic: the chief scout keeps key players, holds out for the asking price, and sells at it")]
    public void Incoming_bid_automatic()
    {
        var (w, _, club, _) = Buyer();
        var buyer = w.Club(w.Competitions[0].Clubs[0]);
        buyer.TransferBudget = 500_000_000; buyer.WageBudget = 100_000_000;
        var squad = w.ContractedPlayers(club.Id).OrderByDescending(p => p.Ability).ThenBy(p => p.Id.Value).ToList();
        var key = squad[0];
        var fringe = squad.Skip(5).First(p => p.Position == Position.MF);

        var keyBid = Transfers.Bid(w, buyer.Id, key.Id, Valuation.AskingPrice(w, key) * 2, Wage(w, key, buyer.Id), 3);
        Assert.Equal(BidOutcome.Rejected, keyBid.Outcome);
        Assert.Contains("three best players", keyBid.Reason);

        long asking = Valuation.AskingPrice(w, fringe);
        var low = Transfers.Bid(w, buyer.Id, fringe.Id, asking - 5_000, Wage(w, fringe, buyer.Id), 3);
        Assert.Equal(asking, low.CounterFee);
        Assert.True(Transfers.Bid(w, buyer.Id, fringe.Id, asking, Wage(w, fringe, buyer.Id), 3).Ok);
        Assert.Equal(buyer.Id, fringe.Club);
        Assert.Contains(w.Career!.DepartmentLog, e => e.Action == $"Sold {fringe.Name}");
    }

    [Fact(DisplayName = "The player can transfer-list his own players, which lowers the asking price")]
    public void Transfer_list()
    {
        var (w, _, club, target) = Buyer();
        var mine = w.ContractedPlayers(club.Id).OrderByDescending(p => p.Ability).ThenBy(p => p.Id.Value).ElementAt(5);
        long before = Valuation.AskingPrice(w, mine);
        Assert.True(Delegates.SetListed(w, mine.Id, true).Ok);
        Assert.True(Valuation.AskingPrice(w, mine) < before);
        Assert.False(Delegates.SetListed(w, target.Id, true).Ok);
    }

    // ---------------------------------------------------------------- loans

    [Fact(DisplayName = "Loans: a young player moves for the season, wages are shared, and he returns on 30 June")]
    public void Loan_round_trip()
    {
        var (w, _, club, _) = Buyer();
        var parentId = w.Competitions[0].Clubs[0];
        var young = w.ContractedPlayers(parentId).OrderBy(p => p.Age(w.Date)).ThenBy(p => p.Id.Value).First();
        Assert.True(Transfers.WillLoanOut(w, young));
        long wage = w.ActiveContract(young.Id)!.WeeklyWage;
        long billBefore = Economics.WeeklyWageBill(w, club.Id), parentBefore = Economics.WeeklyWageBill(w, parentId);
        long hashBefore = (long)w.ComputeHash();

        Assert.False(Delegates.LoanIn(w, young.Id, 0.25).Ok); // AI parents want half the wage paid
        var r = Delegates.LoanIn(w, young.Id, 0.5);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(club.Id, young.Club);
        Assert.Equal(parentId, w.ContractClub(young));
        Assert.Contains(young, w.ContractedPlayers(parentId));
        Assert.DoesNotContain(young, w.ContractedPlayers(club.Id));
        Assert.Equal(billBefore + (long)(wage * 0.5), Economics.WeeklyWageBill(w, club.Id));
        Assert.Equal(parentBefore - wage + (wage - (long)(wage * 0.5)), Economics.WeeklyWageBill(w, parentId));
        Assert.NotEqual(hashBefore, (long)w.ComputeHash());
        Assert.Contains("on loan", Delegates.MakeBid(w, young.Id, 1_000_000, 10_000, 3).Reason);
        Assert.False(Transfers.StartLoan(w, young, club.Id, 0.5).Ok);

        w.Date = new DateOnly(w.SeasonYear + 1, 6, 30);
        Transfers.EndSeasonLoans(w);
        Assert.Equal(parentId, young.Club);
        Assert.Null(young.LoanId);
        Assert.Contains(w.Transfers, t => t.Player == young.Id && t.Kind == TransferKind.LoanReturn);
    }

    [Fact(DisplayName = "Loans of the player's players go through the chief scout (Ask me), and he can loan players out")]
    public void Loans_out()
    {
        var (w, _, club, _) = Buyer();
        Delegates.SetDelegation(w, Department.Recruitment, DelegationMode.AskMe);
        var squad = w.ContractedPlayers(club.Id).OrderByDescending(p => p.Ability).ThenBy(p => p.Id.Value).ToList();
        var fringe = squad[^1];
        var borrower = w.Club(w.Competitions[^1].Clubs[0]);
        borrower.WageBudget = 100_000_000;

        var r = Transfers.RequestLoan(w, borrower.Id, fringe.Id, 0.6);
        Assert.True(r.Ok);
        var ask = Assert.Single(w.Career!.PendingDecisions, i => i.Decision == DecisionKind.LoanOut);
        Assert.True(Delegates.Resolve(w, ask.Id, approve: true).Ok);
        Assert.Equal(borrower.Id, fringe.Club);

        // Automatic: a key player is kept; the player can loan someone out personally.
        Delegates.SetDelegation(w, Department.Recruitment, DelegationMode.Automatic);
        Assert.False(Transfers.RequestLoan(w, borrower.Id, squad[0].Id, 1.0).Ok);
        var other = squad[^2];
        Assert.True(Delegates.LoanOut(w, other.Id, borrower.Id, 0.5).Ok);
        Assert.Equal(borrower.Id, other.Club);
    }

    // ---------------------------------------------------------------- scouting

    [Fact(DisplayName = "Scouting: a better chief scout judges other clubs' players more accurately; own players are known exactly")]
    public void Scouting_accuracy()
    {
        var (w, _, club, _) = Buyer();
        var other = w.Club(w.Competitions[1].Clubs[2]);
        w.StaffMember(club.StaffIn(StaffRole.ChiefScout)!.Value).Judging = 19;
        Assert.True(Staffing.Dismiss(w, other.Id, other.StaffIn(StaffRole.ChiefScout)!.Value).Ok || other.StaffIn(StaffRole.ChiefScout) is null);
        var sample = w.ActivePlayers.Where(p => p.Club is { } c && c != club.Id && c != other.Id).Take(400).ToList();
        double Error(ClubId observer) => sample.Average(p => Math.Abs(Scouting.Judge(w, observer, p).Ability - p.Ability));
        double good = Error(club.Id), poor = Error(other.Id);
        Assert.True(good < 0.8, $"good scout error {good:0.00}");
        Assert.True(poor > good * 2, $"poor {poor:0.00} vs good {good:0.00}");
        var p0 = sample[0];
        Assert.Equal(Scouting.Judge(w, other.Id, p0), Scouting.Judge(w, other.Id, p0)); // the same report each time
        var mine = w.ContractedPlayers(club.Id).First();
        Assert.Equal(mine.Ability, Scouting.Judge(w, club.Id, mine).Ability);
    }

    // ---------------------------------------------------------------- stadium

    [Fact(DisplayName = "AC-16 Starting a stand expansion pays once, closes part of the stand and cuts capacity")]
    public void AC16_start_expansion()
    {
        // Given a club with £3m and a £2m, 120-day, 2,000-seat project
        var (w, _, club) = TestWorlds.WithCareer();
        club.Balance = 3_000_000;
        var quote = Stadium.Price(w, club.Id, StandSide.North, 2_000);
        Assert.Equal((2_000_000L, 120), (quote.Cost, quote.Days));
        int capacity = club.TotalOpenCapacity;

        // When the player starts it
        var r = Stadium.Expand(w, club.Id, StandSide.North, 2_000);

        // Then £2m is paid once
        Assert.True(r.Ok, r.Message);
        Assert.Equal(1_000_000, club.Balance);
        var project = Assert.Single(w.Projects);
        Assert.Single(w.Finance, f => f.OpKey == $"project:{project.Id}" && f.Amount == -2_000_000 && f.Category == FinanceCategory.Construction);
        Assert.False(w.Ledger.Run($"project:{project.Id}", () => throw new InvalidOperationException("replayed")));

        // and the stand shows "Under construction" with part of it closed, and matchday capacity drops
        var stand = club.Stands.Single(s => s.Side == StandSide.North);
        Assert.Equal(StandStatus.UnderConstruction, stand.Status);
        Assert.True(stand.ClosedSeats > 0);
        Assert.Equal(capacity - stand.ClosedSeats, club.TotalOpenCapacity);

        // and a second project has to wait
        club.Balance = 100_000_000;
        Assert.Contains("already under way", Stadium.Expand(w, club.Id, StandSide.South, 1_000).Message);
    }

    [Fact(DisplayName = "AC-17 On completion capacity rises by 2,000 and a sold-out home gate earns more")]
    public void AC17_completion()
    {
        // Given an expansion at a club whose demand is far above its capacity
        var (w, sim, club) = TestWorlds.WithCareer();
        club.Reputation = 10_000;
        club.Balance = 3_000_000;
        var comp = w.Competition(club.Competition);
        int oldCapacity = club.TotalOpenCapacity;
        long oldBestGate = oldCapacity * comp.Economics.TicketPrice;
        int northBefore = club.Stands.Single(s => s.Side == StandSide.North).Capacity;
        Assert.True(Stadium.Expand(w, club.Id, StandSide.North, 2_000).Ok);
        var project = w.Projects.Single();

        // When it completes
        sim.AdvanceTo(project.End);
        Assert.Equal(ProjectStatus.Complete, project.Status);
        Assert.Equal(northBefore + 2_000, club.Stands.Single(s => s.Side == StandSide.North).Capacity);
        Assert.Equal(oldCapacity + 2_000, club.TotalOpenCapacity);
        Assert.Contains(w.Career!.Inbox, i => i.Title == "North Stand reopens" && i.StopsTime);

        // Then the next home match is played to a bigger crowd and earns more than any match could before
        var next = w.Fixtures.Where(f => f.Home == club.Id && !f.Played).MinBy(f => f.Date)!;
        sim.AdvanceTo(next.Date);
        Assert.True(next.Played);
        Assert.True(next.Attendance > oldCapacity, $"{next.Attendance} vs {oldCapacity}");
        long gate = w.Finance.Single(f => f.OpKey == $"gate:{next.Id}").Amount;
        Assert.True(gate > oldBestGate);
    }

    [Fact(DisplayName = "AC-18 Above the manager's authority the board approves or rejects on finances and confidence, with a reason")]
    public void AC18_board_approval()
    {
        // Given a project above the player's spending authority (£3m against £2m in tier 2)
        var (w, _, club) = TestWorlds.WithCareer();
        Assert.True(Stadium.Price(w, club.Id, StandSide.East, 3_000).Cost > Stadium.Authority(2));

        // When the club can afford it but would drain its reserve: rejected on finances
        club.Balance = 3_500_000;
        var poor = Stadium.Expand(w, club.Id, StandSide.East, 3_000);
        Assert.False(poor.Ok);
        Assert.Contains("reserve", poor.Message);
        Assert.Equal(3_500_000, club.Balance);
        Assert.Equal(ProjectStatus.Rejected, Assert.Single(w.Projects).Status);

        // When the board has lost confidence: rejected on confidence
        club.Balance = 200_000_000;
        club.Board.Confidence = 25;
        var doubt = Stadium.Expand(w, club.Id, StandSide.East, 3_000);
        Assert.False(doubt.Ok);
        Assert.Contains("confidence at 25", doubt.Message);

        // When finances and confidence are healthy: approved, with the reason
        club.Board.Confidence = 70;
        var yes = Stadium.Expand(w, club.Id, StandSide.East, 3_000);
        Assert.True(yes.Ok, yes.Message);
        Assert.Contains("The board approves", yes.Message);
        Assert.Equal(200_000_000 - 3_000_000, club.Balance);
    }

    [Fact(DisplayName = "Expansion requests are validated: stand, size, and money")]
    public void Expansion_validation()
    {
        var (w, _, club) = TestWorlds.WithCareer();
        club.Balance = 1_000;
        Assert.Contains("between 500 and 20,000", Stadium.Expand(w, club.Id, StandSide.North, 100).Message);
        Assert.Contains("the club has £1,000", Stadium.Expand(w, club.Id, StandSide.North, 1_000).Message);
        club.Stands = club.Stands.Where(s => s.Side != StandSide.West).ToArray();
        Assert.Contains("no such stand", Stadium.Expand(w, club.Id, StandSide.West, 1_000).Message);
    }

    // ---------------------------------------------------------------- the AI market over a season

    [Fact(DisplayName = "Over a season AI clubs trade, loan and build, and every move is consistent")]
    public void Market_over_a_season()
    {
        var (w, sim) = TestWorlds.AtSeasonEnd();
        sim.AdvanceTo(new DateOnly(2027, 7, 1));
        var permanent = w.Transfers.Where(t => t.Kind == TransferKind.Permanent).ToList();
        Assert.True(permanent.Count >= w.Clubs.Count / 4, $"{permanent.Count} transfers");
        Assert.All(permanent, t => Assert.True(GameSimulator.InTransferWindow(t.Date)));
        Assert.All(permanent, t => Assert.True(t.Fee > 0));
        Assert.All(w.Transfers.GroupBy(t => t.Id), g => Assert.Single(g));
        long fees = permanent.Sum(t => t.Fee);
        Assert.Equal(fees, w.Finance.Where(f => f.Category == FinanceCategory.TransferFee && f.Amount > 0).Sum(f => f.Amount));
        Assert.DoesNotContain(w.Loans, l => l.Active); // all loans ended on 30 June
        Assert.All(w.ActivePlayers, p => Assert.Null(p.LoanId));
        Assert.Empty(Plausibility.Structural(w));
    }
}
