using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Clubhouse.App;
using Clubhouse.Data;

namespace Clubhouse.Desktop;

/// <summary>Posts work to Avalonia's UI thread.</summary>
public sealed class AvaloniaDispatcher : IUiDispatcher
{
    public void Post(Action action) => Dispatcher.UIThread.Post(action);
}

public partial class App : Application
{
    /// <summary>Where careers live; null means <see cref="CareerStore.DefaultRoot"/>.</summary>
    public static string? CareersRoot { get; set; }

    /// <summary>Open the design system gallery instead of the game.</summary>
    public static bool ShowGallery { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { } gallery && ShowGallery)
        {
            gallery.MainWindow = new Window { Title = "Clubhouse design system", Width = 1280, Height = 900, Content = new Views.DesignSystemGallery() };
        }
        else if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            string root = CareersRoot ?? CareerStore.DefaultRoot;
            KeepGroundLook(root);
            var main = new MainViewModel(new CareerStore(root), new AvaloniaDispatcher());
            // The game opens full screen; F11 switches to a window and back.
            desktop.MainWindow = new MainWindow { DataContext = main, WindowState = WindowState.FullScreen };
            desktop.Exit += (_, _) => main.Dispose();
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// The look chosen for the ground plan is the player's, not a career's: read it from <c>ground-look.txt</c> beside the
    /// careers, and write it back whenever it changes. A missing or unreadable file just means the default look.
    /// </summary>
    static void KeepGroundLook(string root)
    {
        string file = Path.Combine(root, "ground-look.txt");
        try
        {
            if (File.Exists(file) && GroundLooks.Parse(File.ReadAllText(file)) is { } look) GroundLooks.Current = look;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        GroundLooks.Changed += look =>
        {
            try
            {
                Directory.CreateDirectory(root);
                File.WriteAllText(file, look.ToString());
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        };
    }
}
