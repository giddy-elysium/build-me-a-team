using System.Diagnostics;
using Clubhouse.Core.Careers;
using Clubhouse.Core.Competition;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Generation;
using Clubhouse.Core.Match;
using Clubhouse.Core.Random;
using Clubhouse.Core.Simulation;

// Clubhouse headless runner: simulate and benchmark without the desktop app.
var cmd = args.Length > 0 ? args[0] : "help";
ulong seed = (ulong)Arg("--seed", 42);
int seasons = (int)Arg("--seasons", 3);

switch (cmd)
{
    case "match": RunMatch(); break;
    case "simulate": RunSimulate(); break;
    case "benchmark": RunBenchmark(); break;
    case "career": RunCareer(); break;
    default:
        Console.WriteLine("""
            clubhouse-headless <command> [options]
              match      --seed S              Print one full-detail match with commentary and stats
              simulate   --seed S --seasons N  Simulate N seasons; print honours, movements and world hash
              benchmark  --seed S --seasons N  Time match/day/week/season, memory, and plausibility checks
              career     --seed S --seasons N [--club C] [--verbose]
                                               Play a career with every department delegated: board feedback, sackings,
                                               job applications and offers. C is a club index (default: first club in tier 2)
            """);
        break;
}

void RunCareer()
{
    var world = WorldGenerator.Generate(seed);
    var sim = new GameSimulator(world);
    var start = world.Club(args.Contains("--club") ? new ClubId((int)Arg("--club", 0)) : world.Competitions[1].Clubs[0]);
    bool verbose = args.Contains("--verbose");
    var career = CareerCommands.Start(world, start.Id);
    var me = world.Manager(career.Manager);
    Console.WriteLine($"{me.Name} takes over {start.Name} ({world.Competition(start.Competition).Name}), reputation {me.Reputation:N0}.");
    Console.WriteLine("Every department is delegated (Automatic). Decisions are approved, offers accepted, and every vacancy applied for while out of work.");
    Console.WriteLine();

    var end = new DateOnly(world.SeasonYear + seasons, 7, 1);
    while (world.Date < end)
    {
        var stop = CareerCommands.Continue(sim, end.DayNumber - world.Date.DayNumber);
        foreach (var item in stop.StoppedOn)
        {
            bool headline = item.Category is InboxCategory.Welcome or InboxCategory.Jobs
                            || item.Title.StartsWith("Dismissed", StringComparison.Ordinal) || item.Title.StartsWith("Ultimatum", StringComparison.Ordinal)
                            || item.Title.StartsWith("The board is concerned", StringComparison.Ordinal) || item.Title.StartsWith("End-of-season", StringComparison.Ordinal);
            if (!headline && !verbose) continue;
            Console.WriteLine($"{item.Date:yyyy-MM-dd}  {item.Title}");
            if (verbose || item.Title.StartsWith("Dismissed", StringComparison.Ordinal) || item.Title.StartsWith("End-of-season", StringComparison.Ordinal))
                foreach (var line in item.Body.Split('\n')) Console.WriteLine($"            {line}");
        }
        foreach (var d in career.PendingDecisions.ToList()) Delegates.Resolve(world, d.Id, approve: true);
        if (career.Club is null)
            foreach (var v in ManagerMarket.Vacancies(world))
                if (!career.Applications.Contains(v.Club.Value) && me.Reputation >= v.RequiredReputation) CareerCommands.Apply(world, v.Club);
    }

    Console.WriteLine();
    Console.WriteLine($"Career of {me.Name} (reputation {me.Reputation:N0}):");
    Console.WriteLine($"{"Club",-26}{"From",-12}{"To",-12}{"P",4}{"W",4}{"D",4}{"L",4}{"PPG",6}{"vs exp",8}  Ended");
    foreach (var s in world.Stints.Where(s => s.Manager == me.Id))
        Console.WriteLine($"{world.Club(s.Club).Name,-26}{s.Start,-12:yyyy-MM-dd}{(s.End is { } e ? e.ToString("yyyy-MM-dd") : "-"),-12}{s.Played,4}{s.Won,4}{s.Drawn,4}{s.Lost,4}{s.Ppg,6:0.00}{s.PpgVsExpected,8:+0.00;-0.00}  {(s.EndReason == StintEnd.Current ? "in charge" : s.EndDetail ?? s.EndReason.ToString())}");
    int aiSackings = world.Stints.Count(s => s.EndReason == StintEnd.Dismissed && s.Manager != me.Id);
    Console.WriteLine();
    Console.WriteLine($"Across the world: {aiSackings} other managers dismissed in {seasons} seasons.");
    Console.WriteLine($"World hash: {world.ComputeHash():X16}");
}

long Arg(string name, long fallback)
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length && long.TryParse(args[i + 1], out var v) ? v : fallback;
}

void RunMatch()
{
    var world = WorldGenerator.Generate(seed);
    var rng = Rng.For(seed, "cli-match");
    var home = world.Clubs[rng.Next(0, 20)];
    var away = world.Clubs[rng.Next(0, 20)];
    if (away.Id == home.Id) away = world.Clubs[(home.Id.Value + 1) % 20];
    var engine = new MatchEngine(Selection.Pick(world, home, world.Date), Selection.Pick(world, away, world.Date), Rng.For(seed, "match", 0));
    var result = engine.SimulateInstant();

    Console.WriteLine($"{home.Name} ({home.Tactic.Formation}, {home.Tactic.Pressing} press) v {away.Name} ({away.Tactic.Formation}, {away.Tactic.Pressing} press)\n");
    foreach (var line in Commentary.Render(result, world.PersonName, c => world.Club(c).ShortName)) Console.WriteLine(line);
    var (h, a) = MatchStats.From(result.Events);
    Console.WriteLine($"""

        {"",-16}{home.ShortName,10}{away.ShortName,12}
        {"Goals",-16}{h.Goals,10}{a.Goals,12}
        {"Shots",-16}{h.Shots,10}{a.Shots,12}
        {"On target",-16}{h.OnTarget,10}{a.OnTarget,12}
        {"xG",-16}{h.Xg,10:0.00}{a.Xg,12:0.00}
        {"Possession %",-16}{h.Possession,10}{a.Possession,12}
        {"Fouls",-16}{h.Fouls,10}{a.Fouls,12}
        {"Yellow cards",-16}{h.Yellows,10}{a.Yellows,12}
        {"Red cards",-16}{h.Reds,10}{a.Reds,12}
        {"Injuries",-16}{h.Injuries,10}{a.Injuries,12}
        {"Substitutions",-16}{h.Subs,10}{a.Subs,12}
        """);
}

void RunSimulate()
{
    var world = WorldGenerator.Generate(seed);
    var sim = new GameSimulator(world);
    sim.SeasonRolledOver += s => PrintSeason(world, s);
    for (int i = 0; i < seasons; i++) sim.AdvanceSeason();
    var problems = Plausibility.Structural(world);
    Console.WriteLine($"\nWorld date {world.Date:yyyy-MM-dd}, season {world.SeasonYear}/{(world.SeasonYear + 1) % 100:00}");
    Console.WriteLine($"Structural checks: {(problems.Count == 0 ? "OK" : string.Join("; ", problems))}");
    var moves = world.Transfers.Where(t => t.Kind == TransferKind.Permanent).ToList();
    Console.WriteLine($"\nTransfers: {moves.Count} between clubs (£{moves.Sum(t => t.Fee) / 1e6:0.0}m), {world.Transfers.Count(t => t.Kind == TransferKind.Loan)} loans, " +
                      $"{world.Projects.Count(p => p.Status == ProjectStatus.Complete)} stand expansions. Biggest fees:");
    foreach (var t in moves.OrderByDescending(t => t.Fee).ThenBy(t => t.Id).Take(5))
        Console.WriteLine($"  {t.Date:yyyy-MM-dd}  {world.Player(t.Player).FullName,-24} {world.Club(t.From!.Value).Name,-18} -> {world.Club(t.To).Name,-18} £{t.Fee:N0}");
    Console.WriteLine($"World hash: {world.ComputeHash():X16}");
}

void PrintSeason(World world, SeasonRollover.Summary s)
{
    Console.WriteLine($"\n=== Season {s.SeasonYear}/{(s.SeasonYear + 1) % 100:00} ===");
    foreach (var rec in world.SeasonRecords.Where(r => r.SeasonYear == s.SeasonYear))
    {
        var comp = world.Competition(rec.Competition);
        var top = rec.Table[0]; var last = rec.Table[^1];
        string scorer = rec.TopScorer is { } ts ? $"{world.PersonName(ts)} ({rec.TopScorerGoals})" : "-";
        Console.WriteLine($"{comp.Name,-24} Champions: {world.Club(top.Club).Name} {top.Points} pts | bottom: {world.Club(last.Club).Name} {last.Points} pts | top scorer {scorer}");
    }
    foreach (var h in s.Honours.Where(h => h.Kind != HonourKind.Champion))
        Console.WriteLine($"  {h.Kind,-9} {world.Club(h.Club).Name} (from {world.Competition(h.Competition).Name})");
}

void RunBenchmark()
{
    if (!args.Contains("--seasons")) seasons = 20;
    var proc = Process.GetCurrentProcess();
    var total = Stopwatch.StartNew();

    var sw = Stopwatch.StartNew();
    var world = WorldGenerator.Generate(seed);
    double genMs = sw.Elapsed.TotalMilliseconds;
    int initialPopulation = world.ActivePlayers.Count();
    Console.WriteLine($"World: {world.Clubs.Count} clubs, {initialPopulation} players, {world.Managers.Count(m => m is not null)} managers (generated in {genMs:0} ms)");

    // Isolated match benchmark (serial, single thread).
    var rng = Rng.For(seed, "bench");
    const int matchCount = 2000;
    var sheets = world.Clubs.Select(c => Selection.Pick(world, c, world.Date)).ToArray();
    sw.Restart();
    int goals = 0;
    for (int i = 0; i < matchCount; i++)
    {
        int a = rng.Next(0, sheets.Length), b = (a + 1 + rng.Next(0, sheets.Length - 1)) % sheets.Length;
        var r = new MatchEngine(sheets[a], sheets[b], Rng.For(seed, "bench-match", i)).SimulateInstant();
        goals += r.HomeGoals + r.AwayGoals;
    }
    double msPerMatch = sw.Elapsed.TotalMilliseconds / matchCount;
    Console.WriteLine($"Match engine: {msPerMatch:0.000} ms/match (serial), {goals / (double)matchCount:0.00} goals/match over {matchCount}");

    var sim = new GameSimulator(world);
    var dayTimes = new List<double>(); var matchDayTimes = new List<double>(); var weekTimes = new List<double>();
    var seasonTimes = new List<double>(); var snapshots = new List<Plausibility.Snapshot>();
    var scores = new List<(int, int)>();
    sim.MatchPlayed += f => scores.Add((f.HomeGoals, f.AwayGoals));
    sim.SeasonRolledOver += s => Console.WriteLine($"  rollover {s.SeasonYear}: " + string.Join(", ",
        s.Honours.Where(h => h.Kind == HonourKind.Champion).Select(h => $"{world.Competition(h.Competition).Name}: {world.Club(h.Club).ShortName}")));

    long peakManaged = 0;
    for (int s = 0; s < seasons; s++)
    {
        var seasonSw = Stopwatch.StartNew();
        var end = new DateOnly(world.SeasonYear + 1, 7, 1);
        var weekSw = Stopwatch.StartNew(); int dayInWeek = 0;
        while (world.Date < end)
        {
            bool matchDay = world.Fixtures.Any(f => f.Date == world.Date.AddDays(1));
            var daySw = Stopwatch.StartNew();
            sim.AdvanceDay();
            (matchDay ? matchDayTimes : dayTimes).Add(daySw.Elapsed.TotalMilliseconds);
            if (++dayInWeek == 7) { weekTimes.Add(weekSw.Elapsed.TotalMilliseconds); weekSw.Restart(); dayInWeek = 0; }
            if (world.Date is { Month: 9, Day: 1 })
            {
                var snap = Plausibility.Take(world, initialPopulation, scores.Count > 0 ? scores : null);
                snapshots.Add(snap);
                scores.Clear();
            }
        }
        seasonTimes.Add(seasonSw.Elapsed.TotalMilliseconds);
        peakManaged = Math.Max(peakManaged, GC.GetTotalMemory(false));
    }

    proc.Refresh();
    Console.WriteLine($"\nSeasons simulated: {seasons} in {total.Elapsed.TotalSeconds:0.0} s");
    Console.WriteLine($"Non-match day:   avg {dayTimes.Average():0.00} ms, p95 {P95(dayTimes):0.00} ms, max {dayTimes.Max():0.00} ms");
    Console.WriteLine($"Match day:       avg {matchDayTimes.Average():0.00} ms, p95 {P95(matchDayTimes):0.00} ms, max {matchDayTimes.Max():0.00} ms");
    Console.WriteLine($"Week:            avg {weekTimes.Average():0.0} ms, p95 {P95(weekTimes):0.0} ms, max {weekTimes.Max():0.0} ms");
    Console.WriteLine($"Season:          avg {seasonTimes.Average() / 1000:0.00} s, max {seasonTimes.Max() / 1000:0.00} s");
    Console.WriteLine($"Memory:          peak working set {proc.PeakWorkingSet64 / 1048576.0:0} MB, managed heap {peakManaged / 1048576.0:0} MB");
    Console.WriteLine($"State size:      {world.Players.Count} person slots, {world.Contracts.Count} contracts, {world.Finance.Count} finance txns, {world.Ledger.Count} ledger keys");

    Console.WriteLine("\nSeason  Players  Free  Squad(min-max)  XI T1/T3   InDebt  MinBalance       Goals/g  Sacked  MgrPool  StaffVac  Moves  Fees(£m)  Loans  Stands  Problems");
    foreach (var s in snapshots)
        Console.WriteLine($"{s.SeasonYear,-7} {s.ActivePlayers,7} {s.FreeAgents,5}  {s.MinSquad,5}-{s.MaxSquad,-8}  {s.AvgAbilityTier1,4:0.0}/{s.AvgAbilityTier3,-4:0.0}  {s.ClubsInDebt,6}  {s.MinBalance,15:N0}  {s.GoalsPerGame,7:0.00}  {s.DismissalsLastYear,6}  {s.UnemployedManagers,7}  {s.StaffVacancies,8}  {s.TransfersLastYear,5}  {s.FeesLastYear / 1e6,8:0.0}  {s.LoansLastYear,5}  {s.ExpansionsLastYear,6}  {(s.Problems.Count == 0 ? "-" : string.Join("; ", s.Problems))}");
    var dismissed = world.Stints.Where(x => x.EndReason == StintEnd.Dismissed).ToList();
    Console.WriteLine($"\nManagers: {dismissed.Count} dismissals in {seasons} seasons; permanent manager in place {1 - world.ManagerlessClubDays / (double)world.ClubDays:0.0%} of club-days");
    foreach (var g in dismissed.GroupBy(x => x.EndDetail).OrderByDescending(g => g.Count()))
        Console.WriteLine($"  {g.Count(),4}  {g.Key}");

    int failing = snapshots.Count(s => s.Problems.Count > 0);
    Console.WriteLine($"\nPlausibility: {(failing == 0 ? "PASS" : $"FAIL ({failing} season(s) with problems)")}");
    Console.WriteLine($"World hash: {world.ComputeHash():X16}");
    Environment.ExitCode = failing == 0 ? 0 : 1;
}

static double P95(List<double> xs) { var s = xs.OrderBy(x => x).ToList(); return s[(int)(s.Count * 0.95)]; }
