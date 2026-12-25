using System.Windows;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void BackupManager_Click(object sender, RoutedEventArgs e)
    {
        _navigation.TryNavigate("backup-manager");
        ClosePanel();
    }
}
