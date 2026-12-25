using System.Windows;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void Notes_Click(object sender, RoutedEventArgs e)
    {
        _navigation.TryNavigate("notes");
        ClosePanel();
    }
}
