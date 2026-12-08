using System.Globalization;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;

namespace Clubhouse.Desktop.Tests;

/// <summary>
/// The design system's source is <c>docs/design-system/tokens.json</c> and <c>icons.json</c>. This test builds the app's
/// theme files and the icon SVGs from them and fails if the checked-in files differ, so the two never drift apart.
/// After changing the JSON, run the tests once with <c>CLUBHOUSE_UPDATE_DESIGN=1</c> to rewrite the generated files.
/// </summary>
public sealed class DesignSystemTests
{
    static readonly string Root = FindRoot();
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Clubhouse.sln"))) return dir.FullName;
        throw new InvalidOperationException("Clubhouse.sln not found above the test output folder.");
    }

    static string Doc(string name) => Path.Combine(Root, "docs", "design-system", name);
    static string ThemeFile(string name) => Path.Combine(Root, "src", "Clubhouse.Desktop", "Theme", name);

    // ---------------------------------------------------------------- generation

    sealed record Tokens(Dictionary<string, string> Colors, List<(string Name, double Px)> Spacing, List<(string Name, double Px)> Radius,
                         List<(string Name, double Px)> Sizes, Dictionary<string, string> Families, List<TypeStyle> Styles);

    sealed record TypeStyle(string Name, string Family, double Size, double LineHeight, int Weight, double LetterSpacingEm);

    static double Px(string v) => double.Parse(v.Replace("px", "", StringComparison.Ordinal), Inv);

    static Tokens ReadTokens()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Doc("tokens.json")));
        var root = doc.RootElement;
        var raw = root.GetProperty("color").GetProperty("tokens").EnumerateArray()
            .ToDictionary(t => t.GetProperty("name").GetString()!, t => t.GetProperty("value").GetString()!);
        string Resolve(string v, int depth = 0) =>
            v.StartsWith('{') ? (depth < 16 ? Resolve(raw[v.Trim('{', '}')], depth + 1) : throw new InvalidOperationException("Alias loop")) : v;
        var colors = raw.ToDictionary(kv => kv.Key, kv => Resolve(kv.Value));
        List<(string, double)> Family(string key) =>
            [.. root.GetProperty(key).GetProperty("tokens").EnumerateArray().Select(t => (t.GetProperty("name").GetString()!, Px(t.GetProperty("value").GetString()!)))];
        var type = root.GetProperty("type");
        var families = type.GetProperty("families").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
        var styles = new List<TypeStyle>();
        foreach (var g in type.GetProperty("groups").EnumerateArray())
            foreach (var s in g.GetProperty("styles").EnumerateArray())
                styles.Add(new TypeStyle(s.GetProperty("name").GetString()!, g.GetProperty("family").GetString()!,
                    Px(s.GetProperty("fontSize").GetString()!), Px(s.GetProperty("lineHeight").GetString()!), s.GetProperty("fontWeight").GetInt32(),
                    s.TryGetProperty("letterSpacing", out var ls) ? double.Parse(ls.GetString()!.Replace("em", "", StringComparison.Ordinal), Inv) : 0));
        return new Tokens(colors, Family("spacing"), Family("radius"), Family("size"), families, styles);
    }

    static string Weight(int w) => w switch { <= 400 => "Normal", <= 500 => "Medium", <= 600 => "SemiBold", _ => "Bold" };

    /// <summary>Avalonia font families for the token families: the app ships Inter and Space Grotesk.</summary>
    static readonly Dictionary<string, string> AppFonts = new()
    {
        ["sans"] = "fonts:Inter#Inter, Segoe UI, sans-serif",
        ["display"] = "avares://Clubhouse/Assets/Fonts#Space Grotesk, fonts:Inter#Inter, Segoe UI, sans-serif",
    };

    static readonly CompositeFormat Header = CompositeFormat.Parse("<!-- Generated from docs/design-system/{0} by DesignSystemTests. Do not edit by hand: change the JSON and run the tests with CLUBHOUSE_UPDATE_DESIGN=1. -->");

    static string TokensXaml(Tokens t)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<ResourceDictionary xmlns=\"https://github.com/avaloniaui\"");
        sb.AppendLine("                    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">");
        sb.AppendLine("  " + string.Format(Inv, Header, "tokens.json"));
        sb.AppendLine();
        sb.AppendLine("  <!-- Colours: Color.<token> and Brush.<token> -->");
        foreach (var (name, value) in t.Colors)
            sb.AppendLine(Inv, $"  <Color x:Key=\"Color.{name}\">{value}</Color>");
        foreach (var name in t.Colors.Keys)
            sb.AppendLine(Inv, $"  <SolidColorBrush x:Key=\"Brush.{name}\" Color=\"{{StaticResource Color.{name}}}\" />");
        sb.AppendLine();
        sb.AppendLine("  <!-- Spacing (Space.<token>), radii (Radius.<token>) and sizes (Size.<token>) -->");
        foreach (var (name, px) in t.Spacing) sb.AppendLine(Inv, $"  <x:Double x:Key=\"Space.{name}\">{px}</x:Double>");
        foreach (var (name, px) in t.Radius) sb.AppendLine(Inv, $"  <CornerRadius x:Key=\"Radius.{name}\">{px}</CornerRadius>");
        foreach (var (name, px) in t.Sizes) sb.AppendLine(Inv, $"  <x:Double x:Key=\"Size.{name}\">{px}</x:Double>");
        sb.AppendLine();
        sb.AppendLine("  <!-- Type: FontFamily.<family>, and per style FontSize.<style>, LineHeight.<style>, FontWeight.<style> -->");
        foreach (var key in t.Families.Keys)
            sb.AppendLine(Inv, $"  <FontFamily x:Key=\"FontFamily.{key}\">{AppFonts[key]}</FontFamily>");
        foreach (var s in t.Styles)
        {
            sb.AppendLine(Inv, $"  <x:Double x:Key=\"FontSize.{s.Name}\">{s.Size}</x:Double>");
            sb.AppendLine(Inv, $"  <x:Double x:Key=\"LineHeight.{s.Name}\">{s.LineHeight}</x:Double>");
            sb.AppendLine(Inv, $"  <FontWeight x:Key=\"FontWeight.{s.Name}\">{Weight(s.Weight)}</FontWeight>");
        }
        sb.AppendLine("</ResourceDictionary>");
        return sb.ToString();
    }

    /// <summary>Text styles as Avalonia styles: <c>TextBlock.&lt;style&gt;</c>.</summary>
    static string TypographyXaml(Tokens t)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<Styles xmlns=\"https://github.com/avaloniaui\"");
        sb.AppendLine("        xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">");
        sb.AppendLine("  " + string.Format(Inv, Header, "tokens.json"));
        foreach (var s in t.Styles)
        {
            sb.AppendLine(Inv, $"  <Style Selector=\"TextBlock.{s.Name}\">");
            sb.AppendLine(Inv, $"    <Setter Property=\"FontFamily\" Value=\"{{StaticResource FontFamily.{s.Family}}}\" />");
            sb.AppendLine(Inv, $"    <Setter Property=\"FontSize\" Value=\"{{StaticResource FontSize.{s.Name}}}\" />");
            sb.AppendLine(Inv, $"    <Setter Property=\"LineHeight\" Value=\"{{StaticResource LineHeight.{s.Name}}}\" />");
            sb.AppendLine(Inv, $"    <Setter Property=\"FontWeight\" Value=\"{{StaticResource FontWeight.{s.Name}}}\" />");
            if (s.LetterSpacingEm != 0)
                sb.AppendLine(Inv, $"    <Setter Property=\"LetterSpacing\" Value=\"{Math.Round(s.LetterSpacingEm * s.Size, 2)}\" />");
            sb.AppendLine("  </Style>");
        }
        sb.AppendLine("</Styles>");
        return sb.ToString();
    }

    sealed record Layer(string D, string? Fill, string? Stroke);

    static (Dictionary<string, string> Line, Dictionary<string, List<Layer>> Game, double Stroke) ReadIcons()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Doc("icons.json")));
        var root = doc.RootElement;
        var line = root.GetProperty("line").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
        var game = root.GetProperty("game").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.EnumerateArray()
            .Select(l => new Layer(l.GetProperty("d").GetString()!,
                l.TryGetProperty("fill", out var f) ? f.GetString() : null,
                l.TryGetProperty("stroke", out var s) ? s.GetString() : null)).ToList());
        return (line, game, root.GetProperty("stroke").GetDouble());
    }

    /// <summary>A layer colour is a token name or a hex value.</summary>
    static string Ink(Tokens t, string c) => c.StartsWith('#') ? c : t.Colors[c];

    static string Pascal(string kebab) => string.Concat(kebab.Split('-').Select(p => char.ToUpperInvariant(p[0]) + p[1..]));

    static string IconsXaml(Tokens t)
    {
        var (line, game, _) = ReadIcons();
        var sb = new StringBuilder();
        sb.AppendLine("<ResourceDictionary xmlns=\"https://github.com/avaloniaui\"");
        sb.AppendLine("                    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">");
        sb.AppendLine("  " + string.Format(Inv, Header, "icons.json"));
        sb.AppendLine();
        sb.AppendLine("  <!-- Line icons (24px grid), drawn by LineIcon in the text colour: Icon.<Name> -->");
        foreach (var (name, d) in line)
            sb.AppendLine(Inv, $"  <StreamGeometry x:Key=\"Icon.{Pascal(name)}\">{d}</StreamGeometry>");
        sb.AppendLine();
        sb.AppendLine("  <!-- Game icons with fixed colours: GameIcon.<Name>, for an Image -->");
        foreach (var (name, layers) in game)
        {
            sb.AppendLine(Inv, $"  <DrawingImage x:Key=\"GameIcon.{Pascal(name)}\">");
            sb.AppendLine("    <DrawingGroup>");
            sb.AppendLine("      <GeometryDrawing Brush=\"#00000000\" Geometry=\"M0 0h24v24H0z\" />");
            foreach (var l in layers)
            {
                string brush = l.Fill is null ? "" : $" Brush=\"{Ink(t, l.Fill)}\"";
                sb.Append(Inv, $"      <GeometryDrawing{brush} Geometry=\"{l.D}\"");
                if (l.Stroke is null) { sb.AppendLine(" />"); continue; }
                sb.AppendLine(">");
                sb.AppendLine(Inv, $"        <GeometryDrawing.Pen><Pen Brush=\"{Ink(t, l.Stroke)}\" Thickness=\"1.8\" LineCap=\"Round\" LineJoin=\"Round\" /></GeometryDrawing.Pen>");
                sb.AppendLine("      </GeometryDrawing>");
            }
            sb.AppendLine("    </DrawingGroup>");
            sb.AppendLine("  </DrawingImage>");
        }
        sb.AppendLine("</ResourceDictionary>");
        return sb.ToString();
    }

    static Dictionary<string, string> IconSvgs(Tokens t)
    {
        var (line, game, stroke) = ReadIcons();
        var files = new Dictionary<string, string>();
        string ink = t.Colors["ink"];
        foreach (var (name, d) in line)
            files[$"line/{name}.svg"] =
                $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"24\" height=\"24\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"{ink}\" stroke-width=\"{stroke.ToString(Inv)}\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"{d}\"/></svg>\n";
        foreach (var (name, layers) in game)
        {
            var paths = string.Concat(layers.Select(l =>
                $"<path d=\"{l.D}\" fill=\"{(l.Fill is null ? "none" : Ink(t, l.Fill))}\" stroke=\"{(l.Stroke is null ? "none" : Ink(t, l.Stroke))}\"/>"));
            files[$"game/{name}.svg"] =
                $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"24\" height=\"24\" viewBox=\"0 0 24 24\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\">{paths}</svg>\n";
        }
        return files;
    }

    static Dictionary<string, string> Generated()
    {
        var t = ReadTokens();
        var files = new Dictionary<string, string>
        {
            [ThemeFile("Tokens.axaml")] = TokensXaml(t),
            [ThemeFile("Typography.axaml")] = TypographyXaml(t),
            [ThemeFile("Icons.axaml")] = IconsXaml(t),
        };
        foreach (var (rel, svg) in IconSvgs(t))
            files[Path.Combine(Root, "docs", "design-system", "icons", rel.Replace('/', Path.DirectorySeparatorChar))] = svg;
        return files;
    }

    [Fact(DisplayName = "Design system: the theme files and icon SVGs match docs/design-system")]
    public void Generated_files_are_current()
    {
        bool update = Environment.GetEnvironmentVariable("CLUBHOUSE_UPDATE_DESIGN") == "1";
        var stale = new List<string>();
        foreach (var (path, generated) in Generated())
        {
            string text = generated.Replace("\r\n", "\n", StringComparison.Ordinal);   // the repository uses LF
            string? current = File.Exists(path) ? File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal) : null;
            if (current == text) continue;
            if (update)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            else stale.Add(Path.GetRelativePath(Root, path));
        }
        Assert.True(stale.Count == 0, "Out of date (run the tests with CLUBHOUSE_UPDATE_DESIGN=1): " + string.Join(", ", stale));
    }

    // ---------------------------------------------------------------- the theme in the app

    [AvaloniaFact(DisplayName = "Design system: every token and icon resolves in the running app")]
    public void Theme_resolves()
    {
        var app = Application.Current!;
        var t = ReadTokens();
        foreach (var (name, value) in t.Colors)
        {
            Assert.True(app.TryGetResource($"Brush.{name}", null, out var b), $"Brush.{name} missing");
            Assert.Equal(Color.Parse(value), Assert.IsType<SolidColorBrush>(b).Color);
        }
        foreach (var name in ReadIcons().Line.Keys)
        {
            Assert.True(app.TryGetResource($"Icon.{Pascal(name)}", null, out var g), $"Icon.{Pascal(name)} missing");
            var geometry = Assert.IsAssignableFrom<Geometry>(g);
            Assert.InRange(geometry.Bounds.Right, 1, 24.5);
            Assert.InRange(geometry.Bounds.Bottom, 1, 24.5);
        }
        foreach (var name in ReadIcons().Game.Keys)
            Assert.True(app.TryGetResource($"GameIcon.{Pascal(name)}", null, out var i) && i is DrawingImage, $"GameIcon.{Pascal(name)} missing");
        Assert.True(app.TryGetResource("FontFamily.display", null, out var display));
        Assert.Contains("Space Grotesk", ((FontFamily)display!).Name, StringComparison.Ordinal);
    }
}
