using System.Diagnostics;
using System.Windows;
using Microsoft.Data.Sqlite;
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
    private SingleInstanceGuard? _singleInstance;

    public bool IsExiting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // L'app vit dans le tray : fermer la fenêtre la masque (MainWindow),
        // seul "Quitter" du tray arrête le processus.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // Désinstallateur autonome (v0.8.0) : double-clic sur
        // LumizLauncher.Uninstall.exe ou LumizLauncher.exe --uninstall.
        // Ni fenêtre principale, ni tray, ni scan, ni verrou
        // d'instance unique : le désinstallateur demande lui-même à
        // l'instance en cours de quitter proprement.
        string? exeFileName = Environment.ProcessPath is { } exePath
            ? System.IO.Path.GetFileName(exePath)
            : null;
        if (UninstallPlan.IsUninstallLaunch(e.Args, exeFileName))
        {
            int exitCode = UninstallService.Run(e.Args);
            Shutdown(exitCode);
            return;
        }

        // Instance unique (v0.8.0, bug signalé par Liam le 2026-12-20 :
        // chaque lancement créait une nouvelle instance et un nouvel
        // icône tray). Le verrou est pris avant toute création de
        // fenêtre, de tray ou de scan : un second lancement ramène la
        // fenêtre existante au premier plan puis quitte, un lancement
        // --background en double quitte en silence sans faire surgir
        // la fenêtre.
        bool backgroundLaunch = AutostartCommand.IsBackgroundLaunch(e.Args);
        bool handoverLaunch = SingleInstancePolicy.IsHandoverLaunch(e.Args);
        _singleInstance = SingleInstanceGuard.TryAcquire(handoverLaunch);
        var decision = SingleInstancePolicy.Decide(
            _singleInstance.IsPrimary, backgroundLaunch, handoverLaunch);
        if (decision != LaunchDecision.StartAsPrimary)
        {
            if (decision == LaunchDecision.SignalExistingAndExit)
                SingleInstanceGuard.SignalExistingInstanceToShowWindow();
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown();
            return;
        }
        _singleInstance.StartListening(
            onShowWindowRequested: SingleInstanceGuard.BringMainWindowToFront,
            onQuitRequested: ExitApplication);

        ModuleManager.RegisterModule(new GamingHubModule());

        MainWindow = new MainWindow();
        _systemTray = new SystemTrayService();

        StartBackgroundServices();

        if (backgroundLaunch)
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

    /// <summary>
    /// Réinitialisation de l'app (bouton Paramètres, v0.7.2, après
    /// confirmation de Liam) : l'ancien dossier de données est renommé
    /// en sauvegarde datée (jamais supprimé), un dossier vide est
    /// recréé, puis le processus redémarre comme à l'installation.
    /// Les clés IGDB/SteamGridDB en user secrets, hors du dossier,
    /// restent intactes.
    ///
    /// Ordre des verrous, important : surveillance arrêtée et attendue
    /// (plus aucune écriture en base), pools SQLite vidés à chaque
    /// tentative de renommage (lumiz.db/-wal/-shm fermés), tray fermé
    /// avant la relance (pas d'icône fantôme ni de double instance).
    /// Les sauvegardes différées de l'interface (notes/projets,
    /// minuteurs du thread UI) ne peuvent pas se déclencher pendant
    /// l'opération, qui bloque ce même thread jusqu'à l'arrêt.
    /// En cas d'échec du renommage, l'ancien dossier est intact,
    /// l'arrière-plan est relancé et l'exception remonte à l'appelant.
    /// </summary>
    public void ResetApplicationAndRestart()
    {
        string dataDirectory = LumizDatabase.DefaultRootDirectory;
        string? exePath = Environment.ProcessPath;

        IsExiting = true;
        _backgroundWatch?.StopAndWait(TimeSpan.FromSeconds(10));
        _backgroundWatch?.Dispose();
        _backgroundWatch = null;

        try
        {
            AppResetService.TryReset(
                userConfirmed: true,
                dataDirectory,
                releaseLocks: SqliteConnection.ClearAllPools);
        }
        catch
        {
            // Renommage impossible : rien n'a été perdu, on relance
            // l'arrière-plan sur les données actuelles et on signale.
            IsExiting = false;
            StartBackgroundServices();
            throw;
        }

        // Tray fermé avant de relancer : la nouvelle instance créera le
        // sien, pas d'icône fantôme ni de double tray.
        _systemTray?.Dispose();
        _systemTray = null;

        // Verrou d'instance unique libéré avant la relance (v0.8.0) :
        // sinon la nouvelle instance croirait qu'une instance tourne
        // déjà, lui signalerait de s'afficher et quitterait — et
        // l'ancienne quitterait aussi, plus aucune fenêtre. La relance
        // porte en plus l'argument de passage de relais, qui lui fait
        // attendre la libération du verrou en cas de course.
        _singleInstance?.Dispose();
        _singleInstance = null;

        if (!string.IsNullOrWhiteSpace(exePath))
            Process.Start(AppResetService.BuildRestartStartInfo(exePath));
        Shutdown();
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
        // Libère le verrou d'instance unique : le prochain lancement
        // pourra devenir l'instance principale (thread UI, comme à la
        // prise du verrou dans OnStartup).
        _singleInstance?.Dispose();
        _singleInstance = null;
        base.OnExit(e);
    }
}
