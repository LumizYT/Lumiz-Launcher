
using System.ComponentModel;
using System.Windows;
using LumizLauncher.Core.Services;

namespace LumizLauncher;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        // Titre selon la saveur et, en public, le nom personnalisé
        // (--set-display-name). Liam : Lumiz Launcher, inchangé.
        Title = DisplayNameService.Load(
            AppIdentity.DefaultDataDirectory);
        Closing += MainWindow_Closing;
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        var app = (App)Application.Current;

        if (!app.IsExiting)
        {
            e.Cancel = true;
            Hide();
        }
    }
}
