using System.Windows;
using LumizLauncher.Modules.ProjectManager.Views;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void ProjectManager_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(new ProjectManagerView());
        ClosePanel();
    }
}
