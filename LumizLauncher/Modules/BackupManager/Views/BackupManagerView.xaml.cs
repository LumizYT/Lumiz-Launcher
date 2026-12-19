using Microsoft.Win32;
using System.IO.Compression;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using LumizLauncher.Modules.BackupManager.Services;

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
            _watcher = new FileSystemWatcher(_service.DefaultBackupDirectory, "LumizBackup_*.zip")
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
            Title = "Choisir une sauvegarde Lumiz",
            InitialDirectory = _service.DefaultBackupDirectory,
            Filter = "Sauvegarde Lumiz (*.zip)|*.zip|Toutes les archives ZIP (*.zip)|*.zip",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog() != true) return;

        var answer = MessageBox.Show(
            "Les données présentes seront fusionnées avec celles de l'archive. Les fichiers correspondants seront remplacés.\n\nUne sauvegarde de sécurité des données actuelles sera créée avant la restauration. Continuer ?",
            "Confirmer la restauration",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes) return;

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
            MessageBox.Show(ex.Message, "Lumiz Backup Manager",
                MessageBoxButton.OK, MessageBoxImage.Error);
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
            MessageBox.Show(ex.Message, "Lumiz Backup Manager",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Créer une sauvegarde Lumiz",
            InitialDirectory = _service.DefaultBackupDirectory,
            FileName = $"LumizBackup_{DateTime.Now:yyyyMMdd_HHmmss}.zip",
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
            MessageBox.Show(ex.Message, "Lumiz Backup Manager",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
