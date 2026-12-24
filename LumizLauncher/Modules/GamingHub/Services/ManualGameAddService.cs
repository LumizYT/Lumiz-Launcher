using System.IO;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>Résultat d'un ajout manuel depuis les Paramètres (v0.8.4).</summary>
public enum ManualAddOutcome
{
    Added,
    AlreadyInLibrary,
    InvalidPath,
    SelfApplication
}

/// <summary>
/// Ajout manuel d'un jeu (v0.8.4, demande de Liam : bouton caché
/// dans Paramètres &gt; Général &gt; Bibliothèque, pour les jeux hors
/// vrais stores que la détection rate). Le choix de Liam fait foi :
/// aucune reconnaissance IGDB n'est exigée pour ajouter, IGDB ne
/// sert qu'à enrichir (jaquette/métadonnées) quand il répond.
/// Un jeu manuel est marqué IsManuallyAdded, confirmé durablement,
/// et n'est jamais retiré par un scan ou un nettoyage ; seul
/// « Retirer » dans le Gaming Hub peut l'enlever.
/// </summary>
public static class ManualGameAddService
{
    /// <summary>
    /// Nom prérempli depuis le chemin choisi : exe/raccourci sans
    /// extension, dossier tel quel, suffixes Launcher/Player retirés.
    /// Modifiable par Liam avant confirmation.
    /// </summary>
    public static string SuggestName(string chosenPath)
    {
        string path = (chosenPath ?? string.Empty).Trim().Trim('"');
        if (path.Length == 0)
            return string.Empty;
        string file = GameLibraryDiscoveryRules.WinFileName(
            path.TrimEnd('\\', '/'));
        string name = file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                      file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ||
                      file.EndsWith(".url", StringComparison.OrdinalIgnoreCase) ||
                      file.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ||
                      file.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
            ? GameLibraryDiscoveryRules.WinFileNameWithoutExtension(file)
            : file;
        return ExtendedDiscoveryRules.CleanCandidateName(name);
    }

    /// <summary>
    /// Construit le candidat depuis le chemin choisi : exe direct,
    /// raccourci .lnk/.url résolu par l'appelant, ou dossier dont
    /// l'exe réel est résolu (jamais un désinstallateur/updater).
    /// Null si aucun chemin lançable réel.
    /// </summary>
    public static GameEntry? BuildCandidate(
        string chosenPath,
        string? displayName,
        Func<string, bool>? fileExists = null,
        Func<string, IEnumerable<string>>? listExecutables = null,
        Func<string, string?>? resolveShortcut = null)
    {
        string path = (chosenPath ?? string.Empty).Trim().Trim('"');
        if (path.Length == 0)
            return null;
        fileExists ??= File.Exists;
        listExecutables ??= GameLaunchRules.DefaultListExecutables;

        string launchPath = path;
        if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) &&
            resolveShortcut is not null)
        {
            string? target = resolveShortcut(path);
            if (!string.IsNullOrWhiteSpace(target))
                launchPath = target.Trim().Trim('"');
        }
        else if (path.EndsWith(".url", StringComparison.OrdinalIgnoreCase) &&
                 resolveShortcut is not null)
        {
            string? target = resolveShortcut(path);
            if (!string.IsNullOrWhiteSpace(target))
                launchPath = target.Trim().Trim('"');
        }

        string installPath;
        if (GameLaunchRules.IsLaunchablePath(launchPath) &&
            (GameLaunchRules.IsProtocolLaunchPath(launchPath) ||
             fileExists(launchPath)))
        {
            installPath = GameLibraryDiscoveryRules.WinDirectoryName(launchPath);
        }
        else
        {
            // Dossier choisi : exe réel dedans, sinon aucun candidat.
            string name0 = SuggestName(path);
            string exe = GameLibraryDiscoveryRules.ResolveGameExecutable(
                name0, path, listExecutables);
            if (exe.Length == 0)
                return null;
            launchPath = exe;
            installPath = path;
        }

        string name = string.IsNullOrWhiteSpace(displayName)
            ? SuggestName(path)
            : displayName.Trim();
        if (name.Length == 0)
            name = SuggestName(launchPath);
        if (name.Length == 0)
            return null;

        return new GameEntry
        {
            Name = name,
            ExecutablePath = launchPath,
            InstallPath = installPath,
            ExecutableName = GameLibraryDiscoveryRules.WinFileName(launchPath),
            IsInstalled = true,
            DiscoverySource = "Ajout manuel",
            IsManuallyAdded = true
        };
    }

    /// <summary>
    /// Ajoute le candidat confirmé par Liam. Doublon (même chemin
    /// lançable déjà en bibliothèque) détecté sans écraser l'entrée
    /// existante ; une ancienne réponse non/ignorer sur ce chemin
    /// est remplacée par son choix explicite d'aujourd'hui.
    /// </summary>
    public static ManualAddOutcome AddConfirmed(
        GameLibraryService library, GameEntry candidate)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(candidate);
        if (!GameLaunchRules.IsLaunchablePath(candidate.ExecutablePath))
            return ManualAddOutcome.InvalidPath;
        // L'application elle-même n'est jamais un jeu (v0.9.9),
        // même ajoutée à la main par erreur.
        if (SelfApplicationRules.IsSelfApplication(candidate))
            return ManualAddOutcome.SelfApplication;

        candidate.IsManuallyAdded = true;
        candidate.DiscoverySource ??= "Ajout manuel";

        var existing = library.Data.Games.FirstOrDefault(g =>
            string.Equals(
                Core.Data.LumizDatabase.NormalizePath(g.ExecutablePath),
                Core.Data.LumizDatabase.NormalizePath(candidate.ExecutablePath),
                StringComparison.Ordinal));
        if (existing is not null)
        {
            // Déjà là : le marquer manuel le protège des nettoyages,
            // sans toucher à son nom, sa jaquette ni son temps de jeu.
            if (!existing.IsManuallyAdded)
            {
                existing.IsManuallyAdded = true;
                library.UpdateGame(existing);
            }
            return ManualAddOutcome.AlreadyInLibrary;
        }

        return library.AddGame(candidate)
            ? ManualAddOutcome.Added
            : ManualAddOutcome.AlreadyInLibrary;
    }
}
