using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using LumizLauncher.Modules.BackupManager.Services;

namespace LumizLauncher.Modules.BackupManager.Views;

public partial class BackupManagerView : UserControl
{
    private readonly BackupService _service = new();

    public BackupManagerView()
    {
        InitializeComponent();
        BackupLocationText.Text = _service.DefaultBackupDirectory;
        RefreshBackups();
    }

    private void RefreshBackups()
    {
        BackupsList.ItemsSource = _service.GetBackups();
        if (BackupsList.Items.Count == 0)
            StatusText.Text = "Aucune sauvegarde trouvée.";
        else
            StatusText.Text = $"{BackupsList.Items.Count} sauvegarde(s) disponible(s).";
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshBackups();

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
