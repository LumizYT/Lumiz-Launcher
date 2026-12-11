
using System.Windows;
using LumizLauncher.Core.Services;
using LumizLauncher.Modules.GamingHub;
using LumizLauncher.Infrastructure.Windows;

namespace LumizLauncher;

public partial class App : Application
{
    public ModuleManager ModuleManager { get; } = new();

   public SystemTrayService? SystemTray => _systemTray;

private SystemTrayService? _systemTray;

    public bool IsExiting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ModuleManager.RegisterModule(new GamingHubModule());

        MainWindow = new MainWindow();

        _systemTray = new SystemTrayService();

        if (e.Args.Contains("--background"))
{
    MainWindow.Hide();
}
else
{
    MainWindow.Show();
}

    }

    public void ExitApplication()
    {
        IsExiting = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _systemTray?.Dispose();
        base.OnExit(e);
    }
}
