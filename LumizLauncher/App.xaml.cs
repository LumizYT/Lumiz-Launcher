using System.Windows;
using LumizLauncher.Core.Data;
using LumizLauncher.Core.Services;
using LumizLauncher.Infrastructure.Windows;
using LumizLauncher.Modules.GamingHub;
using LumizLauncher.Modules.GamingHub.Services;
using LumizLauncher.Modules.GamingHub.Services.Metadata;

namespace LumizLauncher;

public partial class App : Application
{
    public ModuleManager ModuleManager { get; } = new();

    public SystemTrayService? SystemTray => _systemTray;

    /// <summary>Surveillance des nouveaux jeux (null si le démarrage d'arrière-plan a échoué).</summary>
    public BackgroundGameWatchService? BackgroundWatch => _backgroundWatch;

    private SystemTrayService? _systemTray;
    private BackgroundGameWatchService? _backgroundWatch;

    public bool IsExiting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // L'app vit dans le tray : fermer la fenêtre la masque (MainWindow),
        // seul "Quitter" du tray arrête le processus.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        ModuleManager.RegisterModule(new GamingHubModule());

        MainWindow = new MainWindow();
        _systemTray = new SystemTrayService();

        StartBackgroundServices();

        if (AutostartCommand.IsBackgroundLaunch(e.Args))
            MainWindow.Hide();
        else
            MainWindow.Show();
    }

    /// <summary>
    /// Démarre l'arrière-plan sobre : préférence de démarrage Windows
    /// reflétée dans la clé Run HKCU (uniquement après le premier scan)
    /// et surveillance des nouveaux jeux toutes les 30 minutes.
    /// Un échec ici ne doit jamais empêcher l'app de démarrer.
    /// </summary>
    private void StartBackgroundServices()
    {
        try
        {
            var database = LumizDatabase.Shared;
            // Bibliothèque déjà remplie sous une version précédente :
            // le premier enregistrement a déjà eu lieu.
            BackgroundPreferences.EnsureFirstScanFlagForExistingLibrary(database);
            AutostartService.ApplyPreference(database);

            if (_systemTray is null) return;
            _backgroundWatch = new BackgroundGameWatchService(
                database,
                new ApplicationDiscoveryService(),
                GameMetadataServices.CreateRecognitionService(),
                new TrayNotificationSink(database, _systemTray));
            // La boucle tourne mais ne découvre rien avant le premier scan
            // (garde dans CheckOnceAsync) ; elle prend le relais dès que
            // le premier enregistrement est terminé, sans redémarrage.
            _backgroundWatch.Start();
        }
        catch (Exception)
        {
            // Arrière-plan indisponible : l'app reste pleinement utilisable.
            _backgroundWatch = null;
        }
    }

    /// <summary>
    /// Appelé par le Gaming Hub après un scan manuel réussi : marque le
    /// premier enregistrement, active le démarrage avec Windows si la
    /// préférence l'autorise, la surveillance prend le relais immédiatement.
    /// </summary>
    public void OnGameScanCompleted()
    {
        try
        {
            var database = LumizDatabase.Shared;
            BackgroundPreferences.MarkFirstGameScanCompleted(database);
            AutostartService.ApplyPreference(database);
            // Surveillance effective tout de suite, pas au prochain tick.
            _backgroundWatch?.NotifySettingsChanged(checkNow: true);
        }
        catch (Exception)
        {
            // Ne jamais faire échouer un scan réussi pour l'arrière-plan.
        }
    }

    public void ExitApplication()
    {
        IsExiting = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _backgroundWatch?.Dispose();
        _systemTray?.Dispose();
        base.OnExit(e);
    }
}
