using LumizLauncher.Core.Services;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v0.9.2 : vraie installation Windows classique publique.
/// L'utilisateur télécharge seulement « Install Launcher.exe » ;
/// destination au choix, Uninstaller.exe à côté de Launcher.exe,
/// raccourci menu Démarrer toujours, Bureau en option, entrée
/// « Applications installées » HKCU (compte) ou HKLM (machine,
/// élévation avant téléchargement), désinstallation complète avec
/// données gardées par défaut, anciennes traces reconnues.
/// Saveur Liam inchangée (panel admin, désinstallateur autonome),
/// version 0.9.2 cohérente partout.
/// </summary>
public sealed class V092Tests
{
    [Fact]
    public void Version_092_coherente_partout()
    {
        foreach (string[] parts in new[]
                 {
                     new[] { "LumizLauncher", "LumizLauncher.csproj" },
                     new[] { "LumizLauncher.Uninstall", "LumizLauncher.Uninstall.csproj" },
                     new[] { "installer", "InstallLauncher", "InstallLauncher.csproj" },
                     new[] { "installer", "UninstallLauncher", "UninstallLauncher.csproj" },
                 })
        {
            string csproj = ReadRepo(parts);
            Assert.Contains("<Version>10.0.0</Version>", csproj);
            Assert.Contains("<AssemblyVersion>10.0.0.0</AssemblyVersion>", csproj);
            Assert.Contains("<FileVersion>10.0.0.0</FileVersion>", csproj);
        }
        string readme = ReadRepo("README.md");
        Assert.Contains("Version : 10.0.0", readme);
        Assert.Contains("releases/download/v10.0.0/Install%20Launcher.exe", readme);
    }

    [Fact]
    public void Desinstallateur_public_nom_exact_personnel_inchange()
    {
        // Saveur compilée ici = Liam : autonome, inchangé.
        Assert.Equal("LumizLauncher.Uninstall.exe", AppIdentity.UninstallerFileName);
        Assert.Equal("LumizLauncher.Uninstall.exe", UninstallPlan.UninstallerFileName);
        Assert.True(AppIdentity.BugAdminEnabled);

        // Saveur publique : Uninstaller.exe exact, dans les constantes.
        string identity = ReadRepo(
            "LumizLauncher", "Core", "Services", "AppIdentity.cs");
        Assert.Contains(
            "public const string UninstallerFileName = \"Uninstaller.exe\";",
            identity);
        string plan = ReadRepo(
            "LumizLauncher", "Core", "Services", "UninstallPlan.cs");
        Assert.Contains("\"Uninstaller.exe\";", plan);
        Assert.DoesNotContain("\"Launcher.Uninstall.exe\"", identity);
        Assert.DoesNotContain("\"Launcher.Uninstall.exe\"", plan);

        // Le projet désinstallateur public produit Uninstaller.exe.
        string uninstallCsproj = ReadRepo(
            "installer", "UninstallLauncher", "UninstallLauncher.csproj");
        Assert.Contains("<AssemblyName>Uninstaller</AssemblyName>", uninstallCsproj);
        Assert.Contains("WindowsIntegration.cs", uninstallCsproj);
    }

    [Fact]
    public void Installation_classique_contrat_code()
    {
        string integration = ReadRepo(
            "installer", "InstallLauncher", "Core", "WindowsIntegration.cs");
        Assert.Contains("UninstallRegistryEntry", integration);
        Assert.Contains("UninstallString", integration);
        Assert.Contains("QuietUninstallString", integration);
        Assert.Contains("InstallScope.Machine", integration);
        Assert.Contains("DefaultDeleteData = false", integration);
        Assert.Contains("Legacy = \"Uninstall Launcher.exe\"", integration);

        string engine = ReadRepo(
            "installer", "InstallLauncher", "Core", "InstallerEngine.cs");
        Assert.Contains("ElevationRequiredException", engine);
        Assert.Contains("WriteUninstallEntry", engine);
        Assert.Contains("RemoveUninstallEntryIfMatches", engine);
        Assert.Contains("ShortcutPlan.Build", engine);
        // L'élévation est exigée avant le téléchargement du manifeste.
        Assert.True(
            engine.IndexOf("ElevationRequiredException", StringComparison.Ordinal)
            < engine.IndexOf("Téléchargement du manifeste", StringComparison.Ordinal));

        string mainForm = ReadRepo(
            "installer", "InstallLauncher", "MainForm.cs");
        Assert.Contains("toujours créé", mainForm);
        Assert.Contains("runas", mainForm);

        string uninstaller = ReadRepo(
            "installer", "UninstallLauncher", "Program.cs");
        Assert.Contains("Garder mes données", uninstaller);
        Assert.Contains("RemoveUninstallEntryIfMatches", uninstaller);
        Assert.Contains("UninstallDataPlan.DirectoriesToDelete", uninstaller);
    }

    [Fact]
    public void Readme_seul_install_launcher_mis_en_avant()
    {
        string readme = ReadRepo("README.md");
        Assert.Contains("Télécharge uniquement", readme);
        Assert.Contains("Install Launcher.exe", readme);
        Assert.Contains("assets techniques", readme);
        Assert.Contains("Applications installées", readme);
        Assert.Contains("Uninstaller.exe", readme);
        Assert.Contains("menu Démarrer est toujours créé", readme);
        Assert.Contains("Garder mes données", readme);

        string notes = ReadRepo("docs", "release-notes-v0.9.2.md");
        Assert.Contains("Télécharge uniquement", notes);
        Assert.Contains("Assets techniques", notes);
    }

    private static string ReadRepo(params string[] parts) =>
        File.ReadAllText(Path.Combine([FindRepoRoot(), .. parts]));

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
                 { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null && !File.Exists(Path.Combine(
                       dir.FullName, "LumizLauncher", "LumizLauncher.csproj")))
                dir = dir.Parent;
            if (dir is not null) return dir.FullName;
        }
        throw new InvalidOperationException("Racine du dépôt introuvable.");
    }
}
