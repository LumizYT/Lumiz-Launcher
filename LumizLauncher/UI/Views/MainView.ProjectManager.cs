using System.Windows;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void ProjectManager_Click(object sender, RoutedEventArgs e)
    {
        _navigation.TryNavigate("project-manager");
        ClosePanel();
    }
}
