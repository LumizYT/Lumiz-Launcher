using System.Windows;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void HardwareMonitor_Click(object sender, RoutedEventArgs e)
    {
        _navigation.TryNavigate("hardware-monitor");
        ClosePanel();
    }
}
