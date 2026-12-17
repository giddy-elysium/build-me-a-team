using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Infrastructure;

namespace Clubhouse.Tests;

/// <summary>Grounds 2.0 slice G0: calendar project titles and ground-rule titles.</summary>
public sealed class GroundsFixTests
{
    static FacilityProject Project(StadiumWork work, int seats = 0, string? facility = null) => new()
    {
        Id = 1, Club = new ClubId(0), Stand = StandSide.West, Work = work, Facility = facility, FacilityLevel = facility is null ? 0 : 1,
        Cost = 1, AddedSeats = seats, ClosedSeats = 0, Start = new DateOnly(2026, 7, 1), End = new DateOnly(2026, 9, 1),
        Status = ProjectStatus.InProgress,
    };

    [Fact(DisplayName = "G0 (AC-120) A project's calendar event is titled by its work; only work that adds seats gives a seat count")]
    public void Calendar_titles()
    {
        var roof = CalendarEvents.ProjectEnds(Project(StadiumWork.Roof));
        Assert.Equal("Roof on the West Stand finishes", roof.Title);
        Assert.DoesNotContain("seats", roof.Detail);
        Assert.DoesNotContain("seats", CalendarEvents.ProjectEnds(Project(StadiumWork.Floodlights)).Detail);
        Assert.Equal("1,200 new seats.", CalendarEvents.ProjectEnds(Project(StadiumWork.Expand, 1200)).Detail);
        Assert.Equal("Second tier of the West Stand finishes", CalendarEvents.ProjectEnds(Project(StadiumWork.Tier, 3000)).Title);
        Assert.Equal("Training ground finishes", CalendarEvents.ProjectEnds(Project(StadiumWork.TrainingGround)).Title);
        Assert.Equal("Building on the estate finishes", CalendarEvents.ProjectEnds(Project(StadiumWork.Building, facility: "hotel")).Title);
        Assert.StartsWith("Facility work", CalendarEvents.ProjectEnds(Project(StadiumWork.Facility, facility: "gym")).Title);
    }

    [Fact(DisplayName = "G0 (AC-121) Every ground rule's title states the threshold and quantity that enforcement checks")]
    public void Rule_titles()
    {
        foreach (var r in Catalogue.Current.GroundRules)
        {
            string title = GroundRules.Title(r);
            switch (r.Kind)
            {
                case "capacity":
                    Assert.Equal($"At least {r.Value:N0} places", title);
                    break;
                case "floodlights":
                    Assert.Equal(r.Value >= 2 ? "Broadcast-standard floodlights" : "Floodlights", title);
                    break;
                default:
                    var def = Catalogue.Current.Facility(r.Facility!);
                    Assert.Equal($"{def.Name} at level {r.Value} ({def.Level(r.Value).Name.ToLowerInvariant()})", title);
                    break;
            }
        }
    }
}
