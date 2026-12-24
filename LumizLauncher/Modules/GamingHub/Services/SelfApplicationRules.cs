using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>
/// Exclusion de l'application elle-même (v0.9.9, demande de Liam :
/// « exclure launcher au passage parce que sinon sa l'inclu »).
/// Launcher / Lumiz Launcher installé apparaît dans le registre, les
/// raccourcis et le dossier Programs : sans cette règle, le scan le
/// traitait comme un candidat jeu (IGDB connaît des jeux « Launcher »).
/// L'app, son installateur et son désinstallateur ne sont jamais des
/// jeux : exclus avant toute requête IGDB, retirés de la bibliothèque
/// s'ils y étaient entrés, et refusés en ajout manuel.
///
/// Prudence : « launcher.exe » seul est générique (Rockstar, jeux…).
/// Il ne désigne notre app que combiné à un nom d'app connu ou à un
/// dossier d'installation connu (Programs\Launcher, Laboratoire
/// Lumiz), ou au chemin exact du processus courant.
/// </summary>
public static class SelfApplicationRules
{
    private static readonly HashSet<string> SelfNames = new(StringComparer.Ordinal)
    {
        "launcher",
        "lumiz launcher",
        "install launcher",
        "uninstall launcher",
        "uninstaller",
        "lumizlauncher",
        "lumizlauncher uninstall"
    };

    private static readonly HashSet<string> SelfExecutables =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "Launcher.exe",
            "LumizLauncher.exe",
            "Install Launcher.exe",
            "Uninstaller.exe",
            "LumizLauncher.Uninstall.exe"
        };

    /// <summary>Vrai si le candidat est cette application (ou son installateur/désinstallateur).</summary>
    /// <param name="selfExecutablePath">
    /// Chemin du processus courant (Environment.ProcessPath en
    /// production) : même dossier = même installation, exclue.
    /// </param>
    public static bool IsSelfApplication(
        string? name, string? executablePath, string? installPath = null,
        string? selfExecutablePath = null)
    {
        string path = (executablePath ?? string.Empty).Trim().Trim('"');
        string exe = path.Split('\\', '/').LastOrDefault() ?? string.Empty;
        string normalizedName =
            GameRecognitionService.NormalizeName(name ?? string.Empty);

        // Même installation que le processus courant : certain.
        if (!string.IsNullOrWhiteSpace(selfExecutablePath) && path.Length > 0)
        {
            string selfDir = DirectoryOf(selfExecutablePath);
            string dir = DirectoryOf(path);
            if (selfDir.Length > 0 &&
                string.Equals(selfDir, dir, StringComparison.OrdinalIgnoreCase) &&
                SelfExecutables.Contains(exe))
                return true;
        }

        if (!SelfExecutables.Contains(exe))
            return false;

        // Exe propre à l'app + nom d'app connu.
        if (SelfNames.Contains(normalizedName))
            return true;

        // Exe propre à l'app + dossier d'installation connu.
        string haystack = (path + " " + (installPath ?? string.Empty))
            .Replace('/', '\\').ToLowerInvariant();
        return haystack.Contains("\\programs\\launcher\\") ||
               haystack.Contains("\\laboratoire lumiz\\") ||
               haystack.Contains("\\lumiz launcher\\") ||
               haystack.EndsWith("\\programs\\launcher");
    }

    public static bool IsSelfApplication(GameEntry application) =>
        IsSelfApplication(
            application.Name, application.ExecutablePath,
            application.InstallPath, Environment.ProcessPath);

    private static string DirectoryOf(string path)
    {
        string trimmed = path.Trim().Trim('"').Replace('/', '\\');
        int cut = trimmed.LastIndexOf('\\');
        return cut > 0 ? trimmed[..cut] : string.Empty;
    }
}
