using Avalonia;
using Avalonia.Headless.XUnit;
using Clubhouse.Core.Estate;
using Clubhouse.Desktop.Controls;

namespace Clubhouse.Desktop.Tests;

/// <summary>Grounds 2.0 slice G0: the estate map fills the space it is given.</summary>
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
}
