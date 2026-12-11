using System.Windows;
using LumizLauncher.Modules.SystemCleaner.Views;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void SystemCleaner_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(new SystemCleanerView());
        ClosePanel();
    }
}
