using Avalonia.Controls;
using Avalonia.Interactivity;
using Clubhouse.Desktop.Controls;

namespace Clubhouse.Desktop.Views;

public partial class EstateView : UserControl
{
    public EstateView() => InitializeComponent();

    EstateCanvas? Canvas => this.FindControl<EstateCanvas>("Map");

    void OnZoomIn(object? sender, RoutedEventArgs e) => Canvas?.ZoomBy(EstateCanvas.Step);

    void OnZoomOut(object? sender, RoutedEventArgs e) => Canvas?.ZoomBy(1 / EstateCanvas.Step);

    void OnRecentre(object? sender, RoutedEventArgs e) => Canvas?.Recentre();
}
