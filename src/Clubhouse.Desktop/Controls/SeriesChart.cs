using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Clubhouse.Desktop.Controls;

/// <summary>
/// A small chart of one figure over time: a line with a dot at each point (seasons on the History page), or bars (the
/// capacity lost month by month on the Projects page). A second figure can be drawn on the same scale, as a lighter
/// line. The scale starts at zero and runs to the largest value; nothing is drawn when there are no values.
/// </summary>
public sealed class SeriesChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty = AvaloniaProperty.Register<SeriesChart, IReadOnlyList<double>?>(nameof(Values));
    public static readonly StyledProperty<IReadOnlyList<double>?> SecondProperty = AvaloniaProperty.Register<SeriesChart, IReadOnlyList<double>?>(nameof(Second));
    public static readonly StyledProperty<bool> BarsProperty = AvaloniaProperty.Register<SeriesChart, bool>(nameof(Bars));
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<SeriesChart, IBrush?>(nameof(Stroke), Brushes.SeaGreen);
    public static readonly StyledProperty<IBrush?> SecondStrokeProperty = AvaloniaProperty.Register<SeriesChart, IBrush?>(nameof(SecondStroke), Brushes.SteelBlue);
    public static readonly StyledProperty<IBrush?> AxisProperty = AvaloniaProperty.Register<SeriesChart, IBrush?>(nameof(Axis), Brushes.LightGray);

    static SeriesChart()
    {
        AffectsRender<SeriesChart>(ValuesProperty, SecondProperty, BarsProperty, StrokeProperty, SecondStrokeProperty, AxisProperty);
        HeightProperty.OverrideDefaultValue<SeriesChart>(90);
    }

    public IReadOnlyList<double>? Values { get => GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public IReadOnlyList<double>? Second { get => GetValue(SecondProperty); set => SetValue(SecondProperty, value); }
    public bool Bars { get => GetValue(BarsProperty); set => SetValue(BarsProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public IBrush? SecondStroke { get => GetValue(SecondStrokeProperty); set => SetValue(SecondStrokeProperty, value); }
    public IBrush? Axis { get => GetValue(AxisProperty); set => SetValue(AxisProperty, value); }

    /// <summary>The points drawn, in the control's coordinates (for tests and hit-testing).</summary>
    public static IReadOnlyList<Point> Points(Rect bounds, IReadOnlyList<double> values, double top)
    {
        const double pad = 6;
        var points = new List<Point>(values.Count);
        double w = Math.Max(1, bounds.Width - 2 * pad), h = Math.Max(1, bounds.Height - 2 * pad);
        for (int i = 0; i < values.Count; i++)
        {
            double x = pad + (values.Count == 1 ? w / 2 : w * i / (values.Count - 1));
            double y = pad + h * (1 - Math.Clamp(values[i] / top, 0, 1));
            points.Add(new Point(x, y));
        }
        return points;
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (Axis is { } axis) context.DrawLine(new Pen(axis, 1), new Point(0, bounds.Height - 0.5), new Point(bounds.Width, bounds.Height - 0.5));
        if (Values is not { Count: > 0 } values) return;
        double top = Math.Max(1, Math.Max(values.Max(), Second is { Count: > 0 } s ? s.Max() : 0));
        if (Bars)
        {
            double slot = bounds.Width / values.Count, gap = Math.Min(6, slot * 0.25);
            for (int i = 0; i < values.Count; i++)
            {
                double height = (bounds.Height - 4) * Math.Clamp(values[i] / top, 0, 1);
                if (height <= 0) continue;
                context.FillRectangle(Stroke ?? Brushes.Gray, new Rect(i * slot + gap / 2, bounds.Height - height, Math.Max(1, slot - gap), height), 2);
            }
            return;
        }
        if (Second is { Count: > 0 } second && SecondStroke is { } secondStroke) Line(context, Points(bounds, second, top), secondStroke, 1.5);
        Line(context, Points(bounds, values, top), Stroke ?? Brushes.Gray, 2.2);
    }

    static void Line(DrawingContext context, IReadOnlyList<Point> points, IBrush brush, double thickness)
    {
        var pen = new Pen(brush, thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        for (int i = 1; i < points.Count; i++) context.DrawLine(pen, points[i - 1], points[i]);
        foreach (var p in points) context.DrawEllipse(brush, null, p, thickness + 1.2, thickness + 1.2);
    }
}
