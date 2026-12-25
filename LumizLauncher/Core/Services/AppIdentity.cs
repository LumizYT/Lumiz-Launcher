using System.IO;

namespace LumizLauncher.Core.Services;

/// <summary>
/// Identité de la saveur compilée (v0.9.0) — choix à la COMPILATION,
/// jamais un simple masquage à l'exécution :
///
///   dotnet build -p:LauncherFlavor=Liam    (défaut, pour Liam)
///   dotnet build -p:LauncherFlavor=Public  (version publique)
///
/// La propriété MSBuild pose le symbole PUBLIC_LAUNCHER (ou
/// LIAM_LAUNCHER), le nom d'exécutable, le produit et l'identifiant
/// user secrets. Toutes les constantes ci-dessous sont donc figées
/// dans le binaire de chaque saveur : la saveur publique ne contient
/// ni les textes, ni les chemins de données, ni le bouton de la
/// saveur Liam, et inversement le bouton « Signalez un bug » n'existe
/// pas du tout dans le binaire de Liam (code exclu par #if).
/// Les identifiants internes (namespace, clés de thème) restent
/// communs : ils ne sont jamais affichés.
/// </summary>
public static class AppIdentity
{
#if PUBLIC_LAUNCHER
    public const bool IsPublicFlavor = true;
    public const string FlavorName = "public";
    public const string DefaultDisplayName = "Launcher";
    public const string PublisherName = "Laboratoire Lumiz"; // Développeur (v10.0)
    public const string BrandLine1 = "LAUNCHER";
    public const string BrandLine2 = "ESPACE PERSONNEL";
    public const string SignatureLine = "LAUNCHER";
    public const string EyebrowGaming = "LAUNCHER / GAMING";
    public const string EyebrowSystem = "LAUNCHER / SYSTEM";
    public const string EyebrowWorkspace = "LAUNCHER / WORKSPACE";
    public const string EyebrowCentre = "LAUNCHER / CENTRE";
    public const string IntelligenceName = "Intelligence";
    public const string DatabaseFileName = "launcher.db";
    public const string BackupDirectoryName = "Launcher Backups";
    public const string BackupFilePrefix = "LauncherBackup";
    public const string AutostartValueName = "Launcher";
    public const string MainExecutableFileName = "Launcher.exe";
    public const string UninstallerFileName = "Uninstaller.exe";
    public const string AssemblyBaseName = "Launcher";
    public const string UserSecretsId = "29da673b-0b05-46ca-896d-05aa1aa58d1a";
    public const string SingleInstancePrefix = @"Local\Launcher.SingleInstance";
    public const bool BugReportEnabled = true;
    public const bool BugAdminEnabled = false;
    public const bool DisplayNameCustomizable = true;

    /// <summary>Segments du dossier de données sous %LocalAppData%.</summary>
    public static readonly string[] DataDirectorySegments = ["Launcher"];

    public static readonly string[] ShortcutFileNames = ["Launcher.lnk"];
#else
    public const bool IsPublicFlavor = false;
    public const string FlavorName = "liam";
    public const string DefaultDisplayName = "Lumiz Launcher";
    public const string PublisherName = "Laboratoire Lumiz";
    public const string BrandLine1 = "LUMIZ";
    public const string BrandLine2 = "LABORATOIRE";
    public const string SignatureLine = "LABORATOIRE LUMIZ";
    public const string EyebrowGaming = "LUMIZ / GAMING";
    public const string EyebrowSystem = "LUMIZ / SYSTEM";
    public const string EyebrowWorkspace = "LUMIZ / WORKSPACE";
    public const string EyebrowCentre = "LUMIZ / CENTRE";
    public const string IntelligenceName = "Lumiz Intelligence";
    public const string DatabaseFileName = "lumiz.db";
    public const string BackupDirectoryName = "Lumiz Backups";
    public const string BackupFilePrefix = "LumizBackup";
    public const string AutostartValueName = "Lumiz Launcher";
    public const string MainExecutableFileName = "LumizLauncher.exe";
    public const string UninstallerFileName = "LumizLauncher.Uninstall.exe";
    public const string AssemblyBaseName = "LumizLauncher";
    public const string UserSecretsId = "971992a4-7e6a-44c4-b568-7336591d5983";
    public const string SingleInstancePrefix = @"Local\LaboratoireLumiz.LumizLauncher.SingleInstance";
    public const bool BugReportEnabled = false;
    public const bool BugAdminEnabled = true;
    public const bool DisplayNameCustomizable = false;

    /// <summary>Segments du dossier de données sous %LocalAppData%.</summary>
    public static readonly string[] DataDirectorySegments =
        ["Laboratoire Lumiz", "Lumiz Launcher"];

    public static readonly string[] ShortcutFileNames =
        ["Lumiz Launcher.lnk", "LumizLauncher.lnk"];
#endif

    public const bool IsLiamFlavor = !IsPublicFlavor;

    /// <summary>
    /// Dossier de données de CETTE saveur sous %LocalAppData% : les
    /// deux saveurs ne partagent ni données, ni clés, ni instance.
    /// </summary>
    public static string DataDirectory(string localApplicationData)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localApplicationData);
        string path = localApplicationData;
        foreach (string segment in DataDirectorySegments)
            path = Path.Combine(path, segment);
        return path;
    }

    public static string DefaultDataDirectory => DataDirectory(
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData));

    /// <summary>Titre de dialogue d'un module, selon la saveur.</summary>
    public static string ModuleTitle(string module) =>
#if PUBLIC_LAUNCHER
        module;
#else
        $"Lumiz {module}";
#endif
}
