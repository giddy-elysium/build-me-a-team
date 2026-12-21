using System.Globalization;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using StadiumRules = Clubhouse.Core.Clubs.Stadium;

namespace Clubhouse.App;

/// <summary>
/// One piece of work on the timeline: what and where, its dates, and where its bar runs, as shares of the timeline's
/// width (0 is the left edge, 1 the right). <see cref="Highlights"/> are the stretches it overlaps other ground work,
/// as pairs of shares.
/// </summary>
public sealed record TimelineRow(int Id, string Name, string Detail, string Status, string StatusKind, double From, double To, bool Proposed,
                                 IReadOnlyList<double> Highlights)
{
    public bool HasOverlap => Highlights.Count > 0;
}

/// <summary>
/// The project timeline (G9): the club's work planned or under way and, if asked, its proposals, as bars against the
/// months, with where ground work overlaps and the places closed in each month. Shown on the Projects page and in the
/// calendar.
/// </summary>
public sealed record ProjectTimeline(IReadOnlyList<TimelineRow> Rows, IReadOnlyList<double> Ticks, IReadOnlyList<string> MonthLabels,
                                     IReadOnlyList<string> LossLabels, double Today, string Window)
{
    public static readonly ProjectTimeline None = new([], [], [], [], double.NaN, "");
    public bool HasRows => Rows.Count > 0;
    public bool HasLoss => LossLabels.Any(l => l.Length > 0);

    /// <summary>Build the timeline of the club's work from today (or the earliest start) to the last finish.</summary>
    public static ProjectTimeline Build(World world, ClubId club, bool proposals)
    {
        var spans = Masterplan.Spans(world, club, proposals);
        if (spans.Count == 0) return None;
        var first = spans.Min(s => s.Start);
        if (world.Date < first) first = world.Date;
        var from = new DateOnly(first.Year, first.Month, 1);
        var last = spans.Max(s => s.End);
        var to = new DateOnly(last.Year, last.Month, 1).AddMonths(1);
        double days = to.DayNumber - from.DayNumber;
        double At(DateOnly d) => Math.Clamp((d.DayNumber - from.DayNumber) / days, 0, 1);

        var overlaps = Masterplan.Overlaps(spans);
        var rows = new List<TimelineRow>();
        foreach (var s in spans)
        {
            var p = s.Project;
            var marks = new List<double>();
            foreach (var o in overlaps.Where(o => o.A == s || o.B == s))
            {
                marks.Add(At(o.From));
                marks.Add(At(o.To));
            }
            string where = Where(p);
            string detail = $"{where} · {Format.ShortDate(s.Start)} to {Format.ShortDate(s.End)} · {Format.Money(p.Cost)}"
                            + (s.Closes ? $" · closes {p.ClosedSeats.ToString("N0", CultureInfo.InvariantCulture)} places" : "");
            rows.Add(new TimelineRow(p.Id, ProjectRow.Capital(Projects.Describe(p)), detail, ProjectRow.TextOf(p.Status), ProjectRow.KindOf(p.Status),
                At(s.Start), At(s.End), s.Proposed, marks));
        }

        var losses = Masterplan.CapacityLost(world.Club(club), spans).ToDictionary(m => m.Month, m => m.Places);
        var ticks = new List<double>();
        var labels = new List<string>();
        var lost = new List<string>();
        int months = (to.Year - from.Year) * 12 + to.Month - from.Month;
        int every = Math.Max(1, (int)Math.Ceiling(months / 12.0));
        int i = 0;
        for (var m = from; m < to; m = m.AddMonths(1), i++)
        {
            ticks.Add(At(m));
            labels.Add(i % every == 0 ? m.ToString("MMM yy", CultureInfo.InvariantCulture) : "");
            lost.Add(losses.TryGetValue(m, out int places) && places > 0 ? places.ToString("N0", CultureInfo.InvariantCulture) : "");
        }
        return new ProjectTimeline(rows, ticks, labels, lost, At(world.Date),
            $"{from.ToString("MMMM yyyy", CultureInfo.InvariantCulture)} to {to.AddDays(-1).ToString("MMMM yyyy", CultureInfo.InvariantCulture)}");
    }

    /// <summary>Where a piece of work is: a stand, the ground, the facilities, the training ground or the estate.</summary>
    public static string Where(FacilityProject p) => p.Work switch
    {
        StadiumWork.Facility => "Facilities",
        StadiumWork.Building => "Estate",
        StadiumWork.TrainingGround => "Training ground",
        _ when StadiumRules.IsGroundWide(p.Work) => "The ground",
        _ => Names.Stand(p.Stand),
    };
}
