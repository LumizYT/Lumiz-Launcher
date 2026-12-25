using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>Un raccourci résolu (menu Démarrer, Bureau) : nom + cible réelle.</summary>
public sealed record ShortcutEntry(string Name, string TargetPath, string? Arguments = null);

/// <summary>
/// Découverte au-delà du registre Uninstall (v0.8.3, retour réel du
/// 23/12 : Petit Planet absent alors que Genshin Impact était là).
/// Petit Planet s'installe par HoYoPlay ou l'Epic Games Store : ces
/// jeux ne créent pas toujours d'entrée Uninstall exploitable, le
/// registre seul les rate. Sources inspectées en plus, toutes en
/// lecture seule :
/// - bibliothèques Steam (libraryfolders.vdf + appmanifest_*.acf) ;
/// - manifests Epic Games (*.item) ;
/// - dossiers de jeux connus (HoYoPlay\games, XboxGames, Epic Games,
///   GOG Games, Games, Jeux) : un sous-dossier = un candidat ;
/// - raccourcis menu Démarrer et Bureau résolus vers leur exe réel.
/// Règles pures ici (parsers + construction), l'accès disque/registre
/// vit dans ApplicationDiscoveryService. Déduplication par exe réel,
/// la source boutique gagne sur le registre/raccourci.
/// </summary>
public static class GameLibraryDiscoveryRules
{
    // ---------- Steam ----------

    /// <summary>Chemins des bibliothèques Steam depuis libraryfolders.vdf.</summary>
    public static List<string> ParseSteamLibraryFolders(string vdfContent)
    {
        var folders = new List<string>();
        foreach (Match match in Regex.Matches(
                     vdfContent, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase))
        {
            string path = match.Groups[1].Value.Replace("\\\\", "\\").Trim();
            if (path.Length > 0 &&
                !folders.Contains(path, StringComparer.OrdinalIgnoreCase))
                folders.Add(path);
        }
        return folders;
    }

    /// <summary>Nom, dossier d'installation et appid d'un appmanifest_*.acf.</summary>
    public static (string? Name, string? InstallDir, string? AppId)
        ParseSteamAppManifest(string acfContent)
    {
        string? Value(string key)
        {
            var match = Regex.Match(
                acfContent, $"\"{key}\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
            return match.Success && match.Groups[1].Value.Trim().Length > 0
                ? match.Groups[1].Value.Trim()
                : null;
        }
        return (Value("name"), Value("installdir"), Value("appid"));
    }

    /// <summary>
    /// Candidat Steam : exe réel résolu dans steamapps\common\&lt;installdir&gt;.
    /// Sans exe réel, aucun candidat (jamais un chemin inventé).
    /// </summary>
    public static GameEntry? BuildSteamGame(
        string libraryFolder, string acfContent,
        Func<string, IEnumerable<string>> listExecutables)
    {
        var (name, installDir, appId) = ParseSteamAppManifest(acfContent);
        if (name is null || installDir is null)
            return null;
        // Outils Steam (Proton, runtimes, redistribuables) : pas des jeux.
        string normalized = GameRecognitionService.NormalizeName(name);
        if (normalized.StartsWith("proton") ||
            normalized.Contains("steam linux runtime") ||
            normalized.Contains("steamworks common redistributables"))
            return null;
        string folder = WinCombine(libraryFolder, "steamapps", "common", installDir);
        string exe = ResolveGameExecutable(name, folder, listExecutables);
        if (exe.Length == 0)
            return null;
        return new GameEntry
        {
            Name = name,
            ExecutablePath = exe,
            InstallPath = folder,
            ExecutableName = WinFileName(exe),
            IsInstalled = true,
            Platform = "Steam",
            PlatformGameId = appId,
            DiscoverySource = "Steam"
        };
    }

    // ---------- Epic Games ----------

    /// <summary>
    /// Candidat Epic depuis un manifest *.item : DisplayName,
    /// InstallLocation et LaunchExecutable (relatif au dossier).
    /// </summary>
    public static GameEntry? BuildEpicGame(
        string itemJson, Func<string, bool> fileExists,
        Func<string, IEnumerable<string>> listExecutables)
    {
        try
        {
            using var doc = JsonDocument.Parse(itemJson);
            var root = doc.RootElement;
            string? Get(string key) =>
                root.TryGetProperty(key, out var value) &&
                value.ValueKind == JsonValueKind.String
                    ? value.GetString()?.Trim()
                    : null;
            string? name = Get("DisplayName");
            string? install = Get("InstallLocation");
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(install))
                return null;
            string? launch = Get("LaunchExecutable");
            string exe = string.Empty;
            if (!string.IsNullOrWhiteSpace(launch))
            {
                string candidate = IsWindowsRooted(launch)
                    ? launch
                    : WinCombine(install, launch.Replace('/', '\\'));
                if (candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                    fileExists(candidate))
                    exe = candidate;
            }
            if (exe.Length == 0)
                exe = ResolveGameExecutable(name, install, listExecutables);
            if (exe.Length == 0)
                return null;
            return new GameEntry
            {
                Name = name,
                ExecutablePath = exe,
                InstallPath = install,
                ExecutableName = WinFileName(exe),
                IsInstalled = true,
                Platform = "Epic Games",
                PlatformGameId = Get("AppName"),
                DiscoverySource = "Epic Games"
            };
        }
        catch (JsonException)
        {
            return null; // manifest illisible : ignoré, jamais bloquant
        }
    }

    // ---------- Dossiers de jeux connus ----------

    /// <summary>
    /// Candidats d'un dossier de jeux connu (HoYoPlay\games, XboxGames…) :
    /// chaque sous-dossier contenant un exe réel est un candidat nommé
    /// comme le dossier. C'est la source qui trouve Petit Planet
    /// installé par HoYoPlay sans entrée registre exploitable.
    /// </summary>
    public static List<GameEntry> BuildFolderGames(
        string rootFolder, string source,
        IEnumerable<string> subFolders,
        Func<string, IEnumerable<string>> listExecutables)
    {
        var games = new List<GameEntry>();
        foreach (string folder in subFolders)
        {
            string name = WinFileName(folder.TrimEnd('\\', '/'));
            if (string.IsNullOrWhiteSpace(name))
                continue;
            // Dossiers internes des lanceurs, jamais des jeux.
            string normalized = GameRecognitionService.NormalizeName(name);
            if (normalized is "launcher" or "temp" or "cache" or "downloads"
                or "common" or "steamapps" or "content" or "data")
                continue;
            string exe = ResolveGameExecutable(name, folder, listExecutables);
            if (exe.Length == 0)
                continue;
            games.Add(new GameEntry
            {
                Name = CleanFolderGameName(name),
                ExecutablePath = exe,
                InstallPath = folder,
                ExecutableName = WinFileName(exe),
                IsInstalled = true,
                DiscoverySource = source
            });
        }
        return games;
    }

    /// <summary>« Genshin Impact game » (dossier HoYoPlay) → « Genshin Impact ».</summary>
    internal static string CleanFolderGameName(string folderName)
    {
        string name = folderName.Trim();
        if (name.EndsWith(" game", StringComparison.OrdinalIgnoreCase) &&
            name.Length > 5)
            name = name[..^5].Trim();
        return name;
    }

    // ---------- Raccourcis ----------

    /// <summary>
    /// Candidats depuis les raccourcis menu Démarrer / Bureau résolus :
    /// cible .exe réelle uniquement, désinstallateurs et aides écartés.
    /// Un raccourci n'est pas un signal de confiance : IGDB et les
    /// signaux convergents trancheront comme pour le registre.
    /// </summary>
    public static List<GameEntry> BuildShortcutGames(
        IEnumerable<ShortcutEntry> shortcuts, Func<string, bool> fileExists)
    {
        var games = new List<GameEntry>();
        foreach (var shortcut in shortcuts)
        {
            string target = (shortcut.TargetPath ?? string.Empty).Trim().Trim('"');
            // Cible exe réelle, ou protocole de jeu (steam://rungameid/…,
            // roblox-player:, minecraft:, shell:AppsFolder\…) : aucun
            // fichier à vérifier pour un protocole.
            bool protocol = GameLaunchRules.IsProtocolLaunchPath(target);
            if (!protocol &&
                (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                 !fileExists(target)))
                continue;
            string name = (shortcut.Name ?? string.Empty).Trim();
            if (name.Length == 0)
                continue;
            string normalized = GameRecognitionService.NormalizeName(name);
            if (normalized.Contains("uninstall") || normalized.Contains("desinstaller") ||
                normalized.Contains("désinstaller") || normalized.StartsWith("help") ||
                normalized.Contains("aide"))
                continue;
            games.Add(new GameEntry
            {
                Name = name,
                ExecutablePath = target,
                InstallPath = protocol ? string.Empty : WinDirectoryName(target),
                ExecutableName = WinFileName(target),
                IsInstalled = true,
                DiscoverySource = "Raccourci"
            });
        }
        return games;
    }

    /// <summary>Nom et cible d'un fichier .url (steam://rungameid/… inclus).</summary>
    public static ShortcutEntry? ParseUrlShortcut(string name, string content)
    {
        foreach (string line in content.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
            {
                string url = trimmed[4..].Trim();
                return url.Length > 0 ? new ShortcutEntry(name, url) : null;
            }
        }
        return null;
    }

    // ---------- Commun ----------

    /// <summary>
    /// Exe réel d'un dossier de jeu : meilleur .exe du dossier (puis de
    /// ses sous-dossiers directs type Binaries\Win64), jamais un
    /// désinstallateur/updater/helper.
    /// </summary>
    public static string ResolveGameExecutable(
        string gameName, string folder,
        Func<string, IEnumerable<string>> listExecutables)
    {
        var candidates = listExecutables(folder)
            .Where(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .Where(p => !ApplicationDiscoveryRules.IsNonGameExecutableName(p))
            .ToList();
        if (candidates.Count == 0)
            return string.Empty;
        string wanted = GameRecognitionService.NormalizeName(gameName)
            .Replace(" ", string.Empty);
        return candidates
            .OrderByDescending(p =>
            {
                string exe = GameRecognitionService.NormalizeName(
                    WinFileNameWithoutExtension(p)).Replace(" ", string.Empty);
                if (exe == wanted) return 3;
                if (wanted.Length > 0 && (wanted.Contains(exe) || exe.Contains(wanted)))
                    return 2;
                // Exe dans le dossier racine du jeu plutôt qu'un sous-outil.
                string dir = WinDirectoryName(p);
                return string.Equals(dir, folder, StringComparison.OrdinalIgnoreCase)
                    ? 1 : 0;
            })
            .ThenBy(p => p.Length)
            .First();
    }

    /// <summary>
    /// Fusionne les sources en dédupliquant par exe réel : la source
    /// boutique (Steam/Epic/GOG/HoYoPlay/dossier jeux) gagne sur le
    /// registre et les raccourcis, l'éditeur registre complète si absent.
    /// </summary>
    public static List<GameEntry> MergeSources(
        IEnumerable<GameEntry> applications)
    {
        var byExe = new Dictionary<string, GameEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var application in applications)
        {
            if (string.IsNullOrWhiteSpace(application.ExecutablePath))
                continue;
            string key = application.ExecutablePath.Trim();
            if (!byExe.TryGetValue(key, out var existing))
            {
                byExe[key] = application;
                continue;
            }
            bool newTrusted = NonGameSignalRules.IsTrustedGameSource(
                application.DiscoverySource);
            bool existingTrusted = NonGameSignalRules.IsTrustedGameSource(
                existing.DiscoverySource);
            if (newTrusted && !existingTrusted)
            {
                application.InstalledPublisher ??= existing.InstalledPublisher;
                application.InstalledDisplayVersion ??= existing.InstalledDisplayVersion;
                byExe[key] = application;
            }
            else
            {
                existing.InstalledPublisher ??= application.InstalledPublisher;
                existing.InstalledDisplayVersion ??= application.InstalledDisplayVersion;
            }
        }
        return byExe.Values.ToList();
    }

    // Chemins Windows manipulés en texte : le code tourne sous Windows,
    // mais les tests tournent aussi hors Windows où « \ » n'est pas un
    // séparateur pour System.IO.Path.
    internal static string WinCombine(string first, params string[] parts)
    {
        string result = first.TrimEnd('\\', '/');
        foreach (string part in parts)
            result += "\\" + part.Trim('\\', '/');
        return result;
    }

    internal static string WinFileName(string path) =>
        path.Trim().Trim('"').Split('\\', '/').LastOrDefault() ?? string.Empty;

    internal static string WinFileNameWithoutExtension(string path)
    {
        string file = WinFileName(path);
        int dot = file.LastIndexOf('.');
        return dot > 0 ? file[..dot] : file;
    }

    internal static string WinDirectoryName(string path)
    {
        string trimmed = path.Trim().Trim('"').TrimEnd('\\', '/');
        int cut = trimmed.LastIndexOfAny(new[] { '\\', '/' });
        return cut > 0 ? trimmed[..cut] : string.Empty;
    }

    private static bool IsWindowsRooted(string path) =>
        path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' &&
        (path[2] == '\\' || path[2] == '/');
}
