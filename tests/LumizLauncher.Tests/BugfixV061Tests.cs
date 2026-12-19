using LumizLauncher.Modules.BackupManager.Services;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// Régressions v0.6.1, bugs signalés par Liam après test réel v0.6.0 :
/// texte invisible dans les champs, scroll molette/pavé tactile bloqué,
/// sauvegardes supprimées restant affichées.
/// </summary>
public class BugfixV061Tests
{
    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(typeof(BugfixV061Tests).Assembly.Location)!);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "LumizLauncher")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "LumizLauncher");
    }

    private static string Theme() =>
        File.ReadAllText(Path.Combine(SourceRoot(), "UI", "Themes", "LumizTheme.xaml"));

    [Fact]
    public void Champs_texte_foreground_transmis_au_content_host()
    {
        // Cause racine : sans Foreground sur PART_ContentHost, le texte
        // héritait du noir système sur fond sombre = invisible.
        var theme = Theme();
        int hosts = theme.Split("PART_ContentHost").Length - 1;
        int foregrounds = theme.Split("Foreground=\"{TemplateBinding Foreground}\"").Length - 1;
        Assert.True(hosts >= 2, "templates TextBox et Bare attendus");
        Assert.True(foregrounds >= hosts,
            "chaque PART_ContentHost doit recevoir le Foreground du TextBox");
        Assert.Contains("CaretBrush", theme);
        Assert.Contains("SelectionTextBrush", theme);
    }

    [Fact]
    public void Scroll_pixel_et_style_implicite()
    {
        var theme = Theme();
        // Défilement au pixel (pavé tactile) dans listes et grilles.
        Assert.Contains("ScrollViewer.CanContentScroll\" Value=\"False\"", theme);
        // Style implicite : les ScrollViewer internes (ListBox, DataGrid,
        // ComboBox, TextBox) utilisent le même design system.
        Assert.Contains(
            "<Style TargetType=\"{x:Type ScrollViewer}\" BasedOn=\"{StaticResource LumizScrollViewerStyle}\"/>",
            theme);
        Assert.Contains("PanningMode", theme);
    }

    [Fact]
    public void Scroll_transmis_au_parent_et_zone_module_defilable()
    {
        var mainCs = File.ReadAllText(Path.Combine(
            SourceRoot(), "UI", "Views", "MainView.xaml.cs"));
        Assert.Contains("PreviewMouseWheel", mainCs);
        Assert.Contains("ScrollToVerticalOffset", mainCs);
        var mainXaml = File.ReadAllText(Path.Combine(
            SourceRoot(), "UI", "Views", "MainView.xaml"));
        Assert.Contains("ModuleScrollViewer", mainXaml);
    }

    [Fact]
    public void Sauvegarde_supprimee_disparait_de_la_liste()
    {
        var root = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "lumiz-test-" + Guid.NewGuid().ToString("N")));
        try
        {
            var backups = Path.Combine(root.FullName, "backups");
            Directory.CreateDirectory(backups);
            var kept = Path.Combine(backups, "LumizBackup_20261219_100000.zip");
            var deleted = Path.Combine(backups, "LumizBackup_20261219_110000.zip");
            File.WriteAllText(kept, "x");
            File.WriteAllText(deleted, "x");

            var service = new BackupService(root.FullName, backups);
            Assert.Equal(2, service.GetBackups().Count);

            File.Delete(deleted);
            var after = service.GetBackups();
            Assert.Single(after);
            Assert.Equal(Path.GetFileName(kept), after[0].Name);
            Assert.All(after, f => Assert.True(f.Exists));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Backup_manager_surveillance_et_rafraichissement()
    {
        var view = File.ReadAllText(Path.Combine(SourceRoot(),
            "Modules", "BackupManager", "Views", "BackupManagerView.xaml.cs"));
        Assert.Contains("FileSystemWatcher", view);
        Assert.Contains("IsVisibleChanged", view);
        Assert.Contains("BackupsList.ItemsSource = null", view);
    }
}
