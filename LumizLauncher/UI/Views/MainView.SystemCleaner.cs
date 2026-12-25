using System.Windows;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void SystemCleaner_Click(object sender, RoutedEventArgs e)
    {
        _navigation.TryNavigate("system-cleaner");
        ClosePanel();
    }
}
