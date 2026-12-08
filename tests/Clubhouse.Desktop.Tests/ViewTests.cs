using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Logging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Clubhouse.App;
using Clubhouse.Data;
using Clubhouse.Desktop;
using Clubhouse.Desktop.Views;

[assembly: AvaloniaTestApplication(typeof(Clubhouse.Desktop.Tests.TestApp))]

namespace Clubhouse.Desktop.Tests;

/// <summary>The real <see cref="App"/> (its styles and view templates) on Avalonia's headless platform.</summary>
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp()
        // Real drawing (Skia) and the app's fonts, so tests can render views to pictures.
        => AppBuilder.Configure<App>().UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>Collects binding problems and errors that Avalonia logs instead of throwing.</summary>
sealed class ProblemSink : ILogSink
{
    public List<string> Problems { get; } = [];

    public bool IsEnabled(LogEventLevel level, string area)
        => level >= LogEventLevel.Error || (level >= LogEventLevel.Warning && area == LogArea.Binding);

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate)
        => Log(level, area, source, messageTemplate, []);

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
    {
        if (IsEnabled(level, area)) Problems.Add($"{level} {area} {source?.GetType().Name}: {messageTemplate} [{string.Join(", ", propertyValues)}]");
    }
}

/// <summary>Slice S3a: every view loads in the real window, binds without errors, and shows the world.</summary>
public sealed class ViewTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "clubhouse-desktop-tests", Guid.NewGuid().ToString("N"));
    readonly ProblemSink _sink = new();

    public ViewTests()
    {
        Directory.CreateDirectory(_root);
        Logger.Sink = _sink;
    }

    public void Dispose()
    {
        Logger.Sink = null;
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    static T Shown<T>(Window window) where T : Control
    {
        Dispatcher.UIThread.RunJobs();
        return Assert.Single(window.GetVisualDescendants().OfType<T>());
    }

    [AvaloniaFact(DisplayName = "S3a Every view loads and binds: start screen, shell, inbox, squad, tables")]
    public async Task Every_view_loads_and_binds()
    {
        using var main = new MainViewModel(new CareerStore(_root), new AvaloniaDispatcher());
        var window = new MainWindow { DataContext = main, Width = 1280, Height = 800 };
        window.Show();

        // Start screen: no careers yet, clubs to choose from
        var startView = Shown<StartView>(window);
        var start = Assert.IsType<StartViewModel>(main.Current);
        Assert.Equal("Clubhouse", window.Title);
        var clubs = startView.GetVisualDescendants().OfType<ListBox>().Single(l => l.ItemsSource == start.SelectedDivision!.Clubs);
        Assert.True(clubs.ItemCount > 10);
        Assert.NotNull(start.SelectedClub);

        // Start a career: the window switches to the shell, on the inbox
        await start.StartCareerCommand.ExecuteAsync(null);
        var shellView = Shown<ShellView>(window);
        var shell = Assert.IsType<ShellViewModel>(main.Current);
        Assert.Equal($"Clubhouse: {shell.CareerName}", window.Title);
        Assert.Contains(shellView.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == shell.ClubName);
        Shown<InboxView>(window);

        // Continue: the date moves and the inbox fills
        string before = shell.DateText;
        await shell.ContinueCommand.ExecuteAsync(null);
        while (shell.IsBusy) await Task.Delay(10);
        var inbox = Shown<InboxView>(window);
        Assert.NotEqual(before, shell.DateText);
        Assert.NotEmpty(shell.Inbox.Items);
        Assert.True(inbox.FindControl<ListBox>("Items")!.ItemCount > 0);

        // Squad: the grid shows the players
        shell.SelectedPage = shell.Squad;
        var squad = Shown<SquadView>(window);
        var grid = Assert.Single(squad.GetVisualDescendants().OfType<DataGrid>());
        Assert.Equal(shell.Squad.Players.Count, grid.ItemsSource!.Cast<object>().Count());
        Assert.NotEmpty(grid.GetVisualDescendants().OfType<DataGridRow>());

        // Tables: every club in the division, the player's highlighted
        shell.SelectedPage = shell.Tables;
        var tables = Shown<TablesView>(window);
        var rows = tables.GetVisualDescendants().OfType<Border>().Where(b => b.DataContext is StandingRow).ToList();
        Assert.Equal(shell.Tables.Standings.Count, rows.Count);
        Assert.Single(rows, b => b.Classes.Contains("yours"));

        // Main menu: back to the start screen, which now lists the career's first save
        shell.MainMenuCommand.Execute(null);
        Shown<StartView>(window);
        Assert.NotEmpty(Assert.IsType<StartViewModel>(main.Current).Saves);

        window.Close();
        Assert.True(_sink.Problems.Count == 0, string.Join(Environment.NewLine, _sink.Problems.Distinct()));
    }

    [AvaloniaFact(DisplayName = "Design system: the gallery draws every token, component and icon")]
    public void Gallery_renders()
    {
        var gallery = new DesignSystemGallery();
        var window = new Window { Width = 1280, Height = 2600, Content = gallery };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.NotEmpty(gallery.Swatches);
        Assert.Equal(30, gallery.Icons.Count);
        Assert.Equal(23, gallery.GameIcons.Count);
        Assert.Equal(gallery.Icons.Count, gallery.GetVisualDescendants().OfType<Controls.LineIcon>().Count(i => i.DataContext is IconEntry));

        // A picture for reviewers: bin/.../snapshots/design-system.png
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        string dir = Path.Combine(AppContext.BaseDirectory, "snapshots");
        Directory.CreateDirectory(dir);
        frame.Save(Path.Combine(dir, "design-system.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        window.Close();
        Assert.True(_sink.Problems.Count == 0, string.Join(Environment.NewLine, _sink.Problems.Distinct()));
    }
}
