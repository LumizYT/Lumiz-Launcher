using System.Windows;
using LumizLauncher.Modules.FileManager.Views;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void FileManager_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(new FileManagerView());
        ClosePanel();
    }
}
