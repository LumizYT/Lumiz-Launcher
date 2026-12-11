
using System.ComponentModel;
using System.Windows;

namespace LumizLauncher;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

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
