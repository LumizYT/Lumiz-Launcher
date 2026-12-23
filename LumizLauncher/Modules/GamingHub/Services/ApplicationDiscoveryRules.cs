using System.IO;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>Une entrée brute de la clé registre Uninstall (lecture seule).</summary>
public sealed record RegistryApplicationEntry(
    string? DisplayName,
    string? DisplayIcon,
    string? InstallLocation,
    string? Publisher,
    string? DisplayVersion,
    string? UninstallString,
    bool SystemComponent = false,
    string? ReleaseType = null,
    string? ParentKeyName = null);

/// <summary>
/// Règles pures de découverte des applications installées (v0.8.2).
/// Le scan doit inspecter TOUTES les applications installées (registre
/// HKLM + HKCU, vues 64 et 32 bits) pour qu'aucun jeu ne manque :
/// avant, une entrée sans DisplayIcon exploitable (icône .ico/.dll,
/// désinstallateur, chemin absent) était soit ignorée par le planificateur
/// (exécutable vide), soit enregistrée avec le mauvais exécutable.
///
/// Ici : chaque entrée avec un nom est inspectée, l'exécutable réel est
/// résolu (DisplayIcon si c'est un vrai .exe existant, sinon recherche
/// dans le dossier d'installation), et seules les entrées qui ne sont
/// pas des applications (composants système, mises à jour enfants)
/// sont écartées. Aucun filtre par nom d'outil : c'est IGDB qui tranche.
/// </summary>
public static class ApplicationDiscoveryRules
{
    private static readonly string[] NonGameExecutableHints =
    {
        "unins", "uninstall", "setup", "install", "update", "updater",
        "crash", "helper", "service", "repair", "redist", "vcredist",
        "dxsetup", "dotnet", "vc_redist"
    };

    /// <summary>
    /// Vrai si l'entrée registre est une application à inspecter.
    /// Les composants système et les mises à jour enfants (KB…, hotfix)
    /// ne sont pas des applications installées.
    /// </summary>
    public static bool IsInspectableApplication(RegistryApplicationEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.DisplayName))
            return false;
        if (entry.SystemComponent)
            return false;
        if (!string.IsNullOrWhiteSpace(entry.ParentKeyName))
            return false;
        string release = (entry.ReleaseType ?? string.Empty).Trim();
        return !release.Contains("update", StringComparison.OrdinalIgnoreCase) &&
               !release.Contains("hotfix", StringComparison.OrdinalIgnoreCase) &&
               !release.Contains("security", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Chemin d'exécutable propre depuis une valeur registre
    /// (DisplayIcon « C:\…\app.exe,0 », UninstallString citée avec
    /// arguments…), ou chaîne vide si ce n'est pas un .exe.
    /// </summary>
    public static string NormalizeExecutablePath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;
        string path = raw.Trim();
        if (path.StartsWith('"'))
        {
            int closing = path.IndexOf('"', 1);
            if (closing > 1)
                path = path[1..closing];
            else
                path = path.Trim('"');
        }
        else
        {
            // « C:\…\app.exe,0 » (index d'icône) ou « C:\…\app.exe /S ».
            int exeEnd = path.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeEnd >= 0)
                path = path[..(exeEnd + 4)];
            int comma = path.IndexOf(',');
            if (comma >= 0)
                path = path[..comma];
            path = path.Trim().Trim('"');
        }
        return path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? path
            : string.Empty;
    }

    /// <summary>
    /// Résout l'exécutable réel d'une entrée : DisplayIcon s'il existe,
    /// sinon le meilleur .exe du dossier d'installation (ou du dossier
    /// du désinstallateur). <paramref name="fileExists"/> et
    /// <paramref name="listExecutables"/> sont injectés pour les tests.
    /// Retourne une chaîne vide si aucun exécutable réel n'est trouvé :
    /// l'entrée est alors comptée inspectée mais ne peut pas être
    /// proposée comme jeu lançable.
    /// </summary>
    public static string ResolveExecutablePath(
        RegistryApplicationEntry entry,
        Func<string, bool> fileExists,
        Func<string, IEnumerable<string>> listExecutables)
    {
        string icon = NormalizeExecutablePath(entry.DisplayIcon);
        if (icon.Length > 0 && fileExists(icon) && !IsNonGameExecutable(icon))
            return icon;

        var folders = new List<string>();
        if (!string.IsNullOrWhiteSpace(entry.InstallLocation))
            folders.Add(entry.InstallLocation.Trim().Trim('"'));
        string uninstaller = NormalizeExecutablePath(entry.UninstallString);
        string? uninstallFolder = uninstaller.Length > 0
            ? Path.GetDirectoryName(uninstaller)
            : null;
        if (!string.IsNullOrWhiteSpace(uninstallFolder) &&
            !folders.Contains(uninstallFolder, StringComparer.OrdinalIgnoreCase))
            folders.Add(uninstallFolder);
        if (icon.Length > 0 && Path.GetDirectoryName(icon) is { Length: > 0 } iconFolder &&
            !folders.Contains(iconFolder, StringComparer.OrdinalIgnoreCase))
            folders.Add(iconFolder);

        foreach (string folder in folders)
        {
            var candidates = listExecutables(folder)
                .Where(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                .Where(p => !IsNonGameExecutable(p))
                .ToList();
            if (candidates.Count == 0)
                continue;
            // Préférer l'exécutable dont le nom ressemble au nom affiché.
            string wanted = GameRecognitionService.NormalizeName(entry.DisplayName ?? string.Empty)
                .Replace(" ", string.Empty);
            string? best = candidates
                .OrderByDescending(p =>
                {
                    string exe = GameRecognitionService.NormalizeName(
                        Path.GetFileNameWithoutExtension(p)).Replace(" ", string.Empty);
                    return exe == wanted ? 2 : wanted.Contains(exe) || exe.Contains(wanted) ? 1 : 0;
                })
                .ThenBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (best is not null)
                return best;
        }
        return string.Empty;
    }

    private static bool IsNonGameExecutable(string path) =>
        IsNonGameExecutableName(path);

    /// <summary>Vrai pour un désinstallateur/updater/helper, jamais l'exe d'un jeu.</summary>
    public static bool IsNonGameExecutableName(string path)
    {
        // Chemin Windows en texte (tests hors Windows aussi).
        string file = path.Trim().Trim('"').Split('\\', '/').LastOrDefault()
            ?? string.Empty;
        int dot = file.LastIndexOf('.');
        if (dot > 0) file = file[..dot];
        file = file.ToLowerInvariant();
        return NonGameExecutableHints.Any(hint => file.Contains(hint));
    }

    /// <summary>
    /// Transforme toutes les entrées registre en applications inspectées,
    /// dédupliquées par exécutable réel (la même application vue en
    /// HKLM 64, HKLM 32 et HKCU n'est inspectée qu'une fois).
    /// </summary>
    public static List<GameEntry> BuildApplications(
        IEnumerable<RegistryApplicationEntry> entries,
        Func<string, bool> fileExists,
        Func<string, IEnumerable<string>> listExecutables)
    {
        var applications = new List<GameEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (!IsInspectableApplication(entry))
                continue;
            string exe = ResolveExecutablePath(entry, fileExists, listExecutables);
            if (exe.Length == 0)
                continue; // inspectée, mais aucun exécutable réel à lancer
            if (!seen.Add(exe))
                continue;
            string install = !string.IsNullOrWhiteSpace(entry.InstallLocation)
                ? entry.InstallLocation.Trim().Trim('"')
                : Path.GetDirectoryName(exe) ?? string.Empty;
            applications.Add(new GameEntry
            {
                Name = entry.DisplayName!.Trim(),
                ExecutablePath = exe,
                InstallPath = install,
                ExecutableName = Path.GetFileName(exe),
                InstalledPublisher = entry.Publisher?.Trim(),
                InstalledDisplayVersion = entry.DisplayVersion?.Trim(),
                IsInstalled = true,
                DiscoverySource = "Registre"
            });
        }
        return applications;
    }
}
