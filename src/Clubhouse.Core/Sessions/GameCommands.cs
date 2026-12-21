using System.Text.Json;
using System.Text.Json.Serialization;
using Clubhouse.Core.Careers;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Match;
using Clubhouse.Core.Simulation;

namespace Clubhouse.Core.Sessions;

/// <summary>
/// A player command. Every change the player makes to the world is one of these, run through
/// <see cref="GameSession.Execute"/>, which records it in the command journal. Replaying the journal's commands
/// in order on the save they started from gives the same world, day by day.
/// </summary>
/// <remarks>
/// The JSON names are part of the journal format: never rename one. Add new commands with new names.
/// </remarks>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "cmd")]
[JsonDerivedType(typeof(StartCareer), "start-career")]
[JsonDerivedType(typeof(ContinueCommand), "continue")]
[JsonDerivedType(typeof(AdvanceDays), "advance")]
[JsonDerivedType(typeof(ApplyForJob), "apply")]
[JsonDerivedType(typeof(ResolveDecision), "resolve")]
[JsonDerivedType(typeof(SetDelegation), "set-delegation")]
[JsonDerivedType(typeof(SetSelection), "set-selection")]
[JsonDerivedType(typeof(SetTactic), "set-tactic")]
[JsonDerivedType(typeof(SignFreeAgent), "sign-free-agent")]
[JsonDerivedType(typeof(MakeBid), "bid")]
[JsonDerivedType(typeof(SetListed), "set-listed")]
[JsonDerivedType(typeof(LoanIn), "loan-in")]
[JsonDerivedType(typeof(LoanOut), "loan-out")]
[JsonDerivedType(typeof(HireStaff), "hire")]
[JsonDerivedType(typeof(DismissStaff), "dismiss")]
[JsonDerivedType(typeof(ExpandStand), "expand-stand")]
[JsonDerivedType(typeof(BuildStand), "build-stand")]
[JsonDerivedType(typeof(UpgradeFacility), "upgrade-facility")]
[JsonDerivedType(typeof(RepairFacility), "repair-facility")]
[JsonDerivedType(typeof(RefurbishFacility), "refurbish-facility")]
[JsonDerivedType(typeof(SetMaintenance), "set-maintenance")]
[JsonDerivedType(typeof(BuyLand), "buy-land")]
[JsonDerivedType(typeof(BuildOnEstate), "build-on-estate")]
[JsonDerivedType(typeof(BuildTrainingGround), "build-training-ground")]
[JsonDerivedType(typeof(Demolish), "demolish")]
[JsonDerivedType(typeof(UpgradeOnEstate), "upgrade-on-estate")]
[JsonDerivedType(typeof(CancelProject), "cancel-project")]
[JsonDerivedType(typeof(SubmitProposal), "submit-proposal")]
[JsonDerivedType(typeof(WithdrawProposal), "withdraw-proposal")]
[JsonDerivedType(typeof(ReplanProposal), "replan-proposal")]
[JsonDerivedType(typeof(MarkRead), "mark-read")]
[JsonDerivedType(typeof(RenewContract), "renew")]
[JsonDerivedType(typeof(PlayMatch), "play-match")]
public abstract record GameCommand
{
    internal abstract CommandResult Run(GameSession session);

    /// <summary>Commands that move the calendar (and so may trigger an autosave afterwards).</summary>
    internal virtual bool AdvancesTime => false;

    private protected static CommandResult NoClub() => CommandResult.Fail("You are not managing a club.");
}

/// <summary>Start the player's career, at a club or unemployed.</summary>
public sealed record StartCareer(int? Club, string FirstName = "Alex", string LastName = "Morgan", int? Reputation = null) : GameCommand
{
    internal override CommandResult Run(GameSession s)
    {
        if (s.World.Career is not null) return CommandResult.Fail("This world already has a player career.");
        CareerCommands.Start(s.World, Club is { } c ? new ClubId(c) : null, FirstName, LastName, Reputation);
        return CommandResult.Success(Club is { } id ? $"You are the manager of {s.World.Club(new ClubId(id)).Name}." : "Your career starts out of work.");
    }
}

/// <summary>
/// Continue: advance until something needs the player, or for at most <paramref name="MaxDays"/> days. With
/// <paramref name="StopForMatches"/> (the desktop app), it also stops at kick-off of the player's matches; then
/// <see cref="PlayMatch"/> plays the day on. With <paramref name="Until"/> (the calendar), it goes no further than that
/// date, and stops early on the last day of a decision still waiting for an answer.
/// </summary>
public sealed record ContinueCommand(
    int MaxDays = 400,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool StopForMatches = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? Until = null) : GameCommand
{
    internal override bool AdvancesTime => true;

    internal override CommandResult Run(GameSession s)
    {
        if (s.World.Career is null) return CommandResult.Fail("No player career.");
        if (Until is { } u && u <= s.World.Date) return CommandResult.Fail($"{u:d MMMM yyyy} is not in the future.");
        var r = CareerCommands.Continue(s.Simulator, MaxDays, StopForMatches, Until);
        s.LastContinue = r;
        return CommandResult.Success($"{r.DaysAdvanced} days. {r.Reason}");
    }
}

/// <summary>
/// Play the day's matches after Continue stopped at kick-off, the player's with the changes they made while
/// watching it (<paramref name="Orders"/>, each at the engine step it took effect), then finish the day.
/// </summary>
public sealed record PlayMatch(IReadOnlyList<MatchOrder>? Orders = null) : GameCommand
{
    internal override bool AdvancesTime => true;

    internal override CommandResult Run(GameSession s)
    {
        if (!s.World.MatchesPending) return CommandResult.Fail("There is no match waiting to be played today.");
        var fixture = GameSimulator.PlayerFixtureToday(s.World);
        s.Simulator.FinishDay(Orders);
        if (fixture is null) return CommandResult.Success("The day's matches were played.");
        var w = s.World;
        return CommandResult.Success($"Full-time: {w.Club(fixture.Home).Name} {fixture.HomeGoals}-{fixture.AwayGoals} {w.Club(fixture.Away).Name}.");
    }
}

/// <summary>Advance a fixed number of days without stopping (headless runs and tests).</summary>
public sealed record AdvanceDays(int Days) : GameCommand
{
    internal override bool AdvancesTime => true;

    internal override CommandResult Run(GameSession s)
    {
        s.Simulator.AdvanceDays(Days);
        return CommandResult.Success($"Advanced {Days} days to {s.World.Date:yyyy-MM-dd}.");
    }
}

public sealed record ApplyForJob(int Club) : GameCommand
{
    internal override CommandResult Run(GameSession s) => CareerCommands.Apply(s.World, new ClubId(Club));
}

public sealed record ResolveDecision(int InboxId, bool Approve) : GameCommand
{
    internal override CommandResult Run(GameSession s) => Delegates.Resolve(s.World, InboxId, Approve);
}

public sealed record SetDelegation(Department Department, DelegationMode Mode, long? ApprovalLimit = null) : GameCommand
{
    internal override CommandResult Run(GameSession s) => Delegates.SetDelegation(s.World, Department, Mode, ApprovalLimit);
}

public sealed record SetSelection(IReadOnlyList<int> Starters, IReadOnlyList<int>? Bench = null) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => Delegates.SetSelection(s.World, [.. Starters.Select(i => new PersonId(i))], Bench?.Select(i => new PersonId(i)).ToList());
}

public sealed record SetTactic(Formation Formation, Pressing Pressing, Tempo Tempo, DefensiveLine Line) : GameCommand
{
    internal override CommandResult Run(GameSession s)
    {
        if (s.World.Career?.Club is not { } club) return NoClub();
        s.World.Club(club).Tactic = new Tactic(Formation, Pressing, Tempo, Line);
        return CommandResult.Success($"Tactic set: {Formation}, {Pressing} press, {Tempo} tempo, {Line} line.");
    }
}

public sealed record SignFreeAgent(int Player, long WeeklyWage, int Years) : GameCommand
{
    internal override CommandResult Run(GameSession s) => Delegates.SignFreeAgent(s.World, new PersonId(Player), WeeklyWage, Years);
}

public sealed record MakeBid(int Player, long Fee, long WeeklyWage, int Years) : GameCommand
{
    internal override CommandResult Run(GameSession s)
    {
        var r = Delegates.MakeBid(s.World, new PersonId(Player), Fee, WeeklyWage, Years);
        return new CommandResult(r.Ok, r.Reason);
    }
}

public sealed record SetListed(int Player, bool Listed) : GameCommand
{
    internal override CommandResult Run(GameSession s) => Delegates.SetListed(s.World, new PersonId(Player), Listed);
}

public sealed record LoanIn(int Player, double WageShare) : GameCommand
{
    internal override CommandResult Run(GameSession s) => Delegates.LoanIn(s.World, new PersonId(Player), WageShare);
}

public sealed record LoanOut(int Player, int To, double WageShare) : GameCommand
{
    internal override CommandResult Run(GameSession s) => Delegates.LoanOut(s.World, new PersonId(Player), new ClubId(To), WageShare);
}

/// <summary>Renew one of your players' contracts personally: a new wage, running <paramref name="Years"/> seasons past this one.</summary>
public sealed record RenewContract(int Player, long WeeklyWage, int Years) : GameCommand
{
    internal override CommandResult Run(GameSession s) => Delegates.RenewContract(s.World, new PersonId(Player), WeeklyWage, Years);
}

public sealed record HireStaff(int Candidate, long WeeklyWage, int Years) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? Staffing.Hire(s.World, club, new PersonId(Candidate), WeeklyWage, Years) : NoClub();
}

public sealed record DismissStaff(int Staff) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? Staffing.Dismiss(s.World, club, new PersonId(Staff)) : NoClub();
}

// Building work: StartOn schedules it for a later day, Staged pays in stages, and Propose only puts it in the masterplan
// (see Projects). Each is left out of the journal when not used, so journals written before them read the same.

/// <summary>Add seats to a stand; <paramref name="Section"/> is the kind of seating (a catalogue key; seated when left out).</summary>
public sealed record ExpandStand(StandSide Side, int Seats, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Section = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? StartOn = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Staged = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Propose = false) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? Stadium.Expand(s.World, club, Side, Seats, Section ?? "seated", new ProjectTerms(StartOn, Staged, Propose)) : NoClub();
}

/// <summary>Add a second tier or a roof to a stand, or fill in an empty corner.</summary>
public sealed record BuildStand(StandSide Side, StadiumWork Work,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? StartOn = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Staged = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Propose = false) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? Stadium.Build(s.World, club, Side, Work, new ProjectTerms(StartOn, Staged, Propose)) : NoClub();
}

/// <summary>Build the next level of a facility (a catalogue key); a new campus building goes on <c>Plot</c>, or the first free one that fits.</summary>
public sealed record UpgradeFacility(string Key,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? StartOn = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Staged = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Propose = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Plot = null) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? StadiumFacilities.Upgrade(s.World, club, Key, terms: new ProjectTerms(StartOn, Staged, Propose), plot: Plot) : NoClub();
}

/// <summary>Call off one of the club's projects, scheduled or under way (its id).</summary>
public sealed record CancelProject(int Project) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? Projects.Cancel(s.World, club, Project) : NoClub();
}

/// <summary>Put a proposal from the masterplan to the board (its id): approved, it goes ahead on its planned day.</summary>
public sealed record SubmitProposal(int Project) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? Projects.Submit(s.World, club, Project) : NoClub();
}

/// <summary>Take a proposal out of the masterplan (its id).</summary>
public sealed record WithdrawProposal(int Project) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? Projects.Withdraw(s.World, club, Project) : NoClub();
}

/// <summary>Move a proposal's planned start to another day (its id).</summary>
public sealed record ReplanProposal(int Project, DateOnly StartOn) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? Projects.Replan(s.World, club, Project, StartOn) : NoClub();
}

/// <summary>Repair a worn facility to new, paid now.</summary>
public sealed record RepairFacility(string Key) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? FacilityMaintenance.Repair(s.World, club, Key) : NoClub();
}

/// <summary>Refurbish a worn facility back to new: a project that takes a while.</summary>
public sealed record RefurbishFacility(string Key) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? FacilityMaintenance.Refurbish(s.World, club, Key) : NoClub();
}

/// <summary>Offer for a plot of the estate (its id on the club's map).</summary>
public sealed record BuyLand(int Parcel, long Offer) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? Clubhouse.Core.Estate.LandDeals.Offer(s.World, club, Parcel, Offer) : NoClub();
}

/// <summary>Buy land for a training ground of the club's own, and build it.</summary>
public sealed record BuildTrainingGround(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? StartOn = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Staged = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Propose = false) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? Clubhouse.Core.Clubs.TrainingGround.Build(s.World, club, terms: new ProjectTerms(StartOn, Staged, Propose)) : NoClub();
}

/// <summary>Put up a building on the club's land, with its top-left corner on a square, turned or not.</summary>
public sealed record BuildOnEstate(string Key, int X, int Y, bool Turned,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? StartOn = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Staged = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Propose = false) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? Clubhouse.Core.Estate.EstateBuildings.Build(s.World, club, Key, X, Y, Turned, new ProjectTerms(StartOn, Staged, Propose)) : NoClub();
}

/// <summary>Upgrade the building that covers a square of the club's land to the next in its chain.</summary>
public sealed record UpgradeOnEstate(int X, int Y,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? StartOn = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Staged = false) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? Clubhouse.Core.Estate.EstateBuildings.Upgrade(s.World, club, X, Y, new ProjectTerms(StartOn, Staged)) : NoClub();
}

/// <summary>Knock down the building that covers a square of the club's land.</summary>
public sealed record Demolish(int X, int Y) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? Clubhouse.Core.Estate.EstateBuildings.Demolish(s.World, club, X, Y) : NoClub();
}

/// <summary>Choose how well the facilities are looked after, and whether the operations team repairs them.</summary>
public sealed record SetMaintenance(MaintenanceLevel Level, bool Delegated) : GameCommand
{
    internal override CommandResult Run(GameSession s)
        => s.World.Career?.Club is { } club ? FacilityMaintenance.Set(s.World, club, Level, Delegated) : NoClub();
}

/// <summary>Mark an inbox item read (the read flag is part of the world, so it replays like any other change).</summary>
public sealed record MarkRead(int InboxId) : GameCommand
{
    internal override CommandResult Run(GameSession s)
    {
        if (s.World.Career?.FindItem(InboxId) is not { } item) return CommandResult.Fail("No such inbox item.");
        item.Read = true;
        return CommandResult.Success("Read.");
    }
}

/// <summary>One line of the command journal: the game date the command was given on, and the command.</summary>
public sealed record JournalEntry(DateOnly Date, GameCommand Command)
{
    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>One JSON line, e.g. <c>{"date":"2026-07-01","command":{"cmd":"continue","maxDays":400}}</c>.</summary>
    public string ToJson() => JsonSerializer.Serialize(new Line(Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), Command), Options);

    public static JournalEntry FromJson(string json)
    {
        var line = JsonSerializer.Deserialize<Line>(json, Options) ?? throw new FormatException("Empty journal line.");
        return new JournalEntry(DateOnly.ParseExact(line.Date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), line.Command);
    }

    sealed record Line(
        [property: JsonPropertyName("date")] string Date,
        [property: JsonPropertyName("command")] GameCommand Command);
}
