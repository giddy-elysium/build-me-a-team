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
            var main = new MainViewModel(new CareerStore(CareersRoot ?? CareerStore.DefaultRoot), new AvaloniaDispatcher());
            desktop.MainWindow = new MainWindow { DataContext = main };
            desktop.Exit += (_, _) => main.Dispose();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
