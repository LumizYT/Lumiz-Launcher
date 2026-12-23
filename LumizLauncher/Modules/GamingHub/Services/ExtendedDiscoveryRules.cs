using System.IO;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>Un package Microsoft Store / UWP lu dans le registre AppModel.</summary>
public sealed record StorePackageEntry(
    string? DisplayName,
    string? PackageFamilyName,
    string? InstallLocation,
    string? Publisher,
    bool IsFramework = false,
    bool IsResourcePackage = false);

/// <summary>
/// Découverte élargie v0.8.4 (retour réel du 23/12 22 h 47 : « Sa
/// marche dans l'ensemble » mais Minecraft, Roblox et les jeux hors
/// vrais stores manquaient). Causes : Minecraft Bedrock vit dans
/// WindowsApps sans entrée Uninstall, Roblox s'installe dans
/// %LocalAppData%\Roblox\Versions, et les jeux portables/hors store
/// n'ont ni registre ni manifest de boutique.
///
/// Règles pures ici, accès disque/registre dans
/// ApplicationDiscoveryService. Aucun nom codé en dur ne vaut
/// « c'est un jeu » : chaque candidat passe ensuite par IGDB et les
/// signaux convergents, sauf bibliothèque de boutique établie.
/// </summary>
public static class ExtendedDiscoveryRules
{
    // ---------- Microsoft Store / UWP ----------

    /// <summary>
    /// Candidats Store : packages non-framework, nom affichable, et
    /// lancement par shell:AppsFolder\&lt;PackageFamilyName&gt;!App —
    /// l'AUMID standard, sans exe à inventer dans WindowsApps.
    /// Les applications Microsoft intégrées (Photos…) sont écartées
    /// ici et par NonGameSignalRules : IGDB tranche pour le reste.
    /// </summary>
    public static List<GameEntry> BuildStoreGames(
        IEnumerable<StorePackageEntry> packages)
    {
        var games = new List<GameEntry>();
        foreach (var package in packages)
        {
            if (package.IsFramework || package.IsResourcePackage)
                continue;
            string name = (package.DisplayName ?? string.Empty).Trim();
            string family = (package.PackageFamilyName ?? string.Empty).Trim();
            if (name.Length == 0 || family.Length == 0)
                continue;
            if (NonGameSignalRules.IsEstablishedNonGame(
                    name,
                    GameLibraryDiscoveryRules.WinCombine(
                        package.InstallLocation ?? string.Empty, "app.exe"),
                    package.InstallLocation,
                    package.Publisher))
                continue;
            games.Add(new GameEntry
            {
                Name = name,
                ExecutablePath = $@"shell:AppsFolder\{family}!App",
                InstallPath = package.InstallLocation ?? string.Empty,
                ExecutableName = family,
                InstalledPublisher = package.Publisher?.Trim(),
                IsInstalled = true,
                Platform = "Microsoft Store",
                PlatformGameId = family,
                DiscoverySource = "Microsoft Store"
            });
        }
        return games;
    }

    /// <summary>
    /// Nom de famille de package depuis un nom complet AppModel
    /// (« Microsoft.MinecraftUWP_1.21.0.0_x64__8wekyb3d8bbwe » →
    /// « Microsoft.MinecraftUWP_8wekyb3d8bbwe »).
    /// </summary>
    public static string PackageFamilyNameFromFullName(string packageFullName)
    {
        string full = (packageFullName ?? string.Empty).Trim();
        int publisherCut = full.LastIndexOf("__", StringComparison.Ordinal);
        int versionCut = full.IndexOf('_');
        if (publisherCut <= 0 || versionCut <= 0 || versionCut > publisherCut)
            return full;
        return full[..versionCut] + "_" + full[(publisherCut + 2)..];
    }

    // ---------- Dossiers portables / hors store ----------

    /// <summary>Sous-dossiers qui signent une structure de jeu portable.</summary>
    private static readonly HashSet<string> GameStructureFolders =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "data", "content", "assets", "engine", "binaries", "resources",
            "game", "games", "levels", "maps", "textures", "sounds",
            "music", "mods", "saves", "worlds", "packs", "libraries",
            "runtime", "versions"
        };

    /// <summary>
    /// Candidat portable : un dossier (Program Files, AppData…) avec
    /// un exe réel non-outil ET une structure de jeu (sous-dossier
    /// data/assets/engine… ou exe au nom du dossier). La structure
    /// seule ne suffit pas : IGDB doit encore confirmer le nom.
    /// C'est la source des jeux hors vrais stores.
    /// </summary>
    public static GameEntry? BuildPortableFolderGame(
        string folder,
        IEnumerable<string> executables,
        IEnumerable<string> subFolderNames)
    {
        string rawName = GameLibraryDiscoveryRules.WinFileName(
            folder.TrimEnd('\\', '/'));
        string name = CleanCandidateName(rawName);
        if (name.Length == 0)
            return null;
        string normalized = GameRecognitionService.NormalizeName(name);
        if (normalized is "common" or "common files" or "windowsapps" or
            "microsoft" or "google" or "temp" or "cache" or "programs")
            return null;

        string exe = GameLibraryDiscoveryRules.ResolveGameExecutable(
            name, folder, _ => executables);
        if (exe.Length == 0)
            return null;

        bool structure = subFolderNames.Any(sub =>
            GameStructureFolders.Contains(
                GameLibraryDiscoveryRules.WinFileName(sub.TrimEnd('\\', '/'))));
        string exeName = GameRecognitionService.NormalizeName(
            GameLibraryDiscoveryRules.WinFileNameWithoutExtension(exe))
            .Replace(" ", string.Empty);
        bool exeMatchesFolder = exeName.Length > 0 &&
            (exeName.Contains(normalized.Replace(" ", string.Empty)) ||
             normalized.Replace(" ", string.Empty).Contains(exeName));
        if (!structure && !exeMatchesFolder)
            return null;

        return new GameEntry
        {
            Name = name,
            ExecutablePath = exe,
            InstallPath = folder,
            ExecutableName = GameLibraryDiscoveryRules.WinFileName(exe),
            IsInstalled = true,
            DiscoverySource = "Dossier portable"
        };
    }

    /// <summary>
    /// Installation à versions (Roblox : Versions\version-xxx\
    /// RobloxPlayerBeta.exe) : le candidat est le dossier parent,
    /// l'exe réel est celui de la version la plus récente fournie.
    /// L'éditeur (Studio) est écarté par NonGameSignalRules.
    /// </summary>
    public static GameEntry? BuildVersionedInstallGame(
        string folder,
        IEnumerable<string> versionExecutables)
    {
        string name = CleanCandidateName(
            GameLibraryDiscoveryRules.WinFileName(folder.TrimEnd('\\', '/')));
        if (name.Length == 0)
            return null;
        var candidates = versionExecutables
            .Where(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .Where(p => !ApplicationDiscoveryRules.IsNonGameExecutableName(p))
            .Where(p => !NonGameSignalRules.IsEstablishedNonGame(
                name, p, folder, null))
            .OrderByDescending(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (candidates.Count == 0)
            return null;
        // Préférer l'exe « Player » au nom du dossier, sinon le premier.
        string wanted = GameRecognitionService.NormalizeName(name)
            .Replace(" ", string.Empty);
        string exe = candidates.FirstOrDefault(p =>
            GameRecognitionService.NormalizeName(
                    GameLibraryDiscoveryRules.WinFileNameWithoutExtension(p))
                .Replace(" ", string.Empty).Contains(wanted))
            ?? candidates[0];
        return new GameEntry
        {
            Name = name,
            ExecutablePath = exe,
            InstallPath = folder,
            ExecutableName = GameLibraryDiscoveryRules.WinFileName(exe),
            IsInstalled = true,
            DiscoverySource = "Dossier portable"
        };
    }

    /// <summary>
    /// « Minecraft Launcher » → « Minecraft », « Roblox Player » →
    /// « Roblox » : le suffixe d'accès n'est pas le titre du jeu.
    /// Sans ce nettoyage, la similarité IGDB restait sous le seuil
    /// de doute et ces jeux étaient skippés silencieusement.
    /// </summary>
    public static string CleanCandidateName(string name)
    {
        string cleaned = GameLibraryDiscoveryRules.CleanFolderGameName(
            (name ?? string.Empty).Trim());
        foreach (string suffix in new[] { " Launcher", " Player", "Launcher", "Player" })
        {
            if (cleaned.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) &&
                cleaned.Length > suffix.Length + 2)
            {
                cleaned = cleaned[..^suffix.Length].Trim();
                break;
            }
        }
        return cleaned;
    }
}
