using System.IO;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>
/// Chemin de lancement d'un jeu (v0.8.2, bug réel du 23/12 : le bouton
/// « Lancer » de Stumble Guys ouvrait la visionneuse d'images sur un
/// fichier .ico). Cause racine : l'ancien scan stockait le DisplayIcon
/// du registre comme chemin de lancement. Règle : « Lancer » exécute
/// toujours l'exécutable réel du jeu, jamais une icône ou une image.
/// Les entrées existantes pointant vers une icône sont réparées vers
/// l'exe du dossier d'installation.
/// </summary>
public static class GameLaunchRules
{
    private static readonly HashSet<string> LaunchableExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".exe", ".bat", ".cmd", ".lnk" };

    /// <summary>Vrai si le chemin peut être lancé (jamais .ico/.png/.jpg…).</summary>
    public static bool IsLaunchablePath(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        LaunchableExtensions.Contains(Path.GetExtension(path.Trim().Trim('"')));

    /// <summary>
    /// Chemin réellement lancé pour un jeu : le chemin stocké s'il est
    /// lançable, sinon l'exe réel retrouvé dans le dossier
    /// d'installation (ou le dossier du chemin stocké, typiquement
    /// celui de l'icône). Chaîne vide si aucun exe réel n'est trouvé :
    /// l'appelant affiche un message, il n'ouvre jamais une image.
    /// </summary>
    public static string ResolveLaunchPath(
        GameEntry game,
        Func<string, bool>? fileExists = null,
        Func<string, IEnumerable<string>>? listExecutables = null)
    {
        ArgumentNullException.ThrowIfNull(game);
        fileExists ??= File.Exists;
        listExecutables ??= DefaultListExecutables;

        string stored = (game.ExecutablePath ?? string.Empty).Trim().Trim('"');
        if (IsLaunchablePath(stored) && fileExists(stored))
            return stored;
        if (IsLaunchablePath(stored) && string.IsNullOrWhiteSpace(game.InstallPath))
            return stored; // lançable mais absent : anti-purge, message clair

        string resolved = ApplicationDiscoveryRules.ResolveExecutablePath(
            new RegistryApplicationEntry(
                DisplayName: game.Name,
                DisplayIcon: stored,
                InstallLocation: string.IsNullOrWhiteSpace(game.InstallPath)
                    ? ParentFolder(stored)
                    : game.InstallPath,
                Publisher: game.InstalledPublisher,
                DisplayVersion: game.InstalledDisplayVersion,
                UninstallString: null),
            fileExists,
            listExecutables);
        if (resolved.Length > 0)
            return resolved;
        return IsLaunchablePath(stored) ? stored : string.Empty;
    }

    /// <summary>Dossier parent d'un chemin Windows, séparateurs \ ou /.</summary>
    internal static string ParentFolder(string path)
    {
        int cut = Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/'));
        return cut > 0 ? path[..cut] : string.Empty;
    }

    internal static IEnumerable<string> DefaultListExecutables(string folder)
    {
        try
        {
            return Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, "*.exe", SearchOption.TopDirectoryOnly)
                : Enumerable.Empty<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Enumerable.Empty<string>();
        }
    }
}
