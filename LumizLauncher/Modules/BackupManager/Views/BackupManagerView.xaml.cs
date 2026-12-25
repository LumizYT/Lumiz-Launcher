using Microsoft.Win32;
using System.IO.Compression;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using LumizLauncher.Modules.BackupManager.Services;
using LumizLauncher.Core.Services;
using LumizLauncher.UI.Dialogs;

namespace LumizLauncher.Modules.BackupManager.Views;

public partial class BackupManagerView : UserControl
{
    private readonly BackupService _service = new();
    private FileSystemWatcher? _watcher;

    public BackupManagerView()
    {
        InitializeComponent();
        BackupLocationText.Text = _service.DefaultBackupDirectory;
        RefreshBackups();
        // Rafraîchir à chaque réaffichage et dès qu'un fichier du dossier
        // de sauvegardes est créé/supprimé/renommé hors de l'app, pour
        // qu'une sauvegarde supprimée ne reste jamais affichée.
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) RefreshBackups(); };
        Loaded += (_, _) => StartWatching();
        Unloaded += (_, _) => StopWatching();
    }

    private void StartWatching()
    {
        StopWatching();
        try
        {
            Directory.CreateDirectory(_service.DefaultBackupDirectory);
            _watcher = new FileSystemWatcher(_service.DefaultBackupDirectory,
                AppIdentity.BackupFilePrefix + "_*.zip")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                EnableRaisingEvents = true
            };
            FileSystemEventHandler onChanged = (_, _) =>
                Dispatcher.BeginInvoke(RefreshBackups);
            _watcher.Created += onChanged;
            _watcher.Deleted += onChanged;
            _watcher.Renamed += (_, _) => Dispatcher.BeginInvoke(RefreshBackups);
        }
        catch
        {
            _watcher = null; // le bouton Actualiser reste disponible
        }
        RefreshBackups();
    }

    private void StopWatching()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    private void RefreshBackups()
    {
        BackupsList.ItemsSource = null;
        BackupsList.ItemsSource = _service.GetBackups();
        if (BackupsList.Items.Count == 0)
            StatusText.Text = "Aucune sauvegarde trouvée.";
        else
            StatusText.Text = $"{BackupsList.Items.Count} sauvegarde(s) disponible(s).";
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshBackups();

    private void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = $"Choisir une sauvegarde {AppIdentity.DefaultDisplayName}",
            InitialDirectory = _service.DefaultBackupDirectory,
            Filter = $"Sauvegarde {AppIdentity.DefaultDisplayName} (*.zip)|*.zip|Toutes les archives ZIP (*.zip)|*.zip",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog() != true) return;

        if (!AppDialog.Confirm(Window.GetWindow(this),
                "Confirmer la restauration",
                "Les données présentes seront fusionnées avec celles de l'archive. Les fichiers correspondants seront remplacés.\n\nUne sauvegarde de sécurité des données actuelles sera créée avant la restauration. Continuer ?",
                confirmLabel: "Restaurer", cancelLabel: "Annuler",
                danger: true)) return;

        try
        {
            var result = _service.RestoreBackup(dialog.FileName);
            string safety = result.SafetyBackupPath is null
                ? "Aucune donnée précédente à sauvegarder."
                : $"Sauvegarde de sécurité : {result.SafetyBackupPath}";
            RefreshBackups();
            StatusText.Text = $"Restauration terminée : {result.RestoredFiles} fichier(s). {safety}";
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(Window.GetWindow(this),
                AppIdentity.ModuleTitle("Backup Manager"), ex.Message);
        }
    }

    private void CreateBackup_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_service.DefaultBackupDirectory);
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(Window.GetWindow(this),
                AppIdentity.ModuleTitle("Backup Manager"), ex.Message);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = $"Créer une sauvegarde {AppIdentity.DefaultDisplayName}",
            InitialDirectory = _service.DefaultBackupDirectory,
            FileName = $"{AppIdentity.BackupFilePrefix}_{DateTime.Now:yyyyMMdd_HHmmss}.zip",
            Filter = "Archive ZIP (*.zip)|*.zip",
            DefaultExt = ".zip",
            AddExtension = true
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            int count = _service.CreateBackup(dialog.FileName);
            if (count == 0)
            {
                if (File.Exists(dialog.FileName)) File.Delete(dialog.FileName);
                StatusText.Text = "Aucune donnée locale à sauvegarder pour le moment.";
                return;
            }

            StatusText.Text = $"Sauvegarde vérifiée : {count} fichier(s) · {Path.GetFileName(dialog.FileName)}";
            RefreshBackups();
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(Window.GetWindow(this),
                AppIdentity.ModuleTitle("Backup Manager"), ex.Message);
        }
    }
}
