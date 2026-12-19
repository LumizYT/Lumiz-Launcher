using System.Windows;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void GameTracker_Click(object sender, RoutedEventArgs e)
    {
        _navigation.TryNavigate("game-tracker");
        ClosePanel();
    }
}
