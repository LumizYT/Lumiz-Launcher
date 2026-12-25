namespace InstallLauncher.Core;

/// <summary>
/// Dossiers utilisateur connus, injectés pour que la politique de
/// destination soit testable hors Windows.
/// </summary>
public sealed record KnownFolders(
    string UserProfile,
    string LocalApplicationData,
    string Desktop,
    string Documents,
    string Downloads,
    string ProgramFiles,
    string ProgramFilesX86,
    string WindowsDirectory,
    // Dossiers supplémentaires (v0.9.2, installation classique) :
    // menu Démarrer utilisateur, Bureau et menu Démarrer communs
    // (tous les utilisateurs), ProgramData. Vides si inconnus.
    string Programs = "",
    string CommonDesktop = "",
    string CommonPrograms = "",
    string CommonApplicationData = "");

/// <summary>
/// Politique de destination de l'installation publique.
///
/// - Destination par défaut : %LocalAppData%\Programs\Launcher
///   (dossier utilisateur, aucun droit administrateur).
/// - Jamais dans Téléchargements, Documents ni sur le Bureau : ce sont
///   des dossiers de fichiers personnels, pas des dossiers
///   d'installation, et l'application y serait mélangée aux documents.
/// - Jamais à la racine d'un volume, dans le profil lui-même ou dans
///   le dossier Windows (risques de suppression massive en cas
///   d'erreur).
/// - Program Files / ProgramData sont acceptés (v0.9.2) : ce sont des
///   zones machine, installation pour tous les utilisateurs avec
///   élévation administrateur propre demandée avant le
///   téléchargement (voir <see cref="ClassifyScope"/>).
/// - Si l'utilisateur choisit un dossier parent (par exemple
///   D:\Jeux), l'application va dans D:\Jeux\Launcher : le chemin
///   final est toujours affiché avant installation.
/// </summary>
public static class DestinationPolicy
{
    public const string DefaultAppName = "Launcher";

    /// <summary>Dossiers connus de la machine courante (Windows).</summary>
    public static KnownFolders CurrentFolders() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads"),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));

    public static string DefaultDestination(KnownFolders folders, string appName = DefaultAppName) =>
        Normalize(folders.LocalApplicationData) + "\\Programs\\" + appName;

    /// <summary>
    /// Transforme le dossier choisi en dossier d'installation final :
    /// ajoute le nom de l'application sauf s'il y est déjà.
    /// </summary>
    public static string ResolveDestination(string selected, string appName = DefaultAppName)
    {
        if (string.IsNullOrWhiteSpace(selected))
            return string.Empty;
        string trimmed = selected.Trim().TrimEnd('\\', '/');
        if (trimmed.Length == 0)
            return string.Empty;
        string last = LastSegment(trimmed);
        if (string.Equals(last, appName, StringComparison.OrdinalIgnoreCase))
            return trimmed;
        return trimmed + "\\" + appName;
    }

    /// <summary>
    /// Valide un dossier d'installation final. Retourne null si le
    /// dossier est accepté, sinon un message d'erreur en français.
    /// Les comparaisons sont insensibles à la casse et aux séparateurs
    /// finaux, comme sous Windows.
    /// </summary>
    public static string? Validate(string destination, KnownFolders folders)
    {
        if (string.IsNullOrWhiteSpace(destination))
            return "Choisis un dossier de destination.";

        string dest = Normalize(destination);

        if (!IsRooted(dest))
            return "Le dossier de destination doit être un chemin complet (par exemple C:\\Users\\…\\AppData\\Local\\Programs\\Launcher).";

        if (dest.StartsWith("\\\\", StringComparison.Ordinal))
            return "Les dossiers réseau ne sont pas acceptés pour l'installation.";

        if (IsDriveRoot(dest))
            return "Impossible d'installer à la racine d'un disque. Choisis un dossier.";

        foreach (char c in dest)
        {
            if (c is '<' or '>' or '"' or '|' or '?' or '*')
                return "Le chemin contient un caractère interdit sous Windows.";
        }

        string profile = Normalize(folders.UserProfile);
        if (EqualsPath(dest, profile))
            return "Impossible d'installer directement dans ton dossier utilisateur. Choisis un sous-dossier.";

        if (IsInside(dest, folders.Downloads))
            return "Impossible d'installer dans Téléchargements : ce dossier est fait pour les fichiers téléchargés, pas pour les applications.";
        if (IsInside(dest, folders.Documents))
            return "Impossible d'installer dans Documents : ce dossier est fait pour tes documents, pas pour les applications.";
        if (IsInside(dest, folders.Desktop))
            return "Impossible d'installer sur le Bureau : choisis un vrai dossier d'installation, un raccourci sera créé sur le Bureau.";
        if (EqualsPath(dest, folders.ProgramFiles)
            || EqualsPath(dest, folders.ProgramFilesX86)
            || EqualsPath(dest, folders.CommonApplicationData))
            return "Impossible d'installer directement dans ce dossier système. Choisis un sous-dossier (par exemple Program Files\\Launcher).";
        if (IsInside(dest, folders.WindowsDirectory))
            return "Impossible d'installer dans le dossier Windows.";

        return null;
    }

    /// <summary>
    /// Portée de l'installation pour une destination : machine si elle
    /// est dans Program Files, Program Files (x86) ou ProgramData
    /// (tous les utilisateurs, HKLM, élévation), utilisateur sinon
    /// (HKCU, aucun droit administrateur).
    /// </summary>
    public static InstallScope ClassifyScope(string destination, KnownFolders folders) =>
        IsInside(destination, folders.ProgramFiles)
        || IsInside(destination, folders.ProgramFilesX86)
        || IsInside(destination, folders.CommonApplicationData)
            ? InstallScope.Machine
            : InstallScope.PerUser;

    /// <summary>
    /// Vrai si l'installation demande une élévation administrateur
    /// avant tout téléchargement : portée machine sans droits admin.
    /// </summary>
    public static bool RequiresElevation(
        string destination, KnownFolders folders, bool isAdministrator) =>
        ClassifyScope(destination, folders) == InstallScope.Machine
        && !isAdministrator;

    /// <summary>Normalise séparateurs et séparateur final, sans toucher au disque.</summary>
    public static string Normalize(string path)
    {
        string p = path.Trim().Replace('/', '\\');
        while (p.Length > 3 && p.EndsWith('\\'))
            p = p[..^1];
        return p;
    }

    public static bool EqualsPath(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Vrai si <paramref name="path"/> est <paramref name="folder"/> ou un de ses sous-dossiers.</summary>
    public static bool IsInside(string path, string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return false;
        string p = Normalize(path);
        string f = Normalize(folder);
        return EqualsPath(p, f)
            || p.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRooted(string path) =>
        path.Length >= 3
        && char.IsLetter(path[0])
        && path[1] == ':'
        && path[2] == '\\';

    private static bool IsDriveRoot(string path) =>
        path.Length == 3 && IsRooted(path);

    private static string LastSegment(string path)
    {
        string p = Normalize(path);
        int idx = p.LastIndexOf('\\');
        return idx < 0 ? p : p[(idx + 1)..];
    }
}
