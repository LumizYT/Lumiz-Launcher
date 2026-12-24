using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using InstallLauncher.Core;

namespace UninstallLauncher;

/// <summary>
/// Désinstallateur classique de Launcher (v0.9.2), installé dans le
/// dossier d'installation sous le nom exact « Uninstaller.exe », à
/// côté de Launcher.exe. Windows le lance depuis Paramètres →
/// Applications → Applications installées (entrée HKCU pour une
/// installation utilisateur, HKLM pour une installation machine) ;
/// il peut aussi être double-cliqué dans le dossier.
///
/// Il ne supprime que ce que la trace d'installation
/// (install-record.json) déclare : fichiers du payload, raccourcis
/// créés (vérifiés : ils doivent pointer sur l'exécutable de
/// l'application), entrée registre Uninstall de cette installation,
/// valeur de démarrage automatique si elle pointe sur nous, et —
/// seulement sur choix explicite — les données personnelles. Par
/// défaut, les données sont gardées. Les anciennes installations
/// (« Uninstall Launcher.exe », sans entrée registre) sont reconnues.
///
/// Portée machine (Program Files) : élévation administrateur propre
/// (UAC) de la copie temporaire ; si elle est refusée, rien n'est
/// supprimé. Lancé depuis le dossier d'installation, il se recopie
/// d'abord dans %TEMP% et se relance de là pour pouvoir supprimer
/// son propre fichier d'origine ; la copie temporaire s'efface
/// ensuite. Mode silencieux (--silencieux, QuietUninstallString) :
/// aucun dialogue, données gardées.
/// </summary>
internal static class Program
{
    internal const string StagedArgument = "--desinstallation-confirmee";
    internal const string InstallDirectoryArgument = "--dossier-installation";
    internal const string DeleteDataArgument = "--supprimer-donnees";
    // Chemins de données de l'utilisateur d'origine, transmis à la
    // copie temporaire : si l'élévation UAC utilise un autre compte
    // administrateur, ce sont bien les données de l'utilisateur (pas
    // celles de l'admin) qui sont concernées par le choix explicite.
    internal const string LocalDataArgument = "--donnees-locales";
    internal const string RoamingDataArgument = "--donnees-roaming";
    internal const string DialogTitle = "Désinstaller Launcher";

    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        string? installDirectory = ParseValue(args, InstallDirectoryArgument)
            ?? Path.GetDirectoryName(Environment.ProcessPath ?? string.Empty);
        bool silent = args.Contains(UninstallRegistryEntry.SilentArgument);
        if (string.IsNullOrWhiteSpace(installDirectory)
            || !Directory.Exists(installDirectory))
        {
            if (!silent)
            {
                LauncherDialog.Show(
                    DialogTitle,
                    "Impossible de déterminer le dossier d'installation. " +
                    "Lance le désinstallateur depuis le dossier de " +
                    "l'application ou depuis Paramètres Windows → " +
                    "Applications installées.",
                    error: true);
            }
            return 1;
        }

        InstallRecord? record = InstallRecord.TryLoadFromDirectory(installDirectory);
        string appName = record?.AppName ?? DestinationPolicy.DefaultAppName;
        InstallScope scope = UninstallEngine.DetermineScope(installDirectory, record);

        if (args.Contains(StagedArgument))
        {
            bool deleteData = args.Contains(DeleteDataArgument);
            try
            {
                UninstallEngine.Run(
                    installDirectory, record, deleteData,
                    ParseValue(args, LocalDataArgument),
                    ParseValue(args, RoamingDataArgument));
                if (!silent)
                {
                    LauncherDialog.Show(
                        DialogTitle,
                        $"{appName} a été désinstallé." +
                        (deleteData
                            ? " Les données ont aussi été supprimées."
                            : " Tes données ont été gardées."));
                }
                ScheduleSelfDelete();
                return 0;
            }
            catch (Exception ex)
            {
                if (!silent)
                {
                    LauncherDialog.Show(
                        DialogTitle,
                        "La désinstallation n'a pas pu se faire.\n" + ex.Message,
                        error: true);
                }
                return 1;
            }
        }

        if (silent)
        {
            // Silencieux = données gardées, aucun dialogue ; on passe
            // par la copie temporaire (élevée si portée machine) et on
            // attend son résultat pour le code de sortie.
            return StageAndRun(
                installDirectory, scope,
                deleteData: UninstallDataPlan.DefaultDeleteData,
                silent: true, waitForExit: true);
        }

        Application.Run(new MainForm(installDirectory, record, scope));
        return 0;
    }

    /// <summary>
    /// Recopie le désinstallateur dans %TEMP% et le relance de là
    /// (élevé via UAC si portée machine sans droits admin).
    /// Retourne 0 si la relance a eu lieu (ou le code de la copie
    /// temporaire si on l'attend), 1 si elle a échoué ou été refusée.
    /// </summary>
    internal static int StageAndRun(
        string installDirectory,
        InstallScope scope,
        bool deleteData,
        bool silent,
        bool waitForExit)
    {
        string? self = Environment.ProcessPath;
        if (string.IsNullOrEmpty(self))
            return 1;
        try
        {
            string tempCopy = Path.Combine(
                Path.GetTempPath(),
                "Uninstaller-" + Guid.NewGuid().ToString("N") + ".exe");
            File.Copy(self, tempCopy, overwrite: true);
            var start = new ProcessStartInfo
            {
                FileName = tempCopy,
                UseShellExecute = true,
            };
            if (scope == InstallScope.Machine && !AdminCheck.IsAdministrator())
                start.Verb = "runas";
            start.ArgumentList.Add(StagedArgument);
            start.ArgumentList.Add(InstallDirectoryArgument);
            start.ArgumentList.Add(installDirectory);
            if (deleteData)
                start.ArgumentList.Add(DeleteDataArgument);
            start.ArgumentList.Add(LocalDataArgument);
            start.ArgumentList.Add(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData));
            start.ArgumentList.Add(RoamingDataArgument);
            start.ArgumentList.Add(Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData));
            if (silent)
                start.ArgumentList.Add(UninstallRegistryEntry.SilentArgument);
            using Process? process = Process.Start(start);
            if (process is null)
                return 1;
            if (waitForExit)
            {
                process.WaitForExit();
                return process.ExitCode;
            }
            return 0;
        }
        catch (Win32Exception)
        {
            // Confirmation administrateur refusée (UAC) : rien supprimé.
            if (!silent)
            {
                LauncherDialog.Show(
                    DialogTitle,
                    "Confirmation administrateur refusée : rien n'a " +
                    "été désinstallé.",
                    error: true);
            }
            return 1;
        }
        catch (Exception ex)
        {
            if (!silent)
            {
                LauncherDialog.Show(
                    DialogTitle,
                    "Relance temporaire impossible (" + ex.Message + "). " +
                    "Ferme l'application puis réessaie.",
                    error: true);
            }
            return 1;
        }
    }

    internal static string? ParseValue(string[] args, string name)
    {
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == name)
                return args[i + 1];
        }
        return null;
    }

    /// <summary>La copie temporaire se supprime après sa fermeture.</summary>
    private static void ScheduleSelfDelete()
    {
        string? self = Environment.ProcessPath;
        if (string.IsNullOrEmpty(self))
            return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c ping -n 3 127.0.0.1 >nul & del /f /q \"{self}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
            });
        }
        catch
        {
            // Copie temporaire laissée dans %TEMP% : sans gravité.
        }
    }
}

internal sealed class MainForm : Form
{
    private readonly string _installDirectory;
    private readonly InstallScope _scope;
    private readonly CheckBox _keepData = new();

    public MainForm(
        string installDirectory, InstallRecord? record, InstallScope scope)
    {
        _installDirectory = installDirectory;
        _scope = scope;
        string appName = record?.AppName ?? DestinationPolicy.DefaultAppName;

        Text = Program.DialogTitle;
        ClientSize = new Size(520, 380);
        MinimumSize = new Size(520, 380);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(11, 16, 38);
        ForeColor = Color.FromArgb(238, 242, 255);
        Font = new Font("Segoe UI", 10f);
        MaximizeBox = false;

        var header = new Panel { Dock = DockStyle.Top, Height = 84 };
        header.Paint += (_, e) =>
        {
            using var brush = new LinearGradientBrush(
                header.ClientRectangle,
                Color.FromArgb(124, 58, 237),
                Color.FromArgb(34, 211, 238),
                LinearGradientMode.ForwardDiagonal);
            e.Graphics.FillRectangle(brush, header.ClientRectangle);
            using var titleFont = new Font("Segoe UI", 20f, FontStyle.Bold);
            e.Graphics.DrawString(
                Program.DialogTitle, titleFont, Brushes.White, 24, 22);
        };
        Controls.Add(header);

        var text = new Label
        {
            Location = new Point(24, 104),
            Size = new Size(472, 112),
            Text =
                $"Désinstaller {appName}" +
                (string.IsNullOrEmpty(record?.Version) ? "" : $" {record.Version}") +
                $" ?\n\nDossier : {installDirectory}\n" +
                "Les raccourcis Bureau et menu Démarrer, l'entrée " +
                "« Applications installées » et le démarrage " +
                "automatique seront aussi retirés." +
                (scope == InstallScope.Machine
                    ? " Windows demandera une confirmation administrateur."
                    : "") +
                " Tes jeux et tes fichiers personnels ne sont jamais touchés.",
        };
        Controls.Add(text);

        _keepData.Text = "Garder mes données (réglages, bibliothèque, clés)";
        _keepData.Checked = !UninstallDataPlan.DefaultDeleteData;
        _keepData.Location = new Point(24, 228);
        _keepData.AutoSize = true;
        Controls.Add(_keepData);

        var uninstall = new Button
        {
            Text = "Désinstaller",
            Location = new Point(24, 276),
            Size = new Size(160, 42),
            BackColor = Color.FromArgb(234, 88, 12),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
        };
        uninstall.FlatAppearance.BorderSize = 0;
        uninstall.Click += OnUninstall;
        Controls.Add(uninstall);

        var cancel = new Button
        {
            Text = "Annuler",
            Location = new Point(200, 276),
            Size = new Size(120, 42),
            BackColor = Color.FromArgb(20, 27, 56),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
        };
        cancel.FlatAppearance.BorderSize = 0;
        cancel.Click += (_, _) => Close();
        Controls.Add(cancel);
    }

    private void OnUninstall(object? sender, EventArgs e)
    {
        // Données supprimées seulement sur choix explicite (case
        // décochée) ; défaut = gardées.
        bool deleteData = !_keepData.Checked;
        int result = Program.StageAndRun(
            _installDirectory, _scope, deleteData,
            silent: false, waitForExit: false);
        if (result == 0)
            Close();
    }
}

internal static class UninstallEngine
{
    /// <summary>
    /// Portée réelle : celle de la trace si elle est machine, sinon
    /// reclassée d'après le dossier (anciennes traces sans champ, ou
    /// dossier déplacé dans Program Files).
    /// </summary>
    public static InstallScope DetermineScope(
        string installDirectory, InstallRecord? record)
    {
        if (InstallScopeNames.Parse(record?.Scope) == InstallScope.Machine)
            return InstallScope.Machine;
        return DestinationPolicy.ClassifyScope(
            installDirectory, DestinationPolicy.CurrentFolders());
    }

    public static void Run(
        string installDirectory,
        InstallRecord? record,
        bool deleteData,
        string? localApplicationData = null,
        string? applicationData = null)
    {
        string appName = record?.AppName ?? DestinationPolicy.DefaultAppName;
        string exeName = record?.ExeName ?? (appName + ".exe");
        string exePath = Path.Combine(installDirectory, exeName);
        KnownFolders folders = DestinationPolicy.CurrentFolders();
        InstallScope scope = DetermineScope(installDirectory, record);

        // Refuser les dossiers dangereux : racine, profil, Bureau,
        // Documents, Téléchargements, Windows. Program Files est une
        // destination machine légitime (copie élevée).
        string? refusal = DestinationPolicy.Validate(installDirectory, folders);
        if (refusal is not null)
            throw new InvalidOperationException(
                "Dossier d'installation refusé par sécurité : " + refusal);
        if (scope == InstallScope.Machine && !AdminCheck.IsAdministrator())
        {
            throw new InvalidOperationException(
                "Cette installation est pour tous les utilisateurs : " +
                "la désinstallation demande une confirmation " +
                "administrateur. Rien n'a été supprimé.");
        }

        // Arrêt propre si l'application tourne : on demande, on ne
        // tue jamais de force. L'app vit dans le tray et annule la
        // fermeture de sa fenêtre (Hide) : CloseMainWindow seul ne
        // la fait JAMAIS quitter (bug réel 2026-12-24, désinstallation
        // abandonnée sans rien supprimer). On signale d'abord
        // l'événement « quitte proprement » de son instance unique,
        // comme le désinstallateur personnel.
        string processName = Path.GetFileNameWithoutExtension(exeName);
        Process[] FindRunning() => Process.GetProcessesByName(processName)
            .Where(p =>
            {
                try
                {
                    return string.Equals(
                        p.MainModule?.FileName, exePath,
                        StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                    return false;
                }
            })
            .ToArray();
        if (FindRunning().Length > 0)
        {
            AppQuitSignal.Signal();
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (FindRunning().Length > 0 && DateTime.UtcNow < deadline)
                Thread.Sleep(250);
            if (FindRunning().Length > 0)
            {
                // Repli ancienne version sans événement : fermeture
                // fenêtre, puis attente courte.
                foreach (Process process in FindRunning())
                {
                    try { process.CloseMainWindow(); }
                    catch { }
                }
                deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
                while (FindRunning().Length > 0 && DateTime.UtcNow < deadline)
                    Thread.Sleep(250);
            }
            if (FindRunning().Length > 0)
            {
                throw new InvalidOperationException(
                    $"{appName} est encore ouvert. Ferme-le complètement " +
                    "(clic droit sur son icône dans la zone de " +
                    "notification, puis « Quitter ») puis réessaie. " +
                    "Rien n'a été supprimé.");
            }
        }

        // Démarrage automatique : notre valeur seulement, si elle
        // pointe sur notre exécutable (HKCU, et HKLM en portée machine).
        WindowsRegistryIntegration.RemoveAutostartValueIfMatches(
            InstallScope.PerUser, appName, exePath);
        if (scope == InstallScope.Machine)
        {
            WindowsRegistryIntegration.RemoveAutostartValueIfMatches(
                InstallScope.Machine, appName, exePath);
        }

        // Raccourcis : ceux de la trace plus les emplacements par
        // défaut (utilisateur et communs, anciennes installations),
        // seulement s'ils pointent réellement sur notre exécutable.
        var shortcuts = new List<string>(record?.Shortcuts ?? []);
        foreach (string path in ShortcutPlan.DefaultShortcutPaths(folders, appName))
        {
            if (!shortcuts.Contains(path, StringComparer.OrdinalIgnoreCase))
                shortcuts.Add(path);
        }
        foreach (string shortcut in shortcuts)
        {
            try
            {
                if (!File.Exists(shortcut))
                    continue;
                string? target = ShortcutWriter.ReadTarget(shortcut);
                if (target is not null
                    && string.Equals(target, exePath, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(shortcut);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        // Fichiers installés : ceux de la trace (chemins relatifs
        // vérifiés dans le dossier), sinon les noms connus, plus le
        // désinstallateur actuel et historique.
        var files = new List<string>(record?.Files ?? [exeName]);
        foreach (string name in UninstallerNames.Candidates(
                     record?.UninstallerFileName))
        {
            if (!files.Contains(name, StringComparer.OrdinalIgnoreCase))
                files.Add(name);
        }
        foreach (string relative in files)
        {
            string? target = ZipSafety.SafeDestinationPath(installDirectory, relative);
            if (target is null)
                continue;
            InstallerEngine.TryDeleteFile(target);
        }
        InstallerEngine.TryDeleteFile(
            Path.Combine(installDirectory, InstallRecord.FileName));

        // Entrée « Applications installées » : retirée des deux
        // ruches si elle désigne ce dossier (portée changée ou
        // ancienne trace), jamais celle d'une autre installation.
        foreach (InstallScope hiveScope in
                 new[] { InstallScope.PerUser, InstallScope.Machine })
        {
            try
            {
                WindowsRegistryIntegration.RemoveUninstallEntryIfMatches(
                    hiveScope, appName, installDirectory);
            }
            catch (UnauthorizedAccessException)
            {
                // HKLM sans droits sur une désinstallation utilisateur :
                // l'entrée machine d'un autre périmètre ne nous regarde pas.
            }
            catch (IOException)
            {
            }
        }

        // Données personnelles : préservées par défaut, supprimées
        // uniquement sur choix explicite (voir UninstallDataPlan).
        foreach (string dataDirectory in UninstallDataPlan.DirectoriesToDelete(
                     deleteData,
                     localApplicationData ?? Environment.GetFolderPath(
                         Environment.SpecialFolder.LocalApplicationData),
                     applicationData ?? Environment.GetFolderPath(
                         Environment.SpecialFolder.ApplicationData),
                     record?.DataDirectoryName ?? appName))
        {
            try
            {
                if (Directory.Exists(dataDirectory))
                    Directory.Delete(dataDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        // Sous-dossiers devenus vides (bibliothèques natives, etc.) :
        // retirés de bas en haut, seulement s'ils sont vides.
        try
        {
            foreach (string dir in Directory
                         .EnumerateDirectories(
                             installDirectory, "*",
                             SearchOption.AllDirectories)
                         .OrderByDescending(d => d.Length))
            {
                if (!Directory.EnumerateFileSystemEntries(dir).Any())
                    Directory.Delete(dir);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        // Dossier d'installation : seulement s'il est devenu vide
        // (des fichiers étrangers éventuels sont préservés).
        try
        {
            if (Directory.Exists(installDirectory)
                && !Directory.EnumerateFileSystemEntries(installDirectory).Any())
            {
                Directory.Delete(installDirectory);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        // Vérification honnête : ne jamais annoncer « désinstallé »
        // si l'exécutable, le désinstallateur ou la trace sont
        // encore là (fichier verrouillé, droits, antivirus).
        var remaining = new List<string>();
        foreach (string name in new[]
                 {
                     exeName, UninstallerNames.Current,
                     InstallRecord.FileName
                 })
        {
            if (File.Exists(Path.Combine(installDirectory, name)))
                remaining.Add(name);
        }
        if (remaining.Count > 0)
        {
            throw new InvalidOperationException(
                "Désinstallation incomplète : ces fichiers sont encore " +
                "présents dans " + installDirectory + " : " +
                string.Join(", ", remaining) +
                ". Ferme l'application (zone de notification) et " +
                "réessaie, ou supprime le dossier manuellement.");
        }
    }
}
