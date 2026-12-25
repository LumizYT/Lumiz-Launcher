using System.Windows;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void FileManager_Click(object sender, RoutedEventArgs e)
    {
        _navigation.TryNavigate("file-manager");
        ClosePanel();
    }
}
