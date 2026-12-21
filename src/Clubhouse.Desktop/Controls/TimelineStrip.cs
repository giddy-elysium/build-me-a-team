using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Clubhouse.Desktop.Controls;

/// <summary>
/// One row of the project timeline: the month lines, today's line, and a bar from <see cref="From"/> to
/// <see cref="To"/> (shares of the width). A proposal's bar is drawn as an outline; the stretches where it overlaps
/// other ground work (<see cref="Highlights"/>, pairs of shares) are marked. With <see cref="Labels"/> it draws text at
/// each month line instead (the month names, or the places closed that month).
/// </summary>
public sealed class TimelineStrip : Control
{
    public static readonly StyledProperty<double> FromProperty = AvaloniaProperty.Register<TimelineStrip, double>(nameof(From));
    public static readonly StyledProperty<double> ToProperty = AvaloniaProperty.Register<TimelineStrip, double>(nameof(To));
    public static readonly StyledProperty<bool> OutlineProperty = AvaloniaProperty.Register<TimelineStrip, bool>(nameof(Outline));
    public static readonly StyledProperty<double> TodayProperty = AvaloniaProperty.Register<TimelineStrip, double>(nameof(Today), double.NaN);
    public static readonly StyledProperty<IReadOnlyList<double>?> TicksProperty = AvaloniaProperty.Register<TimelineStrip, IReadOnlyList<double>?>(nameof(Ticks));
    public static readonly StyledProperty<IReadOnlyList<double>?> HighlightsProperty = AvaloniaProperty.Register<TimelineStrip, IReadOnlyList<double>?>(nameof(Highlights));
    public static readonly StyledProperty<IReadOnlyList<string>?> LabelsProperty = AvaloniaProperty.Register<TimelineStrip, IReadOnlyList<string>?>(nameof(Labels));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<TimelineStrip, IBrush?>(nameof(Fill), Brushes.SeaGreen);
    public static readonly StyledProperty<IBrush?> HighlightProperty = AvaloniaProperty.Register<TimelineStrip, IBrush?>(nameof(Highlight), Brushes.IndianRed);
    public static readonly StyledProperty<IBrush?> GridProperty = AvaloniaProperty.Register<TimelineStrip, IBrush?>(nameof(Grid), Brushes.LightGray);
    public static readonly StyledProperty<IBrush?> TextProperty = AvaloniaProperty.Register<TimelineStrip, IBrush?>(nameof(Text), Brushes.DimGray);

    static TimelineStrip()
    {
        AffectsRender<TimelineStrip>(FromProperty, ToProperty, OutlineProperty, TodayProperty, TicksProperty, HighlightsProperty, LabelsProperty,
                                     FillProperty, HighlightProperty, GridProperty, TextProperty);
        HeightProperty.OverrideDefaultValue<TimelineStrip>(22);
    }

    public double From { get => GetValue(FromProperty); set => SetValue(FromProperty, value); }
    public double To { get => GetValue(ToProperty); set => SetValue(ToProperty, value); }
    public bool Outline { get => GetValue(OutlineProperty); set => SetValue(OutlineProperty, value); }
    public double Today { get => GetValue(TodayProperty); set => SetValue(TodayProperty, value); }
    public IReadOnlyList<double>? Ticks { get => GetValue(TicksProperty); set => SetValue(TicksProperty, value); }
    public IReadOnlyList<double>? Highlights { get => GetValue(HighlightsProperty); set => SetValue(HighlightsProperty, value); }
    public IReadOnlyList<string>? Labels { get => GetValue(LabelsProperty); set => SetValue(LabelsProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? Highlight { get => GetValue(HighlightProperty); set => SetValue(HighlightProperty, value); }
    public IBrush? Grid { get => GetValue(GridProperty); set => SetValue(GridProperty, value); }
    public IBrush? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    public override void Render(DrawingContext context)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        if (Ticks is { } ticks && Grid is { } grid)
        {
            var pen = new Pen(grid, 1);
            foreach (double t in ticks) context.DrawLine(pen, new Point(Math.Round(t * w) + 0.5, 0), new Point(Math.Round(t * w) + 0.5, h));
        }
        if (Labels is { } labels && Ticks is { } at)
        {
            for (int i = 0; i < labels.Count && i < at.Count; i++)
            {
                if (labels[i].Length == 0) continue;
                var text = new FormattedText(labels[i], CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11, Text);
                context.DrawText(text, new Point(at[i] * w + 3, (h - text.Height) / 2));
            }
        }
        if (To > From)
        {
            var bar = new Rect(From * w, 4, Math.Max(2, (To - From) * w), h - 8);
            if (Outline) context.DrawRectangle(null, new Pen(Fill, 1.6, dashStyle: DashStyle.Dash), bar.Deflate(0.8), 3, 3);
            else context.DrawRectangle(Fill, null, bar, 3, 3);
            if (Highlights is { } marks && Highlight is { } red)
                for (int i = 0; i + 1 < marks.Count; i += 2)
                    context.DrawRectangle(red, null, new Rect(marks[i] * w, h - 6, Math.Max(2, (marks[i + 1] - marks[i]) * w), 4), 2, 2);
        }
        if (!double.IsNaN(Today) && Text is { } ink)
            context.DrawLine(new Pen(ink, 1, dashStyle: DashStyle.Dot), new Point(Today * w, 0), new Point(Today * w, h));
    }
}
