using Avalonia;
using Avalonia.Headless.XUnit;
using Clubhouse.App;
using Clubhouse.Core.Domain;
using Clubhouse.Core.Estate;
using Clubhouse.Desktop.Controls;

namespace Clubhouse.Desktop.Tests;

/// <summary>Grounds 2.0 slices G0 and G6b: the estate map fills its space, and can be zoomed, panned and picked from.</summary>
public sealed class EstateCanvasTests
{
    [AvaloniaFact(DisplayName = "G0 The estate map fills a wide space: its squares fit the longer side, with no empty space beside it")]
    public void Fills_wide_space()
    {
        var canvas = new EstateCanvas();
        canvas.Measure(new Size(1000, 500));
        canvas.Arrange(new Rect(0, 0, 1000, 500));
        Assert.Equal(new Size(1000, 500), canvas.Bounds.Size);
        Assert.Equal(1000.0 / EstateMap.Size, canvas.Cell, 9);
        Assert.Equal((49, 24), canvas.SquareAt(new Point(999, 499)));
    }

    /// <summary>A canvas laid out at 1000×600 with a generated map, recording what it chooses.</summary>
    static (EstateCanvas Canvas, EstateDrawing Drawing, List<(IReadOnlyList<int> Ids, PickMode Mode)> Chosen, List<int> Picked) Canvas()
    {
        var map = EstateGenerator.Generate(1234, new ClubId(3), Setting.Town);
        var chosen = new List<(IReadOnlyList<int>, PickMode)>();
        var picked = new List<int>();
        var d = new EstateDrawing(map, EstateOverlay.Use, new HashSet<int>(), new HashSet<int>(), new Dictionary<int, double>(), [], null,
            (_, _) => "", picked.Add, Choose: (ids, mode) => chosen.Add((ids, mode)));
        var canvas = new EstateCanvas { Drawing = d };
        canvas.Measure(new Size(1000, 600));
        canvas.Arrange(new Rect(0, 0, 1000, 600));
        return (canvas, d, chosen, picked);
    }

    [AvaloniaFact(DisplayName = "G6b Zooming is smooth and keeps the point under the pointer still, between the whole map and street level")]
    public void Smooth_zoom()
    {
        var (canvas, _, _, _) = Canvas();
        canvas.Recentre();
        var pointer = new Point(700, 200);
        var before = canvas.SquareAt(pointer);
        canvas.ZoomBy(EstateCanvas.Step, pointer);
        Assert.Equal(EstateCanvas.Step, canvas.Zoom, 9);
        Assert.Equal(before, canvas.SquareAt(pointer));
        canvas.ZoomBy(1.05, pointer);
        Assert.Equal(EstateCanvas.Step * 1.05, canvas.Zoom, 9);   // not only whole steps
        for (int i = 0; i < 40; i++) canvas.ZoomBy(EstateCanvas.Step);
        Assert.Equal(EstateCanvas.MaxZoom, canvas.Zoom);
        for (int i = 0; i < 40; i++) canvas.ZoomBy(1 / EstateCanvas.Step);
        Assert.Equal(EstateCanvas.MinZoom, canvas.Zoom);
    }

    [AvaloniaFact(DisplayName = "G6b Recentre brings the ground back to the middle of the view")]
    public void Recentre()
    {
        var (canvas, d, _, _) = Canvas();
        canvas.ZoomBy(4);
        canvas.LookAt(new Point(0, 0));
        var (gx, gy, gw, gh) = d.Map.Ground;
        Assert.NotEqual(new Point(gx + gw / 2.0, gy + gh / 2.0), canvas.Centre);
        canvas.Recentre();
        Assert.Equal(gx + gw / 2.0, canvas.Centre.X, 6);
        Assert.Equal(gy + gh / 2.0, canvas.Centre.Y, 6);
    }

    [AvaloniaFact(DisplayName = "G6b The minimap sits in a corner, and a point in it moves the view there")]
    public void Minimap()
    {
        var (canvas, _, _, _) = Canvas();
        canvas.ZoomBy(4);
        var mini = canvas.Minimap;
        Assert.True(mini.Width > 0);
        Assert.True(mini.Right <= 1000 && mini.Bottom <= 600 && mini.X > 500 && mini.Y > 300);
        canvas.LookAt(new Point(10, 40));
        Assert.Equal(10, canvas.Centre.X, 6);
        Assert.Equal(40, canvas.Centre.Y, 6);
        canvas.ShowMinimap = false;
        Assert.Equal(0, canvas.Minimap.Width);
    }

    [AvaloniaFact(DisplayName = "G6b A click picks a plot; shift-click adds or takes one out; a shift-drag box adds every plot it touches")]
    public void Picking()
    {
        var (_, d, chosen, picked) = Canvas();
        var plot = d.Map.Parcels[0];
        EstateCanvas.Pick(d, (plot.X, plot.Y));
        Assert.Equal([plot.Id], picked);
        EstateCanvas.Pick(d, (plot.X, plot.Y), shift: true);
        Assert.Equal([plot.Id], chosen[0].Ids);
        Assert.Equal(PickMode.Toggle, chosen[0].Mode);

        EstateCanvas.ChooseBox(d, (0, 0), (9, 9));
        var box = chosen[^1];
        Assert.Equal(PickMode.Add, box.Mode);
        var expected = d.Map.Parcels.Where(p => p.X <= 9 && p.Y <= 9).Select(p => p.Id).ToList();
        Assert.Equal(expected, box.Ids);
        Assert.True(box.Ids.Count > 1);
    }

    [AvaloniaFact(DisplayName = "G6b The map draws with the grid, the minimap, a search's faded plots and several plots chosen")]
    public void Draws()
    {
        var (canvas, d, _, _) = Canvas();
        canvas.Drawing = d with { Chosen = new HashSet<int> { 0, 1 }, Highlight = new HashSet<int> { 0 } };
        canvas.ShowGrid = true;
        canvas.ZoomBy(3);
        var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1000, 600));
        bitmap.Render(canvas);
        Assert.Equal(new PixelSize(1000, 600), bitmap.PixelSize);
    }

    [AvaloniaFact(DisplayName = "G6c Every overlay draws, with its scores, fits and the club's buildings by kind")]
    public void Overlays_draw()
    {
        var (canvas, d, _, _) = Canvas();
        var scores = d.Map.Parcels.ToDictionary(p => p.Id, p => p.Id % 10 / 9.0);
        var fits = d.Map.Parcels.ToDictionary(p => p.Id, p => (Clubhouse.Core.Estate.EstatePlanning.Fit)(p.Id % 4));
        EstateBuildingMark[] marks = [new("Shop", 2, 2, 2, 2, "commercial"), new("Solar", 6, 2, 3, 3, "sustainability")];
        foreach (var overlay in Enum.GetValues<EstateOverlay>())
        {
            canvas.Drawing = d with { Overlay = overlay, Scores = scores, Fits = fits, Buildings = marks };
            var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1000, 600));
            bitmap.Render(canvas);
        }
    }
}
