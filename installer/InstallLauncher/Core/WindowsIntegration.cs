namespace InstallLauncher.Core;

/// <summary>
/// Portée d'une installation classique Windows (v0.9.2).
///
/// - <see cref="PerUser"/> : destination dans les dossiers de
///   l'utilisateur (défaut %LocalAppData%\Programs\Launcher, ou tout
///   dossier choisi hors zones machine). Aucun droit administrateur,
///   entrée « Applications installées » dans HKCU, raccourcis de
///   l'utilisateur courant.
/// - <see cref="Machine"/> : destination dans une zone machine
///   (Program Files, Program Files (x86), ProgramData). Installation
///   pour tous les utilisateurs : élévation administrateur propre
///   (UAC) demandée AVANT tout téléchargement, entrée dans HKLM,
///   raccourcis communs (tous les utilisateurs).
/// </summary>
public enum InstallScope
{
    PerUser,
    Machine,
}

public static class InstallScopeNames
{
    public const string PerUser = "perUser";
    public const string Machine = "machine";

    public static string ToRecordValue(InstallScope scope) =>
        scope == InstallScope.Machine ? Machine : PerUser;

    public static InstallScope Parse(string? value) =>
        string.Equals(value, Machine, StringComparison.OrdinalIgnoreCase)
            ? InstallScope.Machine
            : InstallScope.PerUser;
}

/// <summary>
/// Noms du désinstallateur. Le nom exact livré depuis la v0.9.2 est
/// « Uninstaller.exe », dans le dossier d'installation, à côté de
/// Launcher.exe. Les installations v0.9.0/v0.9.1 contiennent
/// « Uninstall Launcher.exe » : ce nom historique reste reconnu pour
/// la mise à jour (nettoyage) et la désinstallation (compatibilité),
/// mais n'est plus jamais installé.
/// </summary>
public static class UninstallerNames
{
    public const string Current = "Uninstaller.exe";
    public const string Legacy = "Uninstall Launcher.exe";

    /// <summary>
    /// Noms à vérifier/supprimer dans le dossier d'installation, dans
    /// l'ordre : nom déclaré par la trace, nom actuel, nom historique.
    /// </summary>
    public static IReadOnlyList<string> Candidates(string? recordedName)
    {
        var names = new List<string>();
        foreach (string? name in new[] { recordedName, Current, Legacy })
        {
            if (!string.IsNullOrWhiteSpace(name)
                && !names.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                names.Add(name);
            }
        }
        return names;
    }

    public static bool IsUninstallerName(string fileName) =>
        string.Equals(fileName, Current, StringComparison.OrdinalIgnoreCase)
        || string.Equals(fileName, Legacy, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Entrée « Paramètres Windows → Applications → Applications
/// installées » (clé registre Uninstall), construite en logique pure
/// pour être testée hors Windows. L'écriture réelle dans le registre
/// est faite par le moteur (Windows uniquement).
/// </summary>
public sealed record UninstallRegistryEntry(
    InstallScope Scope,
    string HiveName,
    string KeyPath,
    IReadOnlyList<KeyValuePair<string, object>> Values)
{
    public const string UninstallKeyParent =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

    /// <summary>Argument de désinstallation silencieuse (données gardées).</summary>
    public const string SilentArgument = "--silencieux";

    public static string KeyPathFor(string appName) =>
        UninstallKeyParent + "\\" + appName;

    public static UninstallRegistryEntry Build(
        InstallScope scope,
        string appName,
        string version,
        string installDirectory,
        string executablePath,
        string uninstallerPath,
        long estimatedSizeKilobytes,
        DateTime installDate)
    {
        var values = new List<KeyValuePair<string, object>>
        {
            new("DisplayName", appName),
            new("DisplayVersion", version),
            new("Publisher", "Laboratoire Lumiz"),
            new("InstallLocation", installDirectory),
            new("DisplayIcon", executablePath + ",0"),
            // Windows lance exactement ce désinstallateur depuis les
            // Paramètres : chemin entre guillemets (espaces possibles).
            new("UninstallString", "\"" + uninstallerPath + "\""),
            new("QuietUninstallString",
                "\"" + uninstallerPath + "\" " + SilentArgument),
            new("EstimatedSize", (int)Math.Clamp(
                estimatedSizeKilobytes, 0, int.MaxValue)),
            new("InstallDate", installDate.ToString("yyyyMMdd")),
            new("NoModify", 1),
            new("NoRepair", 1),
            new("URLInfoAbout",
                "https://github.com/LumizYT/Lumiz-Launcher"),
            new("HelpLink",
                "https://github.com/LumizYT/Lumiz-Launcher"),
        };
        return new UninstallRegistryEntry(
            scope,
            scope == InstallScope.Machine ? "HKLM" : "HKCU",
            KeyPathFor(appName),
            values);
    }

    /// <summary>
    /// Une entrée registre existante ne doit être retirée que si elle
    /// désigne bien cette installation (même dossier, ou commande de
    /// désinstallation pointant dans ce dossier — actuel ou
    /// historique). Jamais l'entrée d'une autre installation.
    /// </summary>
    public static bool ShouldRemoveExistingEntry(
        string? existingInstallLocation,
        string? existingUninstallString,
        string installDirectory)
    {
        if (!string.IsNullOrWhiteSpace(existingInstallLocation)
            && DestinationPolicy.EqualsPath(
                existingInstallLocation, installDirectory))
        {
            return true;
        }
        if (string.IsNullOrWhiteSpace(existingUninstallString))
            return false;
        string directory = DestinationPolicy.Normalize(installDirectory);
        foreach (string name in UninstallerNames.Candidates(null))
        {
            string candidate = directory + "\\" + name;
            if (existingUninstallString.Contains(
                    candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}

/// <summary>Un raccourci à créer : type (« startMenu »/« desktop ») et chemin .lnk.</summary>
public sealed record ShortcutTarget(string Kind, string Path);

/// <summary>
/// Plan de raccourcis d'une installation classique : le raccourci du
/// menu Démarrer est TOUJOURS créé (c'est le chemin normal pour
/// retrouver l'application), celui du Bureau est une option.
/// Portée machine = raccourcis communs (tous les utilisateurs),
/// portée utilisateur = raccourcis de l'utilisateur courant.
/// </summary>
public static class ShortcutPlan
{
    public const string StartMenuKind = "startMenu";
    public const string DesktopKind = "desktop";

    public static IReadOnlyList<ShortcutTarget> Build(
        InstallScope scope,
        KnownFolders folders,
        string appName,
        bool createDesktopShortcut)
    {
        string fileName = appName + ".lnk";
        string startMenuFolder = scope == InstallScope.Machine
            ? folders.CommonPrograms
            : folders.Programs;
        string desktopFolder = scope == InstallScope.Machine
            ? folders.CommonDesktop
            : folders.Desktop;

        var targets = new List<ShortcutTarget>();
        if (!string.IsNullOrWhiteSpace(startMenuFolder))
        {
            targets.Add(new ShortcutTarget(
                StartMenuKind,
                DestinationPolicy.Normalize(startMenuFolder) + "\\" + fileName));
        }
        if (createDesktopShortcut && !string.IsNullOrWhiteSpace(desktopFolder))
        {
            targets.Add(new ShortcutTarget(
                DesktopKind,
                DestinationPolicy.Normalize(desktopFolder) + "\\" + fileName));
        }
        return targets;
    }

    /// <summary>
    /// Emplacements par défaut à vérifier à la désinstallation quand la
    /// trace ne les déclare pas (anciennes installations) : Bureau et
    /// menu Démarrer, utilisateur et communs. Un raccourci n'y est
    /// supprimé que s'il pointe réellement sur notre exécutable.
    /// </summary>
    public static IReadOnlyList<string> DefaultShortcutPaths(
        KnownFolders folders, string appName)
    {
        string fileName = appName + ".lnk";
        var paths = new List<string>();
        foreach (string folder in new[]
                 {
                     folders.Desktop, folders.Programs,
                     folders.CommonDesktop, folders.CommonPrograms,
                 })
        {
            if (!string.IsNullOrWhiteSpace(folder))
            {
                string path =
                    DestinationPolicy.Normalize(folder) + "\\" + fileName;
                if (!paths.Contains(path, StringComparer.OrdinalIgnoreCase))
                    paths.Add(path);
            }
        }
        return paths;
    }
}

/// <summary>
/// Arguments de relance élevée de l'installateur : quand la
/// destination choisie est une zone machine et que le processus n'est
/// pas administrateur, l'installateur se relance via UAC AVANT tout
/// téléchargement, en transmettant les choix déjà faits. Si
/// l'élévation est refusée, rien n'a été téléchargé ni installé.
/// </summary>
public sealed record InstallerLaunchArguments(
    string? Destination,
    bool? CreateDesktopShortcut,
    string? ManifestUrl,
    bool ElevatedInstall)
{
    public const string DestinationArgument = "--destination";
    public const string DesktopShortcutArgument = "--raccourci-bureau";
    public const string ManifestUrlArgument = "--manifest-url";
    public const string ElevatedArgument = "--installation-elevee";

    public static InstallerLaunchArguments Parse(IReadOnlyList<string> args)
    {
        string? destination = null;
        bool? desktop = null;
        string? manifestUrl = null;
        bool elevated = false;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case DestinationArgument when i + 1 < args.Count:
                    destination = args[++i];
                    break;
                case DesktopShortcutArgument when i + 1 < args.Count:
                    desktop = args[++i] == "1";
                    break;
                case ManifestUrlArgument when i + 1 < args.Count:
                    manifestUrl = args[++i];
                    break;
                case ElevatedArgument:
                    elevated = true;
                    break;
            }
        }
        return new InstallerLaunchArguments(
            destination, desktop, manifestUrl, elevated);
    }

    public static string[] BuildElevatedArguments(
        string destination, bool createDesktopShortcut, string manifestUrl) =>
    [
        ElevatedArgument,
        DestinationArgument, destination,
        DesktopShortcutArgument, createDesktopShortcut ? "1" : "0",
        ManifestUrlArgument, manifestUrl,
    ];
}

/// <summary>
/// Choix « données » de la désinstallation et chemins concernés.
/// Par défaut les données personnelles sont PRÉSERVÉES ; elles ne sont
/// supprimées que sur choix explicite dans le dialogue propre du
/// désinstallateur (case « Garder mes données » décochée).
/// </summary>
public static class UninstallDataPlan
{
    /// <summary>Défaut sûr : on garde les données.</summary>
    public const bool DefaultDeleteData = false;

    /// <summary>
    /// Identifiant user secrets de la saveur publique (doit rester
    /// identique à celui de l'application publique ; les clés API y
    /// vivent, hors du dossier de données).
    /// </summary>
    public const string PublicUserSecretsId =
        "29da673b-0b05-46ca-896d-05aa1aa58d1a";

    /// <summary>
    /// Dossiers de données à supprimer — liste vide si les données
    /// sont gardées (défaut). Sur choix explicite : dossier de données
    /// sous %LocalAppData%, sauvegardes de réinitialisation et clés
    /// API (user secrets sous %AppData%). Jamais les jeux ni les
    /// fichiers personnels de l'utilisateur.
    /// </summary>
    public static IReadOnlyList<string> DirectoriesToDelete(
        bool deleteData,
        string localApplicationData,
        string applicationData,
        string dataDirectoryName)
    {
        if (!deleteData)
            return [];
        if (string.IsNullOrWhiteSpace(dataDirectoryName)
            || dataDirectoryName.IndexOfAny(
                ['\\', '/', ':', '*', '?', '"', '<', '>', '|']) >= 0
            || dataDirectoryName is "." or "..")
        {
            return [];
        }
        string local = DestinationPolicy.Normalize(localApplicationData);
        string roaming = DestinationPolicy.Normalize(applicationData);
        return
        [
            local + "\\" + dataDirectoryName,
            local + "\\" + dataDirectoryName + " Backups",
            roaming + "\\Microsoft\\UserSecrets\\" + PublicUserSecretsId,
        ];
    }

    /// <summary>
    /// La valeur de démarrage automatique ne doit être retirée que si
    /// elle pointe sur notre exécutable (jamais une valeur étrangère).
    /// </summary>
    public static bool ShouldRemoveAutostartValue(
        string? command, string executablePath) =>
        !string.IsNullOrWhiteSpace(command)
        && command.Contains(executablePath, StringComparison.OrdinalIgnoreCase);
}
