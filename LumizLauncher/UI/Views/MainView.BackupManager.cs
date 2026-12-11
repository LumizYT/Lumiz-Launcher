using System.Windows;
using LumizLauncher.Modules.BackupManager.Views;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void BackupManager_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(new BackupManagerView());
        ClosePanel();
    }
}
