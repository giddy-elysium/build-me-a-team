using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;

namespace Clubhouse.Desktop.Views;

public sealed record Swatch(string Name, IBrush Brush, string Hex);
public sealed record IconEntry(string Name, Geometry Data);
public sealed record GameIconEntry(string Name, IImage Image);

/// <summary>
/// Every colour, text style, component and icon of the design system, as the app draws them.
/// Open it with <c>Clubhouse --gallery</c>; the headless tests render it to a picture.
/// </summary>
public partial class DesignSystemGallery : UserControl
{
    public DesignSystemGallery()
    {
        var resources = AppResources();
        Swatches = [.. resources.Where(kv => kv.Key.StartsWith("Brush.", StringComparison.Ordinal) && kv.Value is ISolidColorBrush)
            .Select(kv => new Swatch(kv.Key["Brush.".Length..], (IBrush)kv.Value, Hex(((ISolidColorBrush)kv.Value).Color)))];
        Icons = [.. resources.Where(kv => kv.Key.StartsWith("Icon.", StringComparison.Ordinal) && kv.Value is Geometry)
            .Select(kv => new IconEntry(kv.Key["Icon.".Length..], (Geometry)kv.Value))];
        GameIcons = [.. resources.Where(kv => kv.Key.StartsWith("GameIcon.", StringComparison.Ordinal) && kv.Value is IImage)
            .Select(kv => new GameIconEntry(kv.Key["GameIcon.".Length..], (IImage)kv.Value))];
        DataContext = this;
        InitializeComponent();
    }

    static string Hex(Color c) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"#{c.R:X2}{c.G:X2}{c.B:X2}");

    public IReadOnlyList<Swatch> Swatches { get; }
    public IReadOnlyList<IconEntry> Icons { get; }
    public IReadOnlyList<GameIconEntry> GameIcons { get; }

    /// <summary>The app's merged resource dictionaries (the generated tokens and icons), in file order.</summary>
    static List<KeyValuePair<string, object>> AppResources()
    {
        var list = new List<KeyValuePair<string, object>>();
        if (Application.Current is null) return list;
        foreach (var provider in Application.Current.Resources.MergedDictionaries)
        {
            IResourceDictionary? dict = provider switch
            {
                ResourceInclude include => include.Loaded as IResourceDictionary,
                IResourceDictionary d => d,
                _ => null,
            };
            if (dict is null) continue;
            // Compiled resources are created on first use, so look each one up by key.
            foreach (var key in dict.Keys.OfType<string>())
                if (Application.Current.TryGetResource(key, null, out var value) && value is not null) list.Add(new(key, value));
        }
        return list;
    }
}
