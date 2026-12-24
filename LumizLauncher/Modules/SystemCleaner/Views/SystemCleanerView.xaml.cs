using System.IO;
using System.Windows;
using System.Windows.Controls;
using LumizLauncher.Modules.SystemCleaner.Services;
using LumizLauncher.UI.Dialogs;

namespace LumizLauncher.Modules.SystemCleaner.Views;

public partial class SystemCleanerView : UserControl
{
    private readonly TempCleanerService _service = new();
    private (int Count, long Bytes) _preview;

    public SystemCleanerView()
    {
        InitializeComponent();
        TempPathText.Text = Path.GetTempPath();
    }

    private void Scan_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _preview = _service.Preview();
            PreviewCountText.Text = $"{_preview.Count:N0} fichier(s) ancien(s)";
            PreviewSizeText.Text = $"{FormatBytes(_preview.Bytes)} potentiellement récupérables.";
            CleanButton.IsEnabled = _preview.Count > 0;
            StatusText.Text = "Analyse terminée. Aucun fichier n'a été modifié.";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            CleanButton.IsEnabled = false;
        }
    }

    private void Clean_Click(object sender, RoutedEventArgs e)
    {
        if (_preview.Count == 0) return;

        if (!AppDialog.Confirm(Window.GetWindow(this),
                "Confirmer le nettoyage",
                $"Supprimer uniquement les fichiers temporaires de plus de 7 jours situés directement dans :\n\n{TempPathText.Text}\n\nLes fichiers utilisés ou inaccessibles seront ignorés.",
                confirmLabel: "Nettoyer", cancelLabel: "Annuler",
                danger: true)) return;

        try
        {
            var result = _service.Clean();
            _preview = _service.Preview();
            PreviewCountText.Text = $"{_preview.Count:N0} fichier(s) ancien(s) restant(s)";
            PreviewSizeText.Text = $"{FormatBytes(_preview.Bytes)} potentiellement récupérables.";
            CleanButton.IsEnabled = _preview.Count > 0;
            StatusText.Text = $"Nettoyage terminé : {result.Deleted} fichier(s) supprimé(s), {result.Skipped} ignoré(s), {FormatBytes(result.BytesFreed)} récupérés.";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = { "octets", "Ko", "Mo", "Go" };
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return $"{value:N1} {units[unit]}";
    }
}
