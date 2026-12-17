using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Clubhouse.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        // F11 anywhere in the window, before a page can take the key.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.F11 || e.KeyModifiers != KeyModifiers.None) return;
            ToggleFullScreen();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    /// <summary>Full screen to a normal window, and back.</summary>
    public void ToggleFullScreen() => WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;
}
