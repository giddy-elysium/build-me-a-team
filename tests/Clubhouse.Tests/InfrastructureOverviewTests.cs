using Clubhouse.App;
using Clubhouse.Core.Clubs;
using Clubhouse.Core.Domain;
using Clubhouse.Data;

namespace Clubhouse.Tests;

/// <summary>Infrastructure slice 1c: the Infrastructure group and its Overview page.</summary>
public sealed class InfrastructureOverviewTests : IDisposable
{
    readonly TempDir _dir = new();
    readonly GameWorker _worker = new();

    public void Dispose()
    {
        _worker.Dispose();
        _dir.Dispose();
    }

    async Task<(ShellViewModel Shell, Club Club)> Career()
    {
        var (shell, _) = await AppTests.NewCareer(new CareerStore(_dir.Path), _worker);
        var club = shell.World.Club(shell.World.Career!.Club!.Value);
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        return (shell, club);
    }

    [Fact(DisplayName = "1c The sidebar has a Grounds group with the Overview and the Stadium")]
    public async Task Navigation()
    {
        var (shell, _) = await Career();
        using var _shell = shell;
        var group = shell.Groups.Single(g => g.Title == "Grounds");
        Assert.Equal(["Overview", "Projects", "Stadium", "Facilities", "Training centre", "Youth academy", "Estate", "Ground rules"], group.Items.Select(i => i.Title));
        Assert.DoesNotContain(shell.Groups.Single(g => g.Title == "Club").Items, i => i.Title == "Stadium");
        shell.NavigateTo("Overview");
        Assert.Equal("Grounds › Overview", shell.Breadcrumb);
        Assert.Same(shell.Infrastructure, shell.SelectedPage);
    }

    [Fact(DisplayName = "1c The overview shows the ground's real figures and what is worth building, with a link to the Stadium")]
    public async Task Summary()
    {
        var (shell, club) = await Career();
        using var _shell = shell;
        foreach (var s in club.Stands.Where(s => s.IsCorner))
        {
            s.Sections.Clear();
            s.Status = StandStatus.Empty;
        }
        club.Stands[(int)StandSide.East].Roof = false;
        var o = shell.Infrastructure;
        o.Refresh(shell.World);
        Assert.Null(o.Empty);
        Assert.Equal(["Capacity", "Average crowd", "Atmosphere", "Condition", "Value of the ground", "Upkeep a year", "Gate this season", "Building work"],
                     o.Tiles.Select(t => t.Caption));
        Assert.Equal(club.TotalOpenCapacity.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), o.Tiles[0].Value);
        Assert.Equal(Format.Money(Stadium.MonthlyUpkeep(club) * 12 + FacilityEffects.UpkeepPerYear(club)), o.Tiles[5].Value);
        Assert.Equal("None", o.Tiles[7].Value);
        Assert.True(InfrastructureViewModel.GroundValue(shell.World, club) > 0);
        Assert.Contains(o.Recommendations, r => r.Title.StartsWith("Fill in the", StringComparison.Ordinal));
        Assert.Contains(o.Recommendations, r => r.Title.StartsWith("Put a roof on", StringComparison.Ordinal));
        Assert.Empty(o.Projects);

        o.Recommendations[0].Go.Execute(null);
        Assert.Same(shell.Stadium, shell.SelectedPage);

        Assert.True(Stadium.Build(shell.World, club.Id, StandSide.East, StadiumWork.Roof).Ok);
        o.Refresh(shell.World);
        Assert.Equal("1 under way", o.Tiles[7].Value);
        Assert.Equal("a roof", Assert.Single(o.Projects).Seats);
    }

    [Fact(DisplayName = "1c History: seasons with capacity and crowds, finished projects, and the capacities the ground passes")]
    public void History()
    {
        var (w, sim, club) = TestWorlds.WithCareer();
        club.Balance = 200_000_000;
        club.Board.Confidence = 80;
        int before = club.Stands.Sum(s => s.Capacity);
        int target = (before / 10_000 + 1) * 10_000;   // the next round ten thousand
        Assert.True(Stadium.Expand(w, club.Id, StandSide.North, Math.Clamp(target - before + 500, 500, 20_000)).Ok);
        sim.AdvanceTo(w.Projects.Single().End);

        var history = InfrastructureViewModel.History(w, club.Id);
        Assert.Contains(history, m => m.Text.StartsWith("North Stand expanded by", StringComparison.Ordinal) && !m.IsMilestone);
        var milestone = Assert.Single(history, m => m.IsMilestone);
        Assert.Equal($"The ground holds {target:N0} for the first time", milestone.Text);
        Assert.Equal("good", milestone.Kind);
        Assert.Empty(InfrastructureViewModel.History(w, w.Clubs.First(c => c.Id != club.Id && w.InfraChanges.All(x => x.Club != c.Id)).Id));
    }

    [Fact(DisplayName = "1c Out of work, the overview says so")]
    public void Unemployed()
    {
        var (w, _) = TestWorlds.New();
        var o = new InfrastructureViewModel(null!);
        o.Refresh(w);
        Assert.Equal("You are not managing a club.", o.Empty);
        Assert.Empty(o.Tiles);
        o.SelectedSubTab = 1;
        Assert.True(o.ShowHistory);
        Assert.False(o.ShowSummary);
    }
}
