using System.Windows;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void NetworkMonitor_Click(object sender, RoutedEventArgs e)
    {
        _navigation.TryNavigate("network-monitor");
        ClosePanel();
    }
}
