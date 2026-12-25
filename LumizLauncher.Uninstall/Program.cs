using System.Diagnostics;
using System.Text;
using Microsoft.Win32;
using LumizLauncher.Core.Services;

namespace LumizLauncher.Uninstall;

/// <summary>
/// Désinstallateur propre, léger et autonome de Lumiz Launcher
/// (v0.8.0), livré à côté de LumizLauncher.exe dans le zip.
///
/// Projet console séparé sans WPF : la première version livrée était
/// une copie complète de l'exécutable principal self-contained
/// (163 Mo), zip trop gros à héberger. Celui-ci applique le même
/// plan pur <see cref="UninstallPlan"/> que le mode
/// « LumizLauncher.exe --uninstall » et le bouton des Paramètres,
/// qui restent disponibles tels quels.
///
/// Confirmation claire en français (garder mes données / supprimer
/// mes données / annuler), arrêt propre de l'app et du tray via
/// l'événement « quitter » de l'instance unique (jamais tué de
/// force), démarrage automatique retiré seulement s'il pointe sur
/// notre exécutable, raccourcis Bureau/menu Démarrer seulement s'ils
/// portent notre nom et pointent réellement sur notre exécutable,
/// seuls les fichiers connus de l'app supprimés dans le dossier
/// d'installation (le dossier lui-même seulement s'il devient vide),
/// dossiers personnels/système refusés.
///
/// Décision de Liam : AUCUNE écriture dans la clé registre Uninstall
/// ni intégration « Programmes et fonctionnalités » pour l'instant
/// (seulement quand il validera l'app terminée à 100 %). Le seul
/// accès registre est le retrait de notre valeur de la clé Run HKCU.
/// Les jeux et projets de Liam ne sont jamais touchés.
///
/// Lancé depuis le dossier de l'app, il se recopie d'abord dans
/// %TEMP% et se relance de là (pour pouvoir supprimer son propre
/// fichier d'origine), puis la copie temporaire s'efface elle-même.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
            Console.InputEncoding = Encoding.UTF8;
        }
        catch
        {
            // Console particulière : continuer sans.
        }

        try
        {
            return Run(args);
        }
        catch (Exception ex)
        {
            Console.WriteLine();
            Console.WriteLine("La désinstallation n'a pas pu se faire.");
            Console.WriteLine(ex.Message);
            return PauseAndExit(1);
        }
    }

    private static int Run(string[] args)
    {
        string? processPath = Environment.ProcessPath;
        string installDirectory = UninstallPlan.ParseInstallDirectory(args)
            ?? Path.GetDirectoryName(processPath ?? string.Empty)
            ?? string.Empty;
        if (string.IsNullOrWhiteSpace(installDirectory))
            throw new InvalidOperationException(
                "Impossible de déterminer le dossier de Lumiz Launcher. " +
                "Lance le désinstallateur depuis le dossier de l'application.");

        var paths = CurrentPaths(installDirectory);
        ValidateSafeInstallDirectory(paths);

        // Relance depuis %TEMP% pour pouvoir supprimer l'original.
        // L'original se termine tout de suite : s'il attendait, son
        // fichier resterait verrouillé et la copie temporaire ne
        // pourrait pas le supprimer.
        if (UninstallPlan.ShouldRelocateToTemp(
                processPath, paths.InstallDirectory, args))
        {
            try
            {
                return RelocateToTemp(processPath!, paths.InstallDirectory);
            }
            catch (Exception ex)
            {
                // Copie temporaire impossible (antivirus, dossier temp
                // bloqué…) : exécution sur place, l'exécutable en
                // cours sera supprimé juste après sa fermeture.
                Console.WriteLine(
                    "Relance depuis un dossier temporaire impossible " +
                    $"({ex.Message}) : désinstallation sur place.");
                Console.WriteLine();
            }
        }

        return RunWithConfirmation(paths);
    }

    /// <summary>Chemins réels de cette machine pour le plan.</summary>
    private static UninstallPaths CurrentPaths(string installDirectory) => new(
        InstallDirectory: installDirectory,
        DataDirectory: UninstallPlan.DefaultDataDirectory(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData)),
        UserSecretsDirectory: UninstallPlan.DefaultUserSecretsDirectory(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData)),
        DesktopDirectory: Environment.GetFolderPath(
            Environment.SpecialFolder.DesktopDirectory),
        StartMenuProgramsDirectory: Environment.GetFolderPath(
            Environment.SpecialFolder.Programs));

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
        if (UninstallPlan.IsProtectedInstallDirectory(
                install, protectedDirectories))
            throw new InvalidOperationException(
                $"L'application semble installée directement dans « {install} », " +
                "un dossier personnel ou système : désinstallation refusée " +
                "par sécurité pour ne rien supprimer d'autre. Déplace " +
                "LumizLauncher.exe et LumizLauncher.Uninstall.exe dans un " +
                "dossier dédié, puis relance le désinstallateur.");

        if (!File.Exists(Path.Combine(install,
                UninstallPlan.MainExecutableFileName)))
            throw new InvalidOperationException(
                $"LumizLauncher.exe est introuvable dans « {install} ». " +
                "Lance le désinstallateur depuis le dossier de " +
                "l'application (ou LumizLauncher.exe --uninstall).");
    }

    /// <summary>
    /// Copie l'exécutable en cours dans un dossier temporaire et le
    /// relance de là, où se feront confirmation et suppressions.
    /// </summary>
    private static int RelocateToTemp(string processPath, string installDirectory)
    {
        string stagingDirectory = Path.Combine(Path.GetTempPath(),
            "LumizLauncher-Uninstall-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingDirectory);
        string stagedExe = Path.Combine(stagingDirectory,
            UninstallPlan.UninstallerFileName);
        File.Copy(processPath, stagedExe);

        string[] tempArgs = UninstallPlan.BuildTempCopyArguments(
            installDirectory);
        var startInfo = new ProcessStartInfo
        {
            FileName = stagedExe,
            // Chemin Windows : jamais de guillemet dedans, quotage sûr.
            Arguments = $"{tempArgs[0]} \"{tempArgs[1]}\"",
            WorkingDirectory = stagingDirectory,
            UseShellExecute = true
        };

        Console.WriteLine(
            "Relance du désinstallateur depuis un dossier temporaire " +
            "(pour pouvoir supprimer tous les fichiers de l'app)…");
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException(
                "La copie temporaire du désinstallateur n'a pas démarré.");
        return 0;
    }

    /// <summary>
    /// Confirmation en français, puis exécution du plan. Annuler (ou
    /// Entrée sans rien taper) ne supprime rien.
    /// </summary>
    private static int RunWithConfirmation(UninstallPaths paths)
    {
        var shortcuts = FindOurShortcuts(paths);
        var backups = FindDataBackups(paths);

        Console.WriteLine("Désinstaller Lumiz Launcher");
        Console.WriteLine("==========================");
        Console.WriteLine();
        Console.WriteLine(UninstallPlan.BuildConfirmationMessage(
            paths, shortcuts.Count, backups.Count));
        Console.WriteLine();
        Console.WriteLine("Que veux-tu faire ?");
        Console.WriteLine("  1 - Désinstaller en gardant mes données");
        Console.WriteLine("  2 - Désinstaller en supprimant mes données");
        Console.WriteLine("  3 - Annuler (ne rien supprimer)");

        bool? deleteData = AskConfirmation();
        if (deleteData is not bool delete)
        {
            Console.WriteLine();
            Console.WriteLine(
                "Désinstallation annulée, rien n'a été supprimé.");
            int cancelled = PauseAndExit(0);
            ScheduleSelfDeleteIfTempCopy(paths);
            return cancelled;
        }

        Console.WriteLine();
        var failures = Execute(paths, delete);
        Console.WriteLine();
        if (failures.Count == 0)
        {
            Console.WriteLine("Lumiz Launcher a été désinstallé.");
            Console.WriteLine(delete
                ? "Tes données, sauvegardes de réinitialisation et clés " +
                  "API ont aussi été supprimées, comme tu l'as choisi."
                : $"Tes données sont conservées dans :\n{paths.DataDirectory}\n" +
                  "Tu pourras réinstaller plus tard et tout retrouver.");
        }
        else
        {
            Console.WriteLine("Désinstallation terminée avec des restes :");
            foreach (string failure in failures)
                Console.WriteLine($"  - {failure}");
        }
        Console.WriteLine("Tes jeux et tes projets n'ont pas été touchés.");
        int exitCode = PauseAndExit(failures.Count == 0 ? 0 : 1);
        // Après la pause seulement : avant, l'exécutable tourne
        // encore et sa suppression échouerait.
        ScheduleSelfDeleteIfTempCopy(paths);
        return exitCode;
    }

    /// <summary>
    /// Lit le choix 1/2/3. Réponse non reconnue : redemander.
    /// Entrée vide ou fin d'entrée : annuler (réponse sûre).
    /// Retourne null si annulé, sinon vrai = supprimer les données.
    /// </summary>
    private static bool? AskConfirmation()
    {
        while (true)
        {
            Console.Write("Ton choix (1, 2 ou 3) : ");
            switch (UninstallPlan.ParseConfirmationChoice(Console.ReadLine()))
            {
                case UninstallConfirmationChoice.KeepData:
                    return false;
                case UninstallConfirmationChoice.DeleteData:
                    return true;
                case UninstallConfirmationChoice.Cancel:
                    return null;
                default:
                    Console.WriteLine(
                        "Réponse non reconnue : tape 1, 2 ou 3.");
                    break;
            }
        }
    }

    /// <summary>
    /// Exécute le plan dans l'ordre, en collectant les échecs sans
    /// jamais s'arrêter au premier : le bilan final dit exactement ce
    /// qui a été supprimé et ce qui reste.
    /// </summary>
    private static List<string> Execute(UninstallPaths paths, bool deleteData)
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
                        if (!StopRunningApp(paths.InstallDirectory))
                            failures.Add(
                                "Lumiz Launcher tourne toujours : ferme-le " +
                                "via l'icône tray (« Quitter Lumiz Launcher ») " +
                                "puis relance le désinstallateur.");
                        else
                            Console.WriteLine($"  [ok] {step.Description}");
                        break;
                    case UninstallStepKind.RemoveAutostart:
                        RemoveAutostart(paths.InstallDirectory);
                        Console.WriteLine($"  [ok] {step.Description}");
                        break;
                    case UninstallStepKind.RemoveShortcut:
                        DeleteFileWithRetries(step.Path);
                        Console.WriteLine($"  [ok] {step.Description}");
                        break;
                    case UninstallStepKind.RemoveDataDirectory:
                    case UninstallStepKind.RemoveDataBackupDirectory:
                    case UninstallStepKind.RemoveUserSecretsDirectory:
                        DeleteDirectoryWithRetries(step.Path);
                        Console.WriteLine($"  [ok] {step.Description}");
                        break;
                    case UninstallStepKind.RemoveInstallDirectory:
                        RemoveAppFiles(step.Path, failures);
                        break;
                }
            }
            catch (Exception ex)
            {
                failures.Add($"{step.Description} : {ex.Message}");
                Console.WriteLine($"  [échec] {step.Description} : {ex.Message}");
            }
        }

        return failures;
    }

    /// <summary>
    /// Arrêt propre de l'app (fenêtre + tray + surveillance) via
    /// l'événement « quitter » de l'instance unique, attente de la
    /// fin des processus lancés depuis le dossier d'installation.
    /// Si une ancienne version tourne (sans instance unique) ou si
    /// l'app ne répond pas, Liam est invité à la fermer via le tray
    /// puis à réessayer. On ne tue jamais le processus de force.
    /// </summary>
    private static bool StopRunningApp(string installDirectory)
    {
        while (true)
        {
            if (FindRunningAppProcesses(installDirectory).Count == 0)
                return true;

            SignalExistingInstanceToQuit();
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (DateTime.UtcNow < deadline)
            {
                if (FindRunningAppProcesses(installDirectory).Count == 0)
                    return true;
                Thread.Sleep(250);
            }
            if (FindRunningAppProcesses(installDirectory).Count == 0)
                return true;

            Console.WriteLine();
            Console.WriteLine("Lumiz Launcher tourne toujours.");
            Console.WriteLine(
                "Ferme-le proprement : clic droit sur son icône dans la " +
                "zone de notification (près de l'horloge), puis " +
                "« Quitter Lumiz Launcher ».");
            Console.Write(
                "Appuie ensuite sur Entrée pour continuer, ou tape A " +
                "puis Entrée pour arrêter sans rien supprimer de plus : ");
            string? answer = Console.ReadLine();
            if (answer is null ||
                answer.Trim().Equals("a", StringComparison.OrdinalIgnoreCase))
                return false;
        }
    }

    /// <summary>
    /// Demande à l'instance existante de quitter proprement via
    /// l'événement nommé de l'instance unique. Réessaie brièvement :
    /// l'instance principale peut tenir le mutex une fraction de
    /// seconde avant d'avoir créé l'événement.
    /// </summary>
    private static void SignalExistingInstanceToQuit()
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                using var handle = EventWaitHandle.OpenExisting(
                    SingleInstancePolicy.QuitEventName);
                handle.Set();
                return;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Thread.Sleep(100);
            }
        }
    }

    private static List<Process> FindRunningAppProcesses(string installDirectory)
    {
        var running = new List<Process>();
        int currentPid = Environment.ProcessId;
        // Seule l'app principale compte : le désinstallateur lui-même
        // (original ou copie temporaire) ne doit pas se bloquer.
        foreach (var process in Process.GetProcessesByName("LumizLauncher"))
        {
            if (process.Id == currentPid) continue;
            try
            {
                string? path = process.MainModule?.FileName;
                if (path is not null &&
                    string.Equals(Path.GetDirectoryName(path),
                        installDirectory, StringComparison.OrdinalIgnoreCase))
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
    /// Supprime les fichiers connus de l'app dans le dossier
    /// d'installation, puis le dossier seulement s'il est devenu
    /// vide. Tout autre fichier présent est conservé et signalé,
    /// sans faire échouer la désinstallation. L'exécutable en cours
    /// (repli sur place) est programmé pour suppression juste après
    /// sa fermeture.
    /// </summary>
    private static void RemoveAppFiles(string installDirectory,
        List<string> failures)
    {
        string? currentExe = Environment.ProcessPath;
        foreach (string fileName in UninstallPlan.AppFileNames)
        {
            if (!UninstallPlan.IsKnownAppFile(fileName)) continue;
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
                Console.WriteLine($"  [ok] Supprimé : {fileName}");
            }
            catch (Exception ex)
            {
                failures.Add($"Suppression de {fileName} : {ex.Message}");
                Console.WriteLine(
                    $"  [échec] Suppression de {fileName} : {ex.Message}");
            }
        }

        if (!Directory.Exists(installDirectory)) return;
        if (!Directory.EnumerateFileSystemEntries(installDirectory).Any())
        {
            Directory.Delete(installDirectory);
            Console.WriteLine(
                "  [ok] Dossier d'installation retiré (vide).");
        }
        else if (!string.Equals(
                     Path.GetDirectoryName(currentExe ?? string.Empty),
                     installDirectory, StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine(
                $"  [ok] Dossier « {installDirectory} » conservé : il " +
                "contient encore des fichiers qui n'appartiennent pas " +
                "à Lumiz Launcher, ils n'ont pas été touchés.");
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
    private static void ScheduleSelfDeleteIfTempCopy(UninstallPaths paths)
    {
        string? exePath = Environment.ProcessPath;
        if (exePath is null) return;
        // Seulement la copie temporaire : jamais l'original sur place
        // quand la désinstallation a été annulée.
        if (string.Equals(Path.GetDirectoryName(exePath),
                paths.InstallDirectory, StringComparison.OrdinalIgnoreCase))
            return;
        ScheduleDeleteAfterExit(exePath);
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

    private static int PauseAndExit(int exitCode)
    {
        // Double-clic depuis l'Explorateur : laisser la fenêtre lisible.
        if (!Console.IsInputRedirected)
        {
            Console.WriteLine();
            Console.Write("Appuie sur Entrée pour fermer…");
            Console.ReadLine();
        }
        return exitCode;
    }
}
