using System.Windows;
using LumizLauncher.Modules.GameTracker.Views;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void GameTracker_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(new GameTrackerView());
        ClosePanel();
    }
}
