using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Clubhouse.Desktop;

/// <summary>
/// Turns the view-models' plain values (no Avalonia types there) into brushes and icons:
/// <c>#RRGGBB</c> kit colours, area names, and icon resource keys.
/// </summary>
public static class Converters
{
    /// <summary><c>#RRGGBB</c> to a brush (kit colours).</summary>
    public static readonly IValueConverter HexBrush = new FuncValueConverter<string?, IBrush?>(
        hex => hex is not null && Color.TryParse(hex, out var c) ? new SolidColorBrush(c) : null);

    /// <summary>An area name (Today, Team, Club, Competition, You) to its colour; with the parameter <c>tint</c>, its tint.</summary>
    public static readonly IValueConverter AreaBrush = new AreaConverter();

    /// <summary>An icon resource key, such as <c>Icon.Squad</c>, to its geometry.</summary>
    public static readonly IValueConverter Icon = new FuncValueConverter<string?, Geometry?>(
        key => key is not null && Application.Current?.TryGetResource(key, null, out var v) == true ? v as Geometry : null);

    /// <summary>A game icon resource key, such as <c>GameIcon.Goal</c>, to its picture.</summary>
    public static readonly IValueConverter GameIcon = new FuncValueConverter<string?, IImage?>(
        key => key is not null && Application.Current?.TryGetResource(key, null, out var v) == true ? v as IImage : null);

    /// <summary>The sidebar's width: the full sidebar, or the icon rail on narrow windows.</summary>
    public static readonly IValueConverter SidebarWidth = new FuncValueConverter<bool, double>(
        rail => Application.Current?.TryGetResource(rail ? "Size.rail-width" : "Size.sidebar-width", null, out var v) == true && v is double d ? d : rail ? 84 : 248);

    sealed class AreaConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value?.ToString() is not { Length: > 0 } area) return null;
            string key = $"Brush.area-{area.ToLowerInvariant()}{(parameter as string == "tint" ? "-tint" : "")}";
            return Application.Current?.TryGetResource(key, null, out var v) == true ? v : null;
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
