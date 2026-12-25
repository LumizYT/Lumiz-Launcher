using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using LumizLauncher.Core.Data;
using LumizLauncher.Core.Services;
using LumizLauncher.Infrastructure.Windows;
using LumizLauncher.Modules.GamingHub;
using LumizLauncher.Modules.GamingHub.Services;
using LumizLauncher.Modules.GamingHub.Services.Metadata;
using LumizLauncher.UI.Dialogs;

namespace LumizLauncher;

public partial class App : Application
{
    public ModuleManager ModuleManager { get; } = new();

    public SystemTrayService? SystemTray => _systemTray;

    /// <summary>Surveillance des nouveaux jeux (null si le démarrage d'arrière-plan a échoué).</summary>
    public BackgroundGameWatchService? BackgroundWatch => _backgroundWatch;

    private string? _startupResetError;
    private SystemTrayService? _systemTray;
    private BackgroundGameWatchService? _backgroundWatch;
    private SingleInstanceGuard? _singleInstance;

    public bool IsExiting { get; private set; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(
        string appId);

    protected override void OnStartup(StartupEventArgs e)
    {
        // Filet de sécurité démarrage (v0.9.7) : un échec de
        // lancement ne doit plus être silencieux (bug v0.9.6 :
        // double-clic, rien ne s'ouvre, aucun message). Toute
        // exception non gérée est journalisée dans le dossier de
        // données (startup-error.log) et affichée en dialogue propre.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            WriteStartupErrorLog(args.ExceptionObject as Exception);

        // Identité barre des tâches stable : sans AppUserModelID,
        // Windows peut regrouper/afficher l'icône de façon
        // incohérente selon le raccourci ou le cache d'icônes.
        try
        {
            SetCurrentProcessExplicitAppUserModelID(
#if PUBLIC_LAUNCHER
                "Launcher.App");
#else
                "LaboratoireLumiz.LumizLauncher");
#endif
        }
        catch { /* icône fenêtre/tray explicites restent le repli */ }

        base.OnStartup(e);

        // L'app vit dans le tray : fermer la fenêtre la masque (MainWindow),
        // seul "Quitter" du tray arrête le processus.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // Nom d'affichage personnalisable (v0.9.0, saveur publique) :
        //   Launcher.exe --set-display-name "Mon Nom"
        //   Launcher.exe --reset-display-name
        //   Launcher.exe --get-display-name
        // Traité avant l'instance unique : la commande écrit le nom
        // puis quitte, même si l'app tourne déjà (effet au prochain
        // démarrage). Saveur Liam : identité inchangée, commande
        // refusée explicitement, rien n'est écrit.
        var displayNameCommand = DisplayNameService.Parse(e.Args);
        if (displayNameCommand.Action != DisplayNameService.CliAction.None)
        {
            Shutdown(HandleDisplayNameCommand(displayNameCommand));
            return;
        }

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
#if PUBLIC_LAUNCHER
            // Installation classique v0.9.2 : Uninstaller.exe (à côté
            // de Launcher.exe) gère raccourcis, entrée « Applications
            // installées », autostart et choix des données. Le plan
            // interne ci-dessous ne sert que s'il est absent.
            string? installDirectory = Environment.ProcessPath is { } processPath
                ? System.IO.Path.GetDirectoryName(processPath)
                : null;
            string publicUninstaller = installDirectory is null
                ? string.Empty
                : System.IO.Path.Combine(
                    installDirectory, UninstallPlan.UninstallerFileName);
            if (System.IO.File.Exists(publicUninstaller))
            {
                Process.Start(new ProcessStartInfo(publicUninstaller)
                {
                    UseShellExecute = true,
                    WorkingDirectory = installDirectory!
                });
                Shutdown(0);
                return;
            }
#endif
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

        // Réinitialisation en attente (v0.9.0) : appliquée ICI, avant
        // la fenêtre, le tray, la base et tout scan. L'ancien
        // processus a quitté, plus aucun verrou de l'app (jaquettes
        // WPF, pools SQLite, tâches de fond) ne bloque le renommage
        // du dossier de données en sauvegarde datée. Cause racine de
        // l'erreur de l'ancien bouton : voir AppResetService.
        try
        {
            AppResetService.ApplyPendingReset(
                LumizDatabase.DefaultRootDirectory);
        }
        catch (Exception ex)
        {
            _startupResetError =
                "La réinitialisation n'a pas pu se faire, tes données " +
                "actuelles sont intactes. Tu peux réessayer depuis " +
                "Paramètres > Réinitialiser l'app.\n\n" + ex.Message;
        }

        ModuleManager.RegisterModule(new GamingHubModule());

        try
        {
            MainWindow = new MainWindow();
            _systemTray = new SystemTrayService();

            StartBackgroundServices();

            if (backgroundLaunch)
                MainWindow.Hide();
            else
                MainWindow.Show();
        }
        catch (Exception ex)
        {
            // Échec de démarrage (ex. DLL native absente, base
            // illisible) : journal + dialogue propre, jamais un
            // double-clic sans aucun retour (v0.9.7).
            WriteStartupErrorLog(ex);
            AppDialog.ShowError(
                null, "Le démarrage a échoué",
                "L'application n'a pas pu démarrer.\n\n" + ex.Message +
                "\n\nLe détail a été écrit dans startup-error.log, " +
                "dans le dossier de données de l'application.");
            Shutdown(1);
            return;
        }

        if (_startupResetError is not null)
        {
            AppDialog.ShowError(
                backgroundLaunch ? null : MainWindow,
                AppResetService.ConfirmationTitle, _startupResetError);
            _startupResetError = null;
        }

#if PUBLIC_LAUNCHER
        // File locale des rapports de bug (saveur publique) : envoi
        // différé en arrière-plan, jamais bloquant pour le démarrage.
        _ = Task.Run(async () =>
        {
            try
            {
                string version = Assembly.GetExecutingAssembly()
                    .GetName().Version?.ToString(3) ?? "0.9.0";
                string? endpoint = Assembly.GetExecutingAssembly()
                    .GetCustomAttributes<AssemblyMetadataAttribute>()
                    .FirstOrDefault(a => a.Key == "BugReportEndpoint")?.Value;
                await new BugReportService(
                        LumizDatabase.DefaultRootDirectory, version)
                    .FlushQueueAsync(endpoint);
            }
            catch (Exception)
            {
                // Hors ligne / endpoint absent : la file reste locale.
            }
        });
#endif
    }

    /// <summary>
    /// Exception UI non gérée : journalisée et affichée, l'app ne
    /// disparaît plus en silence (v0.9.7). Pendant le démarrage,
    /// l'échec est fatal proprement ; après, on laisse l'app vivre.
    /// </summary>
    private void OnDispatcherUnhandledException(
        object sender,
        System.Windows.Threading.DispatcherUnhandledExceptionEventArgs args)
    {
        WriteStartupErrorLog(args.Exception);
        args.Handled = true;
        AppDialog.ShowError(
            MainWindow is { IsVisible: true } ? MainWindow : null,
            "Une erreur est survenue",
            args.Exception.Message +
            "\n\nLe détail a été écrit dans startup-error.log, " +
            "dans le dossier de données de l'application.");
        if (MainWindow is null || !MainWindow.IsVisible)
            Shutdown(1);
    }

    /// <summary>
    /// Journal d'erreur de démarrage dans le dossier de données.
    /// Ne doit jamais lever : c'est le dernier recours.
    /// </summary>
    private static void WriteStartupErrorLog(Exception? exception)
    {
        if (exception is null) return;
        try
        {
            string directory = LumizDatabase.DefaultRootDirectory;
            System.IO.Directory.CreateDirectory(directory);
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(directory, "startup-error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] " +
                exception + Environment.NewLine + Environment.NewLine);
        }
        catch (Exception)
        {
            // Dossier de données inaccessible : rien d'autre à faire.
        }
    }

    /// <summary>
    /// Commande terminal du nom d'affichage. Retourne le code de
    /// sortie du processus (0 = ok, 2 = usage/nom invalide,
    /// 3 = saveur Liam, identité non personnalisable).
    /// </summary>
    private static int HandleDisplayNameCommand(
        DisplayNameService.CliCommand command)
    {
#if PUBLIC_LAUNCHER
        string dataDirectory = LumizDatabase.DefaultRootDirectory;
        try
        {
            switch (command.Action)
            {
                case DisplayNameService.CliAction.Set:
                    string saved = DisplayNameService.Save(
                        dataDirectory, command.Name!);
                    WriteToTerminal(
                        $"Nom d'affichage enregistré : {saved} " +
                        "(visible au prochain démarrage).");
                    return 0;
                case DisplayNameService.CliAction.Reset:
                    DisplayNameService.Reset(dataDirectory);
                    WriteToTerminal(
                        "Nom d'affichage réinitialisé : " +
                        AppIdentity.DefaultDisplayName + ".");
                    return 0;
                case DisplayNameService.CliAction.Get:
                    WriteToTerminal(DisplayNameService.Load(dataDirectory));
                    return 0;
                default:
                    WriteToTerminal(command.Error ??
                        "Usage : Launcher.exe --set-display-name \"Mon Nom\"");
                    return 2;
            }
        }
        catch (Exception ex)
        {
            WriteToTerminal("Erreur : " + ex.Message);
            return 2;
        }
#else
        WriteToTerminal(
            "Le nom d'affichage n'est pas personnalisable dans cette " +
            "version : identité Laboratoire Lumiz / Lumiz Launcher " +
            "inchangée.");
        return 3;
#endif
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int processId);

    /// <summary>
    /// Écrit dans le terminal parent quand l'exe (WinExe) est lancé
    /// depuis une console ; sans console, ne fait rien (le code de
    /// sortie reste le signal).
    /// </summary>
    private static void WriteToTerminal(string message)
    {
        try
        {
            if (!AttachConsole(-1))
                return;
            // WinExe : Console.Out est figé avant AttachConsole et
            // n'écrit nulle part (bug « la commande ne dit rien »,
            // 2026-12-24). Rouvrir la sortie standard du terminal
            // parent via CONOUT$ avant d'écrire.
            using var stream = new System.IO.FileStream(
                "CONOUT$", System.IO.FileMode.Open,
                System.IO.FileAccess.Write);
            using var writer = new System.IO.StreamWriter(stream)
            {
                AutoFlush = true
            };
            writer.WriteLine(message);
        }
        catch (Exception)
        {
            // Pas de terminal parent : rien à afficher.
        }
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
    /// v0.9.0 : le renommage n'a plus lieu ici. Ce processus tient des
    /// verrous que rien ne libérait complètement (jaquettes WPF sur
    /// fichiers Covers, tâches de scan/réparation écrivant base et
    /// couvertures, pools SQLite rouverts entre les retries) :
    /// Directory.Move échouait, c'était l'erreur du bouton. On pose
    /// un marqueur et on relance ; la nouvelle instance renomme
    /// avant d'ouvrir quoi que ce soit, ancien processus quitté.
    /// Les sauvegardes différées de l'interface (notes/projets,
    /// minuteurs du thread UI) ne peuvent pas se déclencher pendant
    /// l'opération, qui bloque ce même thread jusqu'à l'arrêt.
    /// En cas d'échec de pose du marqueur, rien n'a bougé,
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
            // v0.9.0 : plus aucun renommage depuis ce processus (il
            // tient les verrous jaquettes/base/tâches de fond, cause
            // de l'erreur). Marqueur posé à côté des données, puis
            // relance : la nouvelle instance renommera l'ancien
            // dossier en sauvegarde datée avant tout démarrage.
            // Les clés user secrets, hors du dossier, sont intactes.
            AppResetService.RequestResetOnRestart(dataDirectory);
        }
        catch
        {
            IsExiting = false;
            StartBackgroundServices();
            throw;
        }

        // Tray fermé avant de relancer : pas d'icône fantôme.
        _systemTray?.Dispose();
        _systemTray = null;

        // Verrou d'instance unique libéré avant la relance, argument
        // de passage de relais en plus (v0.8.0).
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
