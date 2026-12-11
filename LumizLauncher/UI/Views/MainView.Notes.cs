using System.Windows;
using LumizLauncher.Modules.Notes.Views;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    private void Notes_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(new NotesView());
        ClosePanel();
    }
}
