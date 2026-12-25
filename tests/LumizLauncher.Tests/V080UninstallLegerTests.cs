using LumizLauncher.Core.Services;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v0.8.0, suite : le LumizLauncher.Uninstall.exe livré dans le zip
/// était une copie complète de l'exécutable principal self-contained
/// (163 Mo), zip trop gros à héberger. Remplacé par un vrai petit
/// désinstallateur autonome séparé (projet console sans WPF,
/// LumizLauncher.Uninstall) réutilisant le plan pur UninstallPlan.
/// Le mode --uninstall et le bouton Paramètres restent inchangés,
/// et toujours aucune écriture registre Uninstall (décision de Liam).
/// </summary>
public sealed class V080UninstallLegerTests
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v080-leger-" + Guid.NewGuid().ToString("N"));

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(
            Path.GetDirectoryName(typeof(V080UninstallLegerTests).Assembly.Location)!);
        while (dir is not null &&
               !Directory.Exists(Path.Combine(dir.FullName, "LumizLauncher")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string ReadRepoFile(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray()));

    private static string UninstallerProgram() =>
        ReadRepoFile("LumizLauncher.Uninstall", "Program.cs");

    // 1. Projet séparé léger, sans WPF ni dépendance

    [Fact]
    public void Projet_desinstallateur_separe_sans_wpf_ni_package()
    {
        string csproj = ReadRepoFile(
            "LumizLauncher.Uninstall", "LumizLauncher.Uninstall.csproj");
        // Console .NET 8 Windows, pas de WPF/WinForms, aucun package :
        // c'est ce qui le rend léger une fois publié trimmed.
        Assert.Contains("<OutputType>Exe</OutputType>", csproj);
        Assert.Contains("<TargetFramework>net8.0-windows</TargetFramework>", csproj);
        Assert.DoesNotContain("UseWPF", csproj);
        Assert.DoesNotContain("UseWindowsForms", csproj);
        Assert.DoesNotContain("PackageReference", csproj);
        Assert.DoesNotContain("ProjectReference", csproj);
        Assert.Contains("<AssemblyName>LumizLauncher.Uninstall</AssemblyName>", csproj);
        Assert.Contains("<Version>10.0.0</Version>", csproj);
        // Logique pure existante réutilisée en lien, pas recopiée.
        Assert.Contains(@"..\LumizLauncher\Core\Services\UninstallPlan.cs", csproj);
        Assert.Contains(@"..\LumizLauncher\Core\Services\AutostartCommand.cs", csproj);
        Assert.Contains(@"..\LumizLauncher\Core\Services\SingleInstancePolicy.cs", csproj);
        // Aucun droit administrateur requis.
        string manifest = ReadRepoFile("LumizLauncher.Uninstall", "app.manifest");
        Assert.Contains("asInvoker", manifest);
        Assert.DoesNotContain("requireAdministrator", manifest);
    }

    [Fact]
    public void Programme_console_sans_wpf_ni_sqlite()
    {
        string program = UninstallerProgram();
        Assert.DoesNotContain("System.Windows", program);
        Assert.DoesNotContain("MessageBox", program);
        Assert.DoesNotContain("Sqlite", program);
        Assert.DoesNotContain("LumizDatabase", program);
        // Même plan pur et même confirmation française que le mode
        // --uninstall de l'exécutable principal.
        Assert.Contains("UninstallPlan.Build(", program);
        Assert.Contains("UninstallPlan.BuildConfirmationMessage", program);
        Assert.Contains("Désinstaller en gardant mes données", program);
        Assert.Contains("Désinstaller en supprimant mes données", program);
        Assert.Contains("Annuler", program);
    }

    // 2. Garanties de sécurité du nouveau désinstallateur

    [Fact]
    public void Arret_propre_via_evenement_quit_sans_tuer()
    {
        string program = UninstallerProgram();
        Assert.Contains("SingleInstancePolicy.QuitEventName", program);
        Assert.Contains("EventWaitHandle.OpenExisting", program);
        Assert.DoesNotContain(".Kill(", program);
        // Ancienne version sans instance unique : fermeture via le
        // tray demandée à Liam, jamais de forçage.
        Assert.Contains("Quitter Lumiz Launcher", program);
    }

    [Fact]
    public void Autostart_et_raccourcis_seulement_si_ils_pointent_sur_nous()
    {
        string program = UninstallerProgram();
        Assert.Contains("UninstallPlan.ShouldRemoveAutostartValue", program);
        Assert.Contains("AutostartCommand.RunKeyPath", program);
        Assert.Contains("UninstallPlan.ShortcutPointsToExecutable", program);
        Assert.Contains("UninstallPlan.ShortcutFileNames", program);
        // Seuls les fichiers connus de l'app sont supprimés.
        Assert.Contains("UninstallPlan.AppFileNames", program);
        Assert.Contains("UninstallPlan.IsKnownAppFile", program);
        // Dossiers dangereux refusés avant toute suppression.
        Assert.Contains("UninstallPlan.ValidateInstallDirectory", program);
        Assert.Contains("UninstallPlan.IsProtectedInstallDirectory", program);
    }

    [Fact]
    public void Aucune_ecriture_registre_uninstall_dans_le_desinstallateur_leger()
    {
        string program = UninstallerProgram();
        // Décision de Liam : pas d'intégration Programmes et
        // fonctionnalités. Le seul accès registre est le retrait de
        // notre valeur de la clé Run.
        Assert.DoesNotContain(@"CurrentVersion\Uninstall", program);
        Assert.DoesNotContain("CreateSubKey", program);
        Assert.DoesNotContain("SetValue", program);
        Assert.DoesNotContain("DeleteSubKey", program);
        Assert.Contains("DeleteValue", program);
    }

    [Fact]
    public void Copie_temporaire_temp_puis_auto_nettoyage()
    {
        string program = UninstallerProgram();
        Assert.Contains("Path.GetTempPath()", program);
        Assert.Contains("UninstallPlan.ShouldRelocateToTemp", program);
        Assert.Contains("UninstallPlan.BuildTempCopyArguments", program);
        Assert.Contains("ScheduleSelfDeleteIfTempCopy", program);
    }

    [Fact]
    public void Mode_uninstall_et_bouton_parametres_conserves()
    {
        // Le désinstallateur léger s'ajoute, il ne remplace ni le mode
        // --uninstall de l'exécutable principal ni le bouton.
        string app = ReadRepoFile("LumizLauncher", "App.xaml.cs");
        Assert.Contains("UninstallPlan.IsUninstallLaunch", app);
        Assert.Contains("UninstallService.Run", app);
        string settings = ReadRepoFile(
            "LumizLauncher", "UI", "Settings", "SettingsView.xaml.cs");
        Assert.Contains("Désinstaller {AppIdentity.DefaultDisplayName}", settings);
        Assert.Contains("UninstallPlan.UninstallerFileName", settings);
        Assert.Contains("UninstallPlan.UninstallArgument", settings);
        // L'original du mode --uninstall ne doit pas attendre sa
        // copie temporaire : elle le compterait comme « app en
        // cours » et ne pourrait pas supprimer son fichier verrouillé.
        string service = ReadRepoFile(
            "LumizLauncher", "Infrastructure", "Windows",
            "UninstallService.cs");
        Assert.DoesNotContain("process.WaitForExit()", service);
        Assert.DoesNotContain(
            "GetProcessesByName(\"LumizLauncher.Uninstall\")", service);
    }

    // 3. Logique pure ajoutée pour le désinstallateur léger

    [Fact]
    public void Choix_confirmation_console()
    {
        Assert.Equal(UninstallConfirmationChoice.KeepData,
            UninstallPlan.ParseConfirmationChoice("1"));
        Assert.Equal(UninstallConfirmationChoice.DeleteData,
            UninstallPlan.ParseConfirmationChoice("2"));
        Assert.Equal(UninstallConfirmationChoice.Cancel,
            UninstallPlan.ParseConfirmationChoice("3"));
        Assert.Equal(UninstallConfirmationChoice.KeepData,
            UninstallPlan.ParseConfirmationChoice(" garder "));
        Assert.Equal(UninstallConfirmationChoice.DeleteData,
            UninstallPlan.ParseConfirmationChoice("SUPPRIMER"));
        Assert.Equal(UninstallConfirmationChoice.Cancel,
            UninstallPlan.ParseConfirmationChoice("annuler"));
        // Entrée vide ou fin d'entrée : annuler, la réponse sûre.
        Assert.Equal(UninstallConfirmationChoice.Cancel,
            UninstallPlan.ParseConfirmationChoice(""));
        Assert.Equal(UninstallConfirmationChoice.Cancel,
            UninstallPlan.ParseConfirmationChoice(null));
        // Réponse non reconnue : redemander, rien n'est supprimé.
        Assert.Equal(UninstallConfirmationChoice.Invalid,
            UninstallPlan.ParseConfirmationChoice("oui"));
        Assert.Equal(UninstallConfirmationChoice.Invalid,
            UninstallPlan.ParseConfirmationChoice("4"));
    }

    [Fact]
    public void Relance_temp_seulement_depuis_le_dossier_installation()
    {
        string install = Path.Combine(_root, "install");
        string exeInInstall = Path.Combine(
            install, "LumizLauncher.Uninstall.exe");
        // Lancé depuis le dossier de l'app : relance depuis %TEMP%.
        Assert.True(UninstallPlan.ShouldRelocateToTemp(
            exeInInstall, install, []));
        // Copie temporaire (argument dossier présent) : pas de
        // seconde relance, et le dossier transmis est relu tel quel.
        string[] tempArgs = UninstallPlan.BuildTempCopyArguments(install);
        Assert.Equal(install, UninstallPlan.ParseInstallDirectory(tempArgs));
        string tempExe = Path.Combine(_root, "temp",
            "LumizLauncher.Uninstall.exe");
        Assert.False(UninstallPlan.ShouldRelocateToTemp(
            tempExe, install, tempArgs));
        // Lancé depuis ailleurs sans argument : pas de relance (la
        // validation refusera si l'app n'est pas dans ce dossier).
        Assert.False(UninstallPlan.ShouldRelocateToTemp(
            tempExe, install, []));
        Assert.False(UninstallPlan.ShouldRelocateToTemp(null, install, []));
    }

    [Fact]
    public void Dossiers_proteges_refuses()
    {
        string desktop = Path.Combine(_root, "Bureau");
        string profile = _root;
        Assert.True(UninstallPlan.IsProtectedInstallDirectory(
            desktop, [profile, desktop]));
        Assert.True(UninstallPlan.IsProtectedInstallDirectory(
            profile, [profile, desktop]));
        // Un dossier dédié dans le profil reste accepté.
        Assert.False(UninstallPlan.IsProtectedInstallDirectory(
            Path.Combine(profile, "Lumiz Launcher"), [profile, desktop]));
        // Entrées vides ignorées.
        Assert.False(UninstallPlan.IsProtectedInstallDirectory(
            desktop, ["", "  "]));
    }

    [Fact]
    public void Chemins_donnees_et_secrets_coherents_avec_l_app()
    {
        string localAppData = Path.Combine(_root, "Local");
        string appData = Path.Combine(_root, "Roaming");
        Assert.Equal(
            Path.Combine(localAppData, "Laboratoire Lumiz", "Lumiz Launcher"),
            UninstallPlan.DefaultDataDirectory(localAppData));
        Assert.Equal(
            Path.Combine(appData, "Microsoft", "UserSecrets",
                UninstallPlan.UserSecretsId),
            UninstallPlan.DefaultUserSecretsDirectory(appData));
        // L'identifiant user secrets doit rester celui de l'app,
        // sinon « supprimer mes données » raterait les clés API.
        string csproj = ReadRepoFile("LumizLauncher", "LumizLauncher.csproj");
        Assert.Contains(
            $"<UserSecretsId>{UninstallPlan.UserSecretsId}</UserSecretsId>",
            csproj);
        // Et le dossier de données celui de LumizDatabase.
        string database = ReadRepoFile(
            "LumizLauncher", "Core", "Data", "LumizDatabase.cs");
        Assert.Contains("AppIdentity.DefaultDataDirectory", database);
    }
}
