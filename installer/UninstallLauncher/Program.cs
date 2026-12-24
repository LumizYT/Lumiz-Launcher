using System.Diagnostics;
using System.Drawing.Drawing2D;
using InstallLauncher.Core;
using Microsoft.Win32;

namespace UninstallLauncher;

/// <summary>
/// Désinstallateur public, installé à côté de l'application sous le
/// nom « Uninstall Launcher.exe ». Icône volontairement très
/// différente de celle de l'installateur et de celle de
/// l'application (disque sombre, croix orange).
///
/// Il ne supprime que ce que la trace d'installation
/// (install-record.json) déclare : fichiers du payload, raccourcis
/// créés (vérifiés : ils doivent pointer sur l'exécutable de
/// l'application), valeur de démarrage automatique si elle pointe
/// sur nous, et — seulement sur choix explicite — le dossier de
/// données. Par défaut, les données sont gardées.
///
/// Lancé depuis le dossier d'installation, il se recopie d'abord
/// dans %TEMP% et se relance de là pour pouvoir supprimer son propre
/// fichier d'origine ; la copie temporaire s'efface ensuite.
///
/// Aucune écriture dans la clé registre Uninstall : l'intégration
/// « Programmes et fonctionnalités » attend la validation de
/// l'application terminée. Aucun droit administrateur requis.
/// </summary>
internal static class Program
{
    internal const string StagedArgument = "--desinstallation-confirmee";
    internal const string InstallDirectoryArgument = "--dossier-installation";
    internal const string DeleteDataArgument = "--supprimer-donnees";

    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        string? installDirectory = ParseValue(args, InstallDirectoryArgument)
            ?? Path.GetDirectoryName(Environment.ProcessPath ?? string.Empty);
        if (string.IsNullOrWhiteSpace(installDirectory)
            || !Directory.Exists(installDirectory))
        {
            LauncherDialog.Show(
                "Uninstall Launcher",
                "Impossible de déterminer le dossier d'installation. " +
                "Lance le désinstallateur depuis le dossier de l'application.",
                error: true);
            return 1;
        }

        InstallRecord? record = InstallRecord.TryLoadFromDirectory(installDirectory);
        string appName = record?.AppName ?? DestinationPolicy.DefaultAppName;

        if (args.Contains(StagedArgument))
        {
            bool deleteData = args.Contains(DeleteDataArgument);
            try
            {
                UninstallEngine.Run(installDirectory, record, deleteData);
                LauncherDialog.Show(
                    "Uninstall Launcher",
                    $"{appName} a été désinstallé." +
                    (deleteData ? " Les données ont aussi été supprimées."
                                : " Tes données ont été gardées."));
                ScheduleSelfDelete();
                return 0;
            }
            catch (Exception ex)
            {
                LauncherDialog.Show(
                    "Uninstall Launcher",
                    "La désinstallation n'a pas pu se faire.\n" + ex.Message,
                    error: true);
                return 1;
            }
        }

        Application.Run(new MainForm(installDirectory, record));
        return 0;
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
    private readonly InstallRecord? _record;
    private readonly CheckBox _keepData = new();

    public MainForm(string installDirectory, InstallRecord? record)
    {
        _installDirectory = installDirectory;
        _record = record;
        string appName = record?.AppName ?? DestinationPolicy.DefaultAppName;

        Text = "Uninstall Launcher";
        ClientSize = new Size(520, 360);
        MinimumSize = new Size(520, 360);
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
                "Uninstall Launcher", titleFont, Brushes.White, 24, 22);
        };
        Controls.Add(header);

        var text = new Label
        {
            Location = new Point(24, 104),
            Size = new Size(472, 92),
            Text =
                $"Désinstaller {appName}" +
                (string.IsNullOrEmpty(record?.Version) ? "" : $" {record.Version}") +
                $" ?\n\nDossier : {installDirectory}\n" +
                "Les raccourcis Bureau et menu Démarrer créés à " +
                "l'installation seront aussi retirés. Tes jeux et tes " +
                "fichiers personnels ne sont jamais touchés.",
        };
        Controls.Add(text);

        _keepData.Text = "Garder mes données (réglages, bibliothèque, clés)";
        _keepData.Checked = true;
        _keepData.Location = new Point(24, 208);
        _keepData.AutoSize = true;
        Controls.Add(_keepData);

        var uninstall = new Button
        {
            Text = "Désinstaller",
            Location = new Point(24, 256),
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
            Location = new Point(200, 256),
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
        bool deleteData = !_keepData.Checked;
        string? self = Environment.ProcessPath;
        try
        {
            // Relance depuis %TEMP% pour pouvoir supprimer l'original.
            string tempCopy = Path.Combine(
                Path.GetTempPath(),
                "UninstallLauncher-" + Guid.NewGuid().ToString("N") + ".exe");
            File.Copy(self!, tempCopy, overwrite: true);
            var start = new ProcessStartInfo
            {
                FileName = tempCopy,
                UseShellExecute = true,
            };
            start.ArgumentList.Add(Program.StagedArgument);
            start.ArgumentList.Add(Program.InstallDirectoryArgument);
            start.ArgumentList.Add(_installDirectory);
            if (deleteData)
                start.ArgumentList.Add(Program.DeleteDataArgument);
            Process.Start(start);
            Close();
        }
        catch (Exception ex)
        {
            LauncherDialog.Show(
                this,
                "Uninstall Launcher",
                "Relance temporaire impossible (" + ex.Message + "). " +
                "Ferme l'application puis réessaie.",
                error: true);
        }
    }
}

internal static class UninstallEngine
{
    public static void Run(string installDirectory, InstallRecord? record, bool deleteData)
    {
        string appName = record?.AppName ?? DestinationPolicy.DefaultAppName;
        string exeName = record?.ExeName ?? (appName + ".exe");
        string exePath = Path.Combine(installDirectory, exeName);

        // Refuser les dossiers dangereux : racine, profil, Bureau,
        // Documents, Téléchargements, Program Files, Windows.
        var folders = new KnownFolders(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        string? refusal = DestinationPolicy.Validate(installDirectory, folders);
        if (refusal is not null)
            throw new InvalidOperationException(
                "Dossier d'installation refusé par sécurité : " + refusal);

        // Arrêt propre si l'application tourne : on demande, on ne
        // tue jamais de force.
        string processName = Path.GetFileNameWithoutExtension(exeName);
        Process[] running = Process.GetProcessesByName(processName)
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
        if (running.Length > 0)
        {
            foreach (Process process in running)
            {
                try
                {
                    process.CloseMainWindow();
                }
                catch
                {
                }
            }
            foreach (Process process in running)
            {
                if (!process.WaitForExit(5000))
                {
                    throw new InvalidOperationException(
                        $"{appName} est encore ouvert. Ferme-le complètement " +
                        "(y compris dans la zone de notification) puis réessaie.");
                }
            }
        }

        // Démarrage automatique : seulement notre valeur, seulement
        // si elle pointe sur notre exécutable.
        try
        {
            using RegistryKey? run = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (run?.GetValue(appName) is string command
                && command.Contains(exePath, StringComparison.OrdinalIgnoreCase))
            {
                run.DeleteValue(appName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Registre inaccessible : la désinstallation continue.
        }

        // Raccourcis : ceux de la trace, seulement s'ils pointent
        // réellement sur notre exécutable.
        IEnumerable<string> shortcuts = record?.Shortcuts ?? DefaultShortcuts(appName);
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
        // vérifiés dans le dossier), sinon les noms connus.
        IEnumerable<string> files = record?.Files ?? [exeName];
        foreach (string relative in files)
        {
            string? target = ZipSafety.SafeDestinationPath(installDirectory, relative);
            if (target is null)
                continue;
            try
            {
                if (File.Exists(target))
                    File.Delete(target);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        // Trace et désinstallateur d'origine.
        TryDelete(Path.Combine(installDirectory, InstallRecord.FileName));
        TryDelete(Path.Combine(
            installDirectory,
            record?.UninstallerFileName ?? ManifestParser.DefaultUninstallerFileName));

        // Données : uniquement sur choix explicite.
        if (deleteData)
        {
            string dataName = record?.DataDirectoryName ?? appName;
            if (dataName.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) < 0
                && dataName is not "." and not "..")
            {
                string dataDirectory = Path.Combine(
                    Environment.GetFolderPath(
                        Environment.SpecialFolder.LocalApplicationData),
                    dataName);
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
        }

        // Dossier d'installation : seulement s'il est devenu vide.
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
    }

    private static IEnumerable<string> DefaultShortcuts(string appName)
    {
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            appName + ".lnk");
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            appName + ".lnk");
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
