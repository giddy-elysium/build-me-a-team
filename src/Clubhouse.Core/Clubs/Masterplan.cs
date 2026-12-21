using Clubhouse.Core.Domain;

namespace Clubhouse.Core.Clubs;

/// <summary>
/// The masterplan (G9): the club's proposals considered together with the work already planned or under way. It shows
/// when each piece would run, where pieces overlap, and how many places the ground would lose, month by month, while
/// stands are closed for the work.
/// </summary>
public static class Masterplan
{
    /// <summary>A piece of work on the timeline, with the days it would run (a proposal planned for a past day starts today).</summary>
    public sealed record Span(FacilityProject Project, DateOnly Start, DateOnly End)
    {
        public bool Proposed => Project.Status == ProjectStatus.Proposed;
        /// <summary>Work on the stands or the ground: only one piece at a time can go ahead.</summary>
        public bool Ground => Stadium.IsGroundProject(Project);
        /// <summary>Work that closes seats in a stand while it is built.</summary>
        public bool Closes => Stadium.IsStandWork(Project.Work) && Project.ClosedSeats > 0;
        public bool Runs(DateOnly day) => day >= Start && day < End;
    }

    /// <summary>
    /// Two pieces of work that run at the same time. Two pieces of ground work can't both go ahead (one at a time); in
    /// the same stand they would also close it twice over.
    /// </summary>
    public sealed record Overlap(Span A, Span B, DateOnly From, DateOnly To)
    {
        public bool SameStand => A.Closes && B.Closes && A.Project.Stand == B.Project.Stand;
        public int Days => To.DayNumber - From.DayNumber;
    }

    /// <summary>The places lost in one month while stands are closed: the worst day of the month, in all and by stand.</summary>
    public sealed record MonthLoss(DateOnly Month, int Places, IReadOnlyDictionary<StandSide, int> ByStand);

    /// <summary>The club's proposals and its work planned or under way, in the order they start.</summary>
    public static List<Span> Spans(World world, ClubId club, bool proposals = true, bool booked = true)
        => [.. world.Projects
            .Where(p => p.Club == club && ((proposals && p.Status == ProjectStatus.Proposed) || (booked && p.Booked)))
            .Select(p =>
            {
                var (start, end) = Projects.Planned(world, p);
                return new Span(p, start, end);
            })
            .OrderBy(s => s.Start).ThenBy(s => s.Project.Id)];

    /// <summary>Pairs of pieces of ground work that would run at the same time, earliest first.</summary>
    public static List<Overlap> Overlaps(IReadOnlyList<Span> spans)
    {
        var found = new List<Overlap>();
        for (int i = 0; i < spans.Count; i++)
            for (int j = i + 1; j < spans.Count; j++)
            {
                var (a, b) = (spans[i], spans[j]);
                if (!a.Ground || !b.Ground) continue;
                var from = a.Start > b.Start ? a.Start : b.Start;
                var to = a.End < b.End ? a.End : b.End;
                if (from < to) found.Add(new Overlap(a, b, from, to));
            }
        return [.. found.OrderBy(o => o.From)];
    }

    /// <summary>
    /// Month by month, from the first month any closing work starts to the month the last ends: the places closed on the
    /// month's worst day. Work in the same stand adds up, but a stand can't lose more than it holds.
    /// </summary>
    public static List<MonthLoss> CapacityLost(Club club, IReadOnlyList<Span> spans)
    {
        var closing = spans.Where(s => s.Closes).ToList();
        if (closing.Count == 0) return [];
        var first = closing.Min(s => s.Start);
        var last = closing.Max(s => s.End);
        var months = new List<MonthLoss>();
        for (var month = new DateOnly(first.Year, first.Month, 1); month < last; month = month.AddMonths(1))
        {
            var byStand = new Dictionary<StandSide, int>();
            int worst = 0;
            for (var day = month; day < month.AddMonths(1) && day < last; day = day.AddDays(1))
            {
                if (day < first) continue;
                int total = 0;
                var today = new Dictionary<StandSide, int>();
                foreach (var s in closing.Where(s => s.Runs(day)))
                    today[s.Project.Stand] = today.GetValueOrDefault(s.Project.Stand) + s.Project.ClosedSeats;
                foreach (var (side, seats) in today)
                {
                    int lost = Math.Min(seats, club.Stands.FirstOrDefault(x => x.Side == side)?.Capacity ?? seats);
                    total += lost;
                    byStand[side] = Math.Max(byStand.GetValueOrDefault(side), lost);
                }
                worst = Math.Max(worst, total);
            }
            months.Add(new MonthLoss(month, worst, byStand));
        }
        return months;
    }
}
