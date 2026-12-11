using System.Windows;
using LumizLauncher.Modules.NetworkMonitor.Views;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void NetworkMonitor_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(new NetworkMonitorView());
        ClosePanel();
    }
}
