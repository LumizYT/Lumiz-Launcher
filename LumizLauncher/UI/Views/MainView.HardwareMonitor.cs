using System.Windows;
using LumizLauncher.Modules.HardwareMonitor.Views;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void HardwareMonitor_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(new HardwareMonitorView());
        ClosePanel();
    }
}
