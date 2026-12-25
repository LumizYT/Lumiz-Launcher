using System.Windows;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void Toolbox_Click(object sender, RoutedEventArgs e)
    {
        _navigation.TryNavigate("toolbox");
        ClosePanel();
    }
}
