using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using Microsoft.Extensions.Configuration.UserSecrets;
using Microsoft.Win32;
using LumizLauncher.Core.Data;
using LumizLauncher.Core.Services;
using LumizLauncher.UI.Uninstall;
using LumizLauncher.UI.Dialogs;

namespace LumizLauncher.Infrastructure.Windows;

/// <summary>Résultat d'une désinstallation exécutée.</summary>
public sealed record UninstallResult(
    bool Success, bool DataDeleted, IReadOnlyList<string> Failures);

/// <summary>
/// Désinstallateur autonome (v0.8.0, demande de Liam) : mode
/// LumizLauncher.exe --uninstall de l'exécutable principal. Le
/// LumizLauncher.Uninstall.exe livré dans le zip est un petit projet
/// console séparé sans WPF (dossier LumizLauncher.Uninstall) qui
/// applique le même plan pur ; la première version livrée était une
/// copie complète de cet exécutable (163 Mo), zip trop gros.
///
/// Décision de Liam : aucune intégration registre « Programmes et
/// fonctionnalités » pour l'instant, elle viendra seulement quand il
/// validera l'app terminée à 100 %. Ce service n'écrit donc jamais
/// dans la clé registre Uninstall ; le seul accès registre est le
/// retrait de notre valeur de démarrage automatique (clé Run HKCU),
/// uniquement si elle pointe sur notre exécutable.
///
/// Déroulement : confirmation en français avec choix garder/supprimer
/// les données, puis copie de l'exécutable dans un dossier temporaire
/// (un programme ne peut pas se supprimer lui-même en cours
/// d'exécution) qui ferme l'app proprement via l'événement d'instance
/// unique, retire autostart et raccourcis, supprime les données si
/// Liam l'a choisi, puis les fichiers de l'app. Les jeux et projets
/// de Liam ne sont jamais touchés.
/// </summary>
public static class UninstallService
{
    /// <summary>
    /// Point d'entrée du mode désinstallation, appelé par App avant
    /// tout démarrage normal (ni fenêtre principale, ni tray, ni scan,
    /// ni prise du verrou d'instance unique). Retourne le code de
    /// sortie du processus.
    /// </summary>
    public static int Run(string[] args)
    {
        try
        {
            return UninstallPlan.IsStagedLaunch(args)
                ? RunStaged(args)
                : RunWithConfirmation();
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(null,
                $"Désinstaller {AppIdentity.DefaultDisplayName}",
                "La désinstallation n'a pas pu se faire.\n\n" + ex.Message);
            return 1;
        }
    }

    /// <summary>
    /// Première phase, depuis le dossier d'installation : vérifications
    /// de sécurité, confirmation de Liam, puis relance depuis une
    /// copie temporaire qui fera les suppressions.
    /// </summary>
    private static int RunWithConfirmation()
    {
        string? exePath = Environment.ProcessPath;
        string installDirectory = Path.GetDirectoryName(exePath ?? string.Empty)
            ?? string.Empty;
        var paths = CurrentPaths(installDirectory);
        ValidateSafeInstallDirectory(paths);

        var shortcuts = FindOurShortcuts(paths);
        var backups = FindDataBackups(paths);
        string message = UninstallPlan.BuildConfirmationMessage(
            paths, shortcuts.Count, backups.Count);

        var window = new UninstallWindow(message);
        window.ShowDialog();
        if (window.DeleteDataChoice is not bool deleteData)
            return 0; // Annulé : rien n'a été touché.

        try
        {
            return StageAndRun(paths.InstallDirectory, deleteData);
        }
        catch (Exception)
        {
            // Copie temporaire impossible (antivirus, dossier temp
            // bloqué…) : exécution sur place, l'exécutable en cours
            // sera supprimé juste après sa fermeture.
            var result = Execute(paths, deleteData, AskRetryManualClose);
            ShowFinalMessage(result, paths);
            return result.Success ? 0 : 1;
        }
    }

    /// <summary>
    /// Seconde phase, depuis la copie temporaire : Liam a déjà
    /// confirmé, on exécute le plan puis on programme la suppression
    /// de la copie temporaire elle-même.
    /// </summary>
    private static int RunStaged(string[] args)
    {
        string installDirectory = UninstallPlan.ParseInstallDirectory(args)
            ?? throw new InvalidOperationException(
                "Dossier d'installation manquant pour la désinstallation.");
        bool deleteData = UninstallPlan.ParseDeleteDataChoice(args)
            ?? throw new InvalidOperationException(
                "Choix sur les données manquant pour la désinstallation.");

        var paths = CurrentPaths(installDirectory);
        ValidateSafeInstallDirectory(paths);

        var result = Execute(paths, deleteData, AskRetryManualClose);
        ShowFinalMessage(result, paths);
        ScheduleSelfDelete();
        return result.Success ? 0 : 1;
    }

    /// <summary>Chemins réels de cette machine pour le plan.</summary>
    public static UninstallPaths CurrentPaths(string installDirectory)
    {
        string userSecretsId = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<UserSecretsIdAttribute>()?.UserSecretsId
            ?? string.Empty;
        string userSecretsDirectory = string.IsNullOrEmpty(userSecretsId)
            ? string.Empty
            : Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.ApplicationData),
                "Microsoft", "UserSecrets", userSecretsId);

        return new UninstallPaths(
            InstallDirectory: installDirectory,
            DataDirectory: LumizDatabase.DefaultRootDirectory,
            UserSecretsDirectory: userSecretsDirectory,
            DesktopDirectory: Environment.GetFolderPath(
                Environment.SpecialFolder.DesktopDirectory),
            StartMenuProgramsDirectory: Environment.GetFolderPath(
                Environment.SpecialFolder.Programs));
    }

    /// <summary>
    /// Refuse les situations dangereuses avant toute suppression :
    /// dossier d'installation confondu avec un dossier système ou
    /// personnel (Bureau, Documents, profil…), ou dossier ne
    /// contenant pas l'exécutable principal (désinstallateur copié
    /// seul ailleurs : on ne supprime pas un dossier au hasard).
    /// </summary>
    private static void ValidateSafeInstallDirectory(UninstallPaths paths)
    {
        string install = UninstallPlan.ValidateInstallDirectory(
            paths.InstallDirectory, paths.DataDirectory);

        string[] protectedDirectories =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads")
        ];
        if (protectedDirectories.Any(dir =>
                !string.IsNullOrEmpty(dir) &&
                string.Equals(install,
                    Path.GetFullPath(dir).TrimEnd(
                        Path.DirectorySeparatorChar,
                        Path.AltDirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException(
                $"L'application semble installée directement dans « {install} », " +
                "un dossier personnel ou système : désinstallation refusée " +
                "par sécurité pour ne rien supprimer d'autre. Déplace " +
                $"{UninstallPlan.MainExecutableFileName} et {UninstallPlan.UninstallerFileName} dans un " +
                "dossier dédié, puis relance le désinstallateur.");

        if (!File.Exists(Path.Combine(install,
                UninstallPlan.MainExecutableFileName)))
            throw new InvalidOperationException(
                $"{UninstallPlan.MainExecutableFileName} est introuvable dans « {install} ». " +
                "Lance le désinstallateur depuis le dossier de " +
                $"l'application (ou {UninstallPlan.MainExecutableFileName} --uninstall).");
    }

    /// <summary>
    /// Raccourcis Bureau / menu Démarrer portant notre nom ET pointant
    /// réellement sur notre exécutable.
    /// </summary>
    private static List<string> FindOurShortcuts(UninstallPaths paths)
    {
        string exePath = Path.Combine(paths.InstallDirectory,
            UninstallPlan.MainExecutableFileName);
        var found = new List<string>();
        foreach (string directory in new[]
                 { paths.DesktopDirectory, paths.StartMenuProgramsDirectory })
        {
            if (string.IsNullOrEmpty(directory)) continue;
            foreach (string name in UninstallPlan.ShortcutFileNames)
            {
                string candidate = Path.Combine(directory, name);
                try
                {
                    if (File.Exists(candidate) &&
                        UninstallPlan.ShortcutPointsToExecutable(
                            File.ReadAllBytes(candidate), exePath))
                        found.Add(candidate);
                }
                catch (Exception)
                {
                    // Raccourci illisible : on le laisse, il ne bloque rien.
                }
            }
        }
        return found;
    }

    /// <summary>Sauvegardes datées de réinitialisation, sœurs du dossier de données.</summary>
    private static List<string> FindDataBackups(UninstallPaths paths)
    {
        var found = new List<string>();
        string? parent = Path.GetDirectoryName(paths.DataDirectory);
        if (parent is null || !Directory.Exists(parent)) return found;
        foreach (string directory in Directory.EnumerateDirectories(parent))
        {
            if (UninstallPlan.IsDataBackupDirectory(directory, paths.DataDirectory))
                found.Add(directory);
        }
        return found;
    }

    /// <summary>
    /// Copie l'exécutable en cours dans un dossier temporaire et le
    /// relance en mode confirmé : si la copie ne démarre pas,
    /// l'exception remonte et rien n'a encore été supprimé (repli
    /// sur place possible). L'original se termine tout de suite sans
    /// attendre : s'il attendait, la copie temporaire le compterait
    /// comme « app en cours » et ne pourrait pas supprimer son
    /// fichier verrouillé. Le bilan est affiché par la copie.
    /// </summary>
    private static int StageAndRun(string installDirectory, bool deleteData)
    {
        string exePath = Environment.ProcessPath
            ?? throw new InvalidOperationException(
                "Chemin de l'exécutable introuvable.");
        string stagingDirectory = Path.Combine(Path.GetTempPath(),
            AppIdentity.AssemblyBaseName + "-Uninstall-" +
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingDirectory);
        string stagedExe = Path.Combine(stagingDirectory,
            UninstallPlan.UninstallerFileName);
        File.Copy(exePath, stagedExe);

        var startInfo = new ProcessStartInfo
        {
            FileName = stagedExe,
            WorkingDirectory = stagingDirectory,
            UseShellExecute = false
        };
        foreach (string arg in UninstallPlan.BuildStagedArguments(
                     installDirectory, deleteData))
            startInfo.ArgumentList.Add(arg);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException(
                "La copie temporaire du désinstallateur n'a pas démarré.");
        return 0;
    }

    /// <summary>
    /// Exécute le plan dans l'ordre, en collectant les échecs sans
    /// jamais s'arrêter au premier : le bilan final dit exactement ce
    /// qui a été supprimé et ce qui reste.
    /// </summary>
    private static UninstallResult Execute(
        UninstallPaths paths, bool deleteData, Func<bool> askRetryManualClose)
    {
        var failures = new List<string>();
        var steps = UninstallPlan.Build(paths, deleteData,
            FindOurShortcuts(paths), FindDataBackups(paths));

        foreach (var step in steps)
        {
            try
            {
                switch (step.Kind)
                {
                    case UninstallStepKind.StopRunningApp:
                        if (!StopRunningApp(paths.InstallDirectory,
                                askRetryManualClose))
                            failures.Add(
                                $"{AppIdentity.DefaultDisplayName} tourne toujours : ferme-le " +
                                $"via l'icône tray (« Quitter {AppIdentity.DefaultDisplayName} ») " +
                                "puis relance le désinstallateur.");
                        break;
                    case UninstallStepKind.RemoveAutostart:
                        RemoveAutostart(paths.InstallDirectory);
                        break;
                    case UninstallStepKind.RemoveShortcut:
                        DeleteFileWithRetries(step.Path);
                        break;
                    case UninstallStepKind.RemoveDataDirectory:
                    case UninstallStepKind.RemoveDataBackupDirectory:
                    case UninstallStepKind.RemoveUserSecretsDirectory:
                        DeleteDirectoryWithRetries(step.Path);
                        break;
                    case UninstallStepKind.RemoveInstallDirectory:
                        RemoveAppFiles(step.Path, failures);
                        break;
                }
            }
            catch (Exception ex)
            {
                failures.Add($"{step.Description} : {ex.Message}");
            }
        }

        return new UninstallResult(failures.Count == 0, deleteData, failures);
    }

    /// <summary>
    /// Arrêt propre de l'app (fenêtre + tray + surveillance) via
    /// l'événement d'instance unique, attente de la fin des processus
    /// lancés depuis le dossier d'installation. Si une ancienne
    /// version tourne (sans instance unique) ou si l'app ne répond
    /// pas, Liam est invité à la fermer via le tray puis à réessayer.
    /// On ne tue jamais le processus de force.
    /// </summary>
    private static bool StopRunningApp(
        string installDirectory, Func<bool> askRetryManualClose)
    {
        while (true)
        {
            SingleInstanceGuard.SignalExistingInstanceToQuit();
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (DateTime.UtcNow < deadline)
            {
                if (FindRunningAppProcesses(installDirectory).Count == 0)
                    return true;
                Thread.Sleep(250);
            }
            if (FindRunningAppProcesses(installDirectory).Count == 0)
                return true;
            if (!askRetryManualClose())
                return false;
        }
    }

    private static List<Process> FindRunningAppProcesses(string installDirectory)
    {
        var running = new List<Process>();
        int currentPid = Environment.ProcessId;
        // Seule l'app principale compte : un désinstallateur en cours
        // (original qui vient de relancer sa copie temporaire) ne
        // doit pas se bloquer lui-même.
        foreach (var process in Process.GetProcessesByName(
                     AppIdentity.AssemblyBaseName))
        {
            if (process.Id == currentPid) continue;
            try
            {
                string? path = process.MainModule?.FileName;
                if (path is not null &&
                    string.Equals(Path.GetDirectoryName(path),
                        installDirectory,
                        StringComparison.OrdinalIgnoreCase))
                    running.Add(process);
            }
            catch (Exception)
            {
                // Processus inaccessible : on ne peut pas prouver
                // qu'il vient de notre dossier, on ne le bloque pas.
            }
        }
        return running;
    }

    private static bool AskRetryManualClose()
    {
        return AppDialog.Confirm(null,
            $"Désinstaller {AppIdentity.DefaultDisplayName}",
            $"{AppIdentity.DefaultDisplayName} tourne toujours.\n\n" +
            "Ferme-le proprement : clic droit sur son icône dans la zone " +
            $"de notification (près de l'horloge), puis « Quitter " +
            $"{AppIdentity.DefaultDisplayName} ».\n\n" +
            "Clique ensuite sur Continuer pour poursuivre la " +
            "désinstallation, ou Annuler pour tout arrêter sans rien " +
            "supprimer de plus.",
            confirmLabel: "Continuer", cancelLabel: "Annuler",
            danger: true);
    }

    /// <summary>
    /// Retire notre valeur de démarrage automatique, uniquement si
    /// elle pointe sur l'exécutable désinstallé. Aucune autre clé de
    /// registre n'est touchée, en particulier jamais la clé Uninstall
    /// (décision de Liam : pas d'intégration Programmes et
    /// fonctionnalités pour l'instant).
    /// </summary>
    private static void RemoveAutostart(string installDirectory)
    {
        using var key = Registry.CurrentUser.OpenSubKey(
            AutostartCommand.RunKeyPath, writable: true);
        if (key is null) return;
        string? current = key.GetValue(AutostartCommand.ValueName) as string;
        if (UninstallPlan.ShouldRemoveAutostartValue(current, installDirectory))
            key.DeleteValue(AutostartCommand.ValueName,
                throwOnMissingValue: false);
    }

    /// <summary>
    /// Supprime les fichiers connus de l'app dans le dossier
    /// d'installation, puis le dossier seulement s'il est devenu
    /// vide. Tout autre fichier présent est conservé et signalé.
    /// L'exécutable en cours (repli sur place) est programmé pour
    /// suppression juste après sa fermeture.
    /// </summary>
    private static void RemoveAppFiles(string installDirectory,
        List<string> failures)
    {
        string? currentExe = Environment.ProcessPath;
        foreach (string fileName in UninstallPlan.AppFileNames)
        {
            string path = Path.Combine(installDirectory, fileName);
            if (!File.Exists(path)) continue;
            if (string.Equals(path, currentExe,
                    StringComparison.OrdinalIgnoreCase))
            {
                ScheduleDeleteAfterExit(path);
                continue;
            }
            try
            {
                DeleteFileWithRetries(path);
            }
            catch (Exception ex)
            {
                failures.Add($"Suppression de {fileName} : {ex.Message}");
            }
        }

        if (!Directory.Exists(installDirectory)) return;
        if (!Directory.EnumerateFileSystemEntries(installDirectory).Any())
        {
            Directory.Delete(installDirectory);
        }
        else if (!string.Equals(
                     Path.GetDirectoryName(currentExe ?? string.Empty),
                     installDirectory, StringComparison.OrdinalIgnoreCase))
        {
            failures.Add(
                $"Le dossier « {installDirectory} » contient encore des " +
                $"fichiers qui n'appartiennent pas à {AppIdentity.DefaultDisplayName} : ils " +
                "ont été conservés, le dossier n'a pas été supprimé.");
        }
    }

    private static void DeleteFileWithRetries(string path)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return;
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
                return;
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 10) throw;
                Thread.Sleep(300);
            }
        }
    }

    private static void DeleteDirectoryWithRetries(string path)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                if (!Directory.Exists(path)) return;
                foreach (string file in Directory.EnumerateFiles(
                             path, "*", SearchOption.AllDirectories))
                    File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 10) throw;
                Thread.Sleep(300);
            }
        }
    }

    /// <summary>
    /// Programme la suppression de la copie temporaire du
    /// désinstallateur juste après sa fermeture (un exécutable ne
    /// peut pas se supprimer lui-même en cours d'exécution).
    /// </summary>
    private static void ScheduleSelfDelete()
    {
        string? exePath = Environment.ProcessPath;
        if (exePath is not null) ScheduleDeleteAfterExit(exePath);
    }

    private static void ScheduleDeleteAfterExit(string exePath)
    {
        try
        {
            string directory = Path.GetDirectoryName(exePath) ?? string.Empty;
            var startInfo = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments =
                    $"/c timeout /t 2 /nobreak >nul & del /q \"{exePath}\" " +
                    $"& rmdir \"{directory}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(startInfo);
        }
        catch (Exception)
        {
            // Nettoyage temporaire raté : Windows purgera le dossier
            // temporaire, ce n'est pas un échec de désinstallation.
        }
    }

    private static void ShowFinalMessage(UninstallResult result,
        UninstallPaths paths)
    {
        if (result.Success)
        {
            AppDialog.ShowInformation(null,
                $"Désinstaller {AppIdentity.DefaultDisplayName}",
                $"{AppIdentity.DefaultDisplayName} a été désinstallé.\n\n" +
                (result.DataDeleted
                    ? "Tes données, sauvegardes de réinitialisation et clés " +
                      "API ont aussi été supprimées, comme tu l'as choisi."
                    : $"Tes données sont conservées dans :\n{paths.DataDirectory}\n" +
                      "Tu pourras réinstaller plus tard et tout retrouver.") +
                "\n\nTes jeux et tes projets n'ont pas été touchés.");
        }
        else
        {
            AppDialog.ShowWarning(null,
                $"Désinstaller {AppIdentity.DefaultDisplayName}",
                "Désinstallation terminée avec des restes :\n\n• " +
                string.Join("\n• ", result.Failures) +
                "\n\nTes jeux et tes projets n'ont pas été touchés.");
        }
    }
}
