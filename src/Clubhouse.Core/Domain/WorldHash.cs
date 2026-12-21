using Clubhouse.Core.Competition;
using Clubhouse.Core.Match;
using Clubhouse.Core.Random;

namespace Clubhouse.Core.Domain;

/// <summary>
/// The canonical world hash. It covers every value a save holds, in a fixed order, so two worlds with the same
/// hash are the same world: a save that loses or changes anything fails verification, and a replay that diverges
/// shows up on the first day it differs. When you add state to the world, add it here and to the save.
/// </summary>
public static class WorldHash
{
    public static ulong Compute(World w)
    {
        var h = new WorldHasher();
        h.Add(w.Seed); h.Add(w.Date.DayNumber); h.Add(w.SeasonYear); h.Add(w.FixtureIdCounter);
        h.Add(w.ManagerlessClubDays); h.Add(w.ClubDays); h.Add(w.MatchesPending);
        h.Add(w.Ledger.Count);
        foreach (var k in w.Ledger.Keys) h.Add(k);

        foreach (var comp in w.Competitions)
        {
            h.Add(comp.Id.Value); h.Add(comp.Name); h.Add(comp.Tier); h.Add((int)comp.Detail); h.Add(comp.Level);
            h.Add(comp.Clubs.Count);
            foreach (var c in comp.Clubs) h.Add(c.Value);
        }
        foreach (var m in w.Movements) { h.Add(m.Upper.Value); h.Add(m.Lower.Value); h.Add(m.Relegated); h.Add(m.Promoted); }

        foreach (var c in w.Clubs) Club(h, c);
        h.Add(w.Players.Count);
        foreach (var p in w.Players) Player(h, p);
        foreach (var m in w.Managers) Manager(h, m);
        foreach (var s in w.Staff) Staff(h, s);
        foreach (var st in w.Stints)
        {
            h.Add(st.Manager.Value); h.Add(st.Club.Value); h.Add(st.Start.DayNumber); h.Add(st.Tier); h.Add(Day(st.End));
            h.Add((int)st.EndReason); h.Add(st.EndDetail); h.Add(st.Played); h.Add(st.Won); h.Add(st.Drawn); h.Add(st.Lost); h.Add(st.ExpectedPoints);
        }
        if (w.Career is { } career) Career(h, career); else h.Add(-1);

        h.Add(w.Contracts.Count);
        foreach (var c in w.Contracts)
        {
            h.Add(c.Id.Value); h.Add((int)c.Kind); h.Add(c.Person.Value); h.Add(c.Club.Value); h.Add(c.Start.DayNumber);
            h.Add(c.End.DayNumber); h.Add(c.WeeklyWage); h.Add((int)c.Status);
        }
        h.Add(w.Transfers.Count);
        foreach (var t in w.Transfers)
        {
            h.Add(t.Id); h.Add(t.Date.DayNumber); h.Add(t.SeasonYear); h.Add(t.Player.Value); h.Add(t.From?.Value ?? -1);
            h.Add(t.To.Value); h.Add(t.Fee); h.Add((int)t.Kind);
        }
        h.Add(w.Loans.Count);
        foreach (var l in w.Loans)
        {
            h.Add(l.Id); h.Add(l.Player.Value); h.Add(l.Parent.Value); h.Add(l.Borrower.Value); h.Add(l.Start.DayNumber);
            h.Add(l.End.DayNumber); h.Add(l.WageShare); h.Add(l.Active);
        }
        h.Add(w.InfraChanges.Count);
        foreach (var x in w.InfraChanges)
        {
            h.Add(x.Date.DayNumber); h.Add(x.Club.Value); h.Add((int)x.Stand); h.Add((int)x.Kind); h.Add(x.SeatsBefore); h.Add(x.SeatsAfter);
        }
        h.Add(w.PlayerRecords.Count);
        foreach (var x in w.PlayerRecords)
        {
            h.Add(x.Player.Value); h.Add(x.Club.Value); h.Add(x.Season); h.Add(x.Apps); h.Add(x.Starts); h.Add(x.Minutes); h.Add(x.Goals); h.Add(x.CleanSheets);
        }
        h.Add(w.Heritage.Count);
        foreach (var x in w.Heritage)
        {
            h.Add(x.Club.Value); h.Add(x.Year); h.Add((int)x.Kind); h.Add(x.Text); h.Add(x.BeforeSave);
        }
        h.Add(w.SeasonSnapshots.Count);
        foreach (var x in w.SeasonSnapshots)
        {
            h.Add(x.Season); h.Add(x.Club.Value); h.Add(x.Capacity); h.Add(x.AverageCrowd); h.Add(x.Reputation); h.Add(x.InfrastructureValue);
            h.Add(x.TrainingRating); h.Add(x.AcademyRating); h.Add(x.Revenue); h.Add(x.Facilities); h.Add(x.Ground);
        }
        h.Add(w.Projects.Count);
        foreach (var pr in w.Projects)
        {
            h.Add(pr.Id); h.Add(pr.Club.Value); h.Add((int)pr.Stand); h.Add((int)pr.Work); h.Add(pr.Section); h.Add(pr.Cost); h.Add(pr.AddedSeats); h.Add(pr.ClosedSeats);
            h.Add(pr.Start.DayNumber); h.Add(pr.End.DayNumber); h.Add((int)pr.Status); h.Add(pr.Facility ?? ""); h.Add(pr.FacilityLevel);
            h.Add(pr.Staged); h.Add(pr.Paid);
        }
        h.Add(w.Fixtures.Count);
        foreach (var f in w.Fixtures) Fixture(h, f);
        h.Add(w.Finance.Count);
        foreach (var t in w.Finance) { h.Add(t.Date.DayNumber); h.Add(t.Club.Value); h.Add((int)t.Category); h.Add(t.Amount); h.Add(t.OpKey); }
        h.Add(w.Honours.Count);
        foreach (var x in w.Honours) { h.Add(x.SeasonYear); h.Add(x.Competition.Value); h.Add(x.Club.Value); h.Add((int)x.Kind); }
        h.Add(w.SeasonRecords.Count);
        foreach (var r in w.SeasonRecords)
        {
            h.Add(r.SeasonYear); h.Add(r.Competition.Value); h.Add(r.TopScorer?.Value ?? -1); h.Add(r.TopScorerGoals); h.Add(r.Table.Count);
            foreach (var row in r.Table)
            {
                h.Add(row.Club.Value); h.Add(row.Position); h.Add(row.Played); h.Add(row.Won); h.Add(row.Drawn); h.Add(row.Lost);
                h.Add(row.GoalsFor); h.Add(row.GoalsAgainst); h.Add(row.Points);
            }
        }
        h.Add(w.News.Count);
        foreach (var n in w.News) h.Add(n);
        return h.Value;
    }

    static long Day(DateOnly? d) => d?.DayNumber ?? -1;

    static void Club(WorldHasher h, Club c)
    {
        h.Add(c.Id.Value); h.Add(c.Name); h.Add(c.ShortName); h.Add(c.Competition.Value); h.Add(c.Reputation); h.Add(c.Balance);
        h.Add(c.WageBudget); h.Add(c.TransferBudget); h.Add(c.Manager?.Value ?? -1); h.Add(c.KitPrimary); h.Add(c.KitSecondary);
        h.Add((int)c.Tactic.Formation); h.Add((int)c.Tactic.Pressing); h.Add((int)c.Tactic.Tempo); h.Add((int)c.Tactic.Line);
        h.Add(c.Stands.Length);
        h.Add(c.Ground.Floodlights); h.Add(c.Ground.Screens); h.Add(c.Ground.Exterior);
        h.Add(c.Facilities.Count);
        foreach (var f in c.Facilities) { h.Add(f.Key); h.Add(f.Level); h.Add(f.Condition); h.Add(Day(f.Built)); }
        h.Add((int)c.Maintenance); h.Add(c.MaintenanceDelegated);
        h.Add((int)c.Setting);
        h.Add(c.Land.Count);
        foreach (var l in c.Land) { h.Add(l.Parcel); h.Add(l.Price); h.Add(l.Bought.DayNumber); }
        h.Add(c.TrainingGround?.DayNumber ?? -1);
        h.Add(c.Campus.Count);
        foreach (var p in c.Campus) { h.Add((int)p.Site); h.Add(p.Plot); h.Add(p.Facility); }
        h.Add(c.Buildings.Count);
        foreach (var e in c.Buildings) { h.Add(e.Key); h.Add(e.X); h.Add(e.Y); h.Add(e.Turned); h.Add(e.Built.DayNumber); h.Add(e.Condition); }
        h.Add(c.LandTalks.Count);
        foreach (var l in c.LandTalks) { h.Add(l.Parcel); h.Add(l.Until.DayNumber); }
        h.Add(c.GroundIssues.Count);
        foreach (var i in c.GroundIssues) { h.Add(i.Rule); h.Add(i.Since.DayNumber); h.Add(i.Deadline.DayNumber); h.Add(i.Enforced); }
        foreach (var s in c.Stands)
        {
            h.Add((int)s.Side); h.Add(s.Condition); h.Add((int)s.Status); h.Add(s.ClosedSeats); h.Add(s.Roof);
            h.Add(s.Sections.Count);
            foreach (var x in s.Sections) { h.Add(x.Kind); h.Add(x.Tier); h.Add(x.Seats); }
        }
        foreach (var s in c.StaffByRole) h.Add(s?.Value ?? -1);
        h.Add(c.Caretaker?.Value ?? -1); h.Add(Day(c.VacantSince)); h.Add(Day(c.HireDecisionDate)); h.Add(c.CurrentStint ?? -1);
        var b = c.Board;
        h.Add(b.Ambition); h.Add(b.Patience); h.Add(b.Prudence); h.Add(b.Wealth); h.Add(b.SquadRank); h.Add(b.ExpectedPpg);
        h.Add(b.Confidence); h.Add(b.Results); h.Add(b.Finances); h.Add(b.ObjectivesScore); h.Add(b.MatchesInCharge);
        h.Add(b.UltimatumMatchesLeft ?? -1); h.Add(b.WarningSent); h.Add(b.WageBillAtAppointment); h.Add(b.WageWarningSent); h.Add(b.WageBreachMonths);
        h.Add(b.RecentPoints.Count);
        foreach (var pts in b.RecentPoints) h.Add(pts);
        h.Add(b.Objectives.Count);
        foreach (var o in b.Objectives) { h.Add((int)o.Kind); h.Add(o.Target); h.Add((int)o.Importance); h.Add(o.Text); h.Add((int)o.Status); }
    }

    static void Player(WorldHasher h, Player? p)
    {
        if (p is null) { h.Add(-1); return; }
        h.Add(p.Id.Value); h.Add(p.FirstName); h.Add(p.LastName); h.Add(p.BirthDate.DayNumber); h.Add((int)p.Position);
        h.Add(p.Finishing); h.Add(p.Passing); h.Add(p.Tackling); h.Add(p.Pace);
        h.Add(p.Stamina); h.Add(p.Positioning); h.Add(p.Goalkeeping); h.Add(p.Aggression); h.Add(p.Potential);
        h.Add(p.Fitness); h.Add(p.Morale); h.Add(Day(p.InjuredUntil)); h.Add(p.BanMatches); h.Add(p.SeasonYellows); h.Add(p.Retired);
        h.Add(p.Club?.Value ?? -1); h.Add(Day(p.FreeAgentSince)); h.Add(p.LoanId ?? -1); h.Add(p.Listed); h.Add(p.Apps); h.Add(p.Goals);
    }

    static void Manager(WorldHasher h, Manager? m)
    {
        if (m is null) { h.Add(-1); return; }
        h.Add(m.Id.Value); h.Add(m.FirstName); h.Add(m.LastName); h.Add(m.BirthDate.DayNumber); h.Add(m.Reputation);
        h.Add(m.Club?.Value ?? -1); h.Add(Day(m.UnemployedSince)); h.Add(m.Retired); h.Add(m.IsHuman);
    }

    static void Staff(WorldHasher h, Staff? s)
    {
        if (s is null) { h.Add(-1); return; }
        h.Add(s.Id.Value); h.Add(s.FirstName); h.Add(s.LastName); h.Add(s.BirthDate.DayNumber); h.Add((int)s.Role);
        h.Add(s.Coaching); h.Add(s.Tactical); h.Add(s.Judging); h.Add(s.Medical); h.Add(s.Youth);
        h.Add(s.Club?.Value ?? -1); h.Add(Day(s.UnemployedSince)); h.Add(s.Retired);
    }

    static void Career(WorldHasher h, PlayerCareer career)
    {
        h.Add(career.Manager.Value); h.Add(career.Club?.Value ?? -1); h.Add(career.NextInboxId);
        foreach (var (d, del) in career.Delegations) { h.Add((int)d); h.Add((int)del.Mode); h.Add(del.ApprovalLimit); }
        h.Add(career.Inbox.Count);
        foreach (var i in career.Inbox)
        {
            h.Add(i.Id); h.Add(i.Date.DayNumber); h.Add((int)i.Category); h.Add(i.Title); h.Add(i.Body); h.Add(i.StopsTime);
            h.Add((int)i.Decision); h.Add((int)i.Outcome); h.Add(i.Read); h.Add(i.Subject); h.Add(i.Wage); h.Add(i.Years);
            h.Add(i.Amount); h.Add(i.Other); h.Add(i.Share); h.Add(Day(i.Expires));
        }
        h.Add(career.DepartmentLog.Count);
        foreach (var e in career.DepartmentLog) { h.Add(e.Date.DayNumber); h.Add((int)e.Department); h.Add(e.Delegate); h.Add(e.Action); h.Add(e.Reason); }
        h.Add(career.Applications.Count);
        foreach (var a in career.Applications) h.Add(a);
        h.Add(career.Offers.Count);
        foreach (var o in career.Offers) { h.Add(o.Club.Value); h.Add(o.Expires.DayNumber); h.Add(o.InboxId); }
        Ids(h, career.SelectedStarters);
        Ids(h, career.SelectedBench);
    }

    static void Ids(WorldHasher h, List<PersonId>? ids)
    {
        if (ids is null) { h.Add(-1); return; }
        h.Add(ids.Count);
        foreach (var id in ids) h.Add(id.Value);
    }

    static void Fixture(WorldHasher h, Fixture f)
    {
        h.Add(f.Id.Value); h.Add(f.Competition.Value); h.Add(f.SeasonYear); h.Add(f.Round); h.Add(f.Date.DayNumber);
        h.Add(f.Home.Value); h.Add(f.Away.Value); h.Add(f.Played); h.Add(f.HomeGoals); h.Add(f.AwayGoals); h.Add(f.Attendance);
        if (f.Result is not { } r) { h.Add(-1); return; }
        h.Add(r.Home.Value); h.Add(r.Away.Value);
        Sheet(h, r.HomeSheet); Sheet(h, r.AwaySheet);
        h.Add(r.Events.Count);
        foreach (var e in r.Events)
        {
            h.Add(e.Minute); h.Add(e.Added); h.Add((int)e.Kind); h.Add(e.Side); h.Add(e.Player?.Value ?? -1); h.Add(e.Other?.Value ?? -1);
            h.Add(BitConverter.SingleToInt32Bits(e.Xg)); h.Add(e.Detail);
        }
        h.Add(r.FinalFitness.Count);
        foreach (var (id, fit) in r.FinalFitness) { h.Add(id.Value); h.Add(fit); }
    }

    static void Sheet(WorldHasher h, TeamSheet s)
    {
        h.Add(s.Club.Value);
        h.Add((int)s.Tactic.Formation); h.Add((int)s.Tactic.Pressing); h.Add((int)s.Tactic.Tempo); h.Add((int)s.Tactic.Line);
        h.Add(s.Starters.Count);
        foreach (var p in s.Starters) h.Add(p.Id.Value);
        h.Add(s.Bench.Count);
        foreach (var p in s.Bench) h.Add(p.Id.Value);
    }
}
