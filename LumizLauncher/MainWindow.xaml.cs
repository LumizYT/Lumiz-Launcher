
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
        RefreshDisplayName();
        // Nom personnalisé changé par terminal pendant que l'app
        // vit dans le tray : relu à chaque réaffichage, sans exiger
        // un vrai redémarrage (fermer la fenêtre ne quitte pas).
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) RefreshDisplayName();
        };
        Closing += MainWindow_Closing;
    }

    private void RefreshDisplayName() =>
        Title = DisplayNameService.Load(
            AppIdentity.DefaultDataDirectory);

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
