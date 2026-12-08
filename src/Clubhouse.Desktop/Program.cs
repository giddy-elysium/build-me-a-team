using Avalonia;

namespace Clubhouse.Desktop;

internal static class Program
{
    /// <summary>
    /// Clubhouse. <c>--root DIR</c> keeps careers in DIR instead of <c>%LOCALAPPDATA%\Clubhouse</c>;
    /// <c>--gallery</c> opens the design system gallery instead of the game.
    /// </summary>
    [STAThread]
    public static void Main(string[] args)
    {
        int i = Array.IndexOf(args, "--root");
        App.CareersRoot = i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        App.ShowGallery = args.Contains("--gallery");
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}
