using System.Windows;
using LumizLauncher.Modules.Toolbox.Views;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void Toolbox_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(new ToolboxView());
        ClosePanel();
    }
}
