using System.IO;
using Microsoft.Win32;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>
/// Découverte de toutes les applications et jeux installés, lecture
/// seule. v0.8.2 : registre Uninstall HKLM + HKCU, vues 64/32 bits.
/// v0.8.3 (Petit Planet absent, installé par HoYoPlay/Epic sans entrée
/// registre exploitable) : en plus, bibliothèques Steam
/// (libraryfolders.vdf + appmanifest), manifests Epic (*.item),
/// registre GOG, dossiers de jeux connus (HoYoPlay\games, XboxGames,
/// Epic Games, GOG Games, Games, Jeux sur les disques fixes) et
/// raccourcis menu Démarrer/Bureau résolus. Déduplication par exe
/// réel, la source boutique gagne. Aucune écriture, aucune
/// intégration « Programmes et fonctionnalités » (décision de Liam).
/// Une source illisible n'empêche jamais les autres.
/// </summary>
public class ApplicationDiscoveryService : IGameDiscovery
{
    Task<IReadOnlyList<GameEntry>> IGameDiscovery.DiscoverAsync(
        CancellationToken cancellationToken) =>
        DiscoverApplicationsAsync(cancellationToken);

    private const string UninstallRegistryPath =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public Task<IReadOnlyList<GameEntry>> DiscoverApplicationsAsync(
        CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<GameEntry>>(() =>
        {
            var applications = new List<GameEntry>();
            applications.AddRange(DiscoverRegistry(cancellationToken));
            applications.AddRange(DiscoverSteam(cancellationToken));
            applications.AddRange(DiscoverEpic(cancellationToken));
            applications.AddRange(DiscoverGog(cancellationToken));
            applications.AddRange(DiscoverKnownGameFolders(cancellationToken));
            applications.AddRange(DiscoverStorePackages(cancellationToken));
            applications.AddRange(DiscoverPortableFolders(cancellationToken));
            applications.AddRange(DiscoverShortcuts(cancellationToken));
            return GameLibraryDiscoveryRules.MergeSources(applications);
        }, cancellationToken);
    }

    // ---------- Registre Uninstall (v0.8.2) ----------

    private static List<GameEntry> DiscoverRegistry(CancellationToken cancellationToken)
    {
        var entries = new List<RegistryApplicationEntry>();
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadUninstallKey(hive, view, entries, cancellationToken);
        }
        return ApplicationDiscoveryRules.BuildApplications(
            entries, File.Exists, ListTopExecutables);
    }

    private static void ReadUninstallKey(
        RegistryHive hive, RegistryView view,
        List<RegistryApplicationEntry> entries,
        CancellationToken cancellationToken)
    {
        RegistryKey baseKey;
        try
        {
            baseKey = RegistryKey.OpenBaseKey(hive, view);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or System.Security.SecurityException)
        {
            return;
        }

        using (baseKey)
        using (var uninstallKey = baseKey.OpenSubKey(UninstallRegistryPath))
        {
            if (uninstallKey is null)
                return;
            foreach (var subKeyName in uninstallKey.GetSubKeyNames())
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var applicationKey = uninstallKey.OpenSubKey(subKeyName);
                if (applicationKey is null)
                    continue;
                entries.Add(new RegistryApplicationEntry(
                    DisplayName: applicationKey.GetValue("DisplayName") as string,
                    DisplayIcon: applicationKey.GetValue("DisplayIcon") as string,
                    InstallLocation: applicationKey.GetValue("InstallLocation") as string,
                    Publisher: applicationKey.GetValue("Publisher") as string,
                    DisplayVersion: applicationKey.GetValue("DisplayVersion") as string,
                    UninstallString: applicationKey.GetValue("UninstallString") as string,
                    SystemComponent: applicationKey.GetValue("SystemComponent") is int sc && sc == 1,
                    ReleaseType: applicationKey.GetValue("ReleaseType") as string,
                    ParentKeyName: applicationKey.GetValue("ParentKeyName") as string));
            }
        }
    }

    // ---------- Steam ----------

    private static List<GameEntry> DiscoverSteam(CancellationToken cancellationToken)
    {
        var games = new List<GameEntry>();
        var steamRoots = new List<string>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string steamPath &&
                !string.IsNullOrWhiteSpace(steamPath))
                steamRoots.Add(steamPath.Replace('/', '\\'));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or System.Security.SecurityException) { }
        steamRoots.Add(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
        steamRoots.Add(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam"));

        var libraries = new List<string>();
        foreach (string root in steamRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            libraries.Add(root);
            foreach (string vdf in new[]
            {
                Path.Combine(root, "steamapps", "libraryfolders.vdf"),
                Path.Combine(root, "config", "libraryfolders.vdf")
            })
            {
                try
                {
                    if (File.Exists(vdf))
                        libraries.AddRange(GameLibraryDiscoveryRules
                            .ParseSteamLibraryFolders(File.ReadAllText(vdf)));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }

        foreach (string library in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string steamapps = Path.Combine(library, "steamapps");
            IEnumerable<string> manifests;
            try
            {
                if (!Directory.Exists(steamapps)) continue;
                manifests = Directory.EnumerateFiles(steamapps, "appmanifest_*.acf")
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (string manifest in manifests)
            {
                try
                {
                    var game = GameLibraryDiscoveryRules.BuildSteamGame(
                        library, File.ReadAllText(manifest), ListGameExecutables);
                    if (game is not null) games.Add(game);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        return games;
    }

    // ---------- Epic Games ----------

    private static List<GameEntry> DiscoverEpic(CancellationToken cancellationToken)
    {
        var games = new List<GameEntry>();
        string manifests = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "EpicGamesLauncher", "Data", "Manifests");
        try
        {
            if (!Directory.Exists(manifests))
                return games;
            foreach (string item in Directory.EnumerateFiles(manifests, "*.item"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var game = GameLibraryDiscoveryRules.BuildEpicGame(
                        File.ReadAllText(item), File.Exists, ListGameExecutables);
                    if (game is not null) games.Add(game);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return games;
    }

    // ---------- GOG (registre lecture seule) ----------

    private static List<GameEntry> DiscoverGog(CancellationToken cancellationToken)
    {
        var games = new List<GameEntry>();
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var gogKey = baseKey.OpenSubKey(@"SOFTWARE\GOG.com\Games");
                if (gogKey is null) continue;
                foreach (string subName in gogKey.GetSubKeyNames())
                {
                    using var gameKey = gogKey.OpenSubKey(subName);
                    if (gameKey is null) continue;
                    string? name = gameKey.GetValue("gameName") as string;
                    string? path = gameKey.GetValue("path") as string;
                    string? exe = gameKey.GetValue("exe") as string;
                    if (string.IsNullOrWhiteSpace(name) ||
                        string.IsNullOrWhiteSpace(path))
                        continue;
                    string exePath = !string.IsNullOrWhiteSpace(exe) &&
                                     File.Exists(Path.Combine(path, exe))
                        ? Path.Combine(path, exe)
                        : GameLibraryDiscoveryRules.ResolveGameExecutable(
                            name, path, ListGameExecutables);
                    if (exePath.Length == 0) continue;
                    games.Add(new GameEntry
                    {
                        Name = name.Trim(),
                        ExecutablePath = exePath,
                        InstallPath = path,
                        ExecutableName = Path.GetFileName(exePath),
                        IsInstalled = true,
                        Platform = "GOG",
                        PlatformGameId = subName,
                        DiscoverySource = "GOG"
                    });
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or System.Security.SecurityException) { }
        }
        return games;
    }

    // ---------- Dossiers de jeux connus ----------

    private static List<GameEntry> DiscoverKnownGameFolders(
        CancellationToken cancellationToken)
    {
        var games = new List<GameEntry>();
        var roots = new List<(string Folder, string Source)>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                continue;
            string root = drive.RootDirectory.FullName;
            roots.Add((Path.Combine(root, "HoYoPlay", "games"), "HoYoPlay"));
            roots.Add((Path.Combine(root, "Program Files", "HoYoPlay", "games"), "HoYoPlay"));
            roots.Add((Path.Combine(root, "XboxGames"), "Xbox"));
            roots.Add((Path.Combine(root, "Epic Games"), "Epic Games"));
            roots.Add((Path.Combine(root, "GOG Games"), "GOG"));
            roots.Add((Path.Combine(root, "Games"), "Dossier jeux"));
            roots.Add((Path.Combine(root, "Jeux"), "Dossier jeux"));
            // Bibliothèques des autres lanceurs (v0.8.4).
            roots.Add((Path.Combine(root, "Riot Games"), "Riot"));
            roots.Add((Path.Combine(root, "Program Files", "Riot Games"), "Riot"));
            roots.Add((Path.Combine(root, "EA Games"), "EA"));
            roots.Add((Path.Combine(root, "Program Files", "EA Games"), "EA"));
            roots.Add((Path.Combine(root, "Origin Games"), "EA"));
            roots.Add((Path.Combine(root, "Program Files (x86)", "Ubisoft",
                "Ubisoft Game Launcher", "games"), "Ubisoft"));
            roots.Add((Path.Combine(root, "Amazon Games", "Library"), "Amazon Games"));
            roots.Add((Path.Combine(root, "Program Files", "Epic Games"), "Epic Games"));
            roots.Add((Path.Combine(root, "Program Files", "GOG Galaxy", "Games"), "GOG"));
        }

        // itch.io : %AppData%\itch\apps\<jeu>
        roots.Add((Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "itch", "apps"), "itch.io"));

        foreach (var (folder, source) in roots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!Directory.Exists(folder)) continue;
                var subFolders = Directory.EnumerateDirectories(folder).ToList();
                games.AddRange(GameLibraryDiscoveryRules.BuildFolderGames(
                    folder, source, subFolders, ListGameExecutables));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return games;
    }

    // ---------- Microsoft Store / UWP (v0.8.4) ----------

    /// <summary>
    /// Packages Store de l'utilisateur via le registre AppModel
    /// (lecture seule) : Minecraft Bedrock et Roblox Store n'ont pas
    /// d'entrée Uninstall exploitable et vivent dans WindowsApps.
    /// Lancement par shell:AppsFolder, aucun exe inventé.
    /// </summary>
    private static List<GameEntry> DiscoverStorePackages(
        CancellationToken cancellationToken)
    {
        var packages = new List<StorePackageEntry>();
        const string repositoryPath =
            @"Software\Classes\Local Settings\Software\Microsoft\Windows" +
            @"\CurrentVersion\AppModel\Repository\Packages";
        try
        {
            using var repository = Registry.CurrentUser.OpenSubKey(repositoryPath);
            if (repository is null)
                return new List<GameEntry>();
            foreach (string fullName in repository.GetSubKeyNames())
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var packageKey = repository.OpenSubKey(fullName);
                if (packageKey is null) continue;
                string? displayName = packageKey.GetValue("DisplayName") as string;
                // DisplayName peut être une ressource ms-resource: :
                // repli sur le nom de package nettoyé.
                if (string.IsNullOrWhiteSpace(displayName) ||
                    displayName.StartsWith("ms-resource:",
                        StringComparison.OrdinalIgnoreCase))
                {
                    string family = ExtendedDiscoveryRules
                        .PackageFamilyNameFromFullName(fullName);
                    displayName = family.Split('_')[0].Split('.').LastOrDefault();
                }
                packages.Add(new StorePackageEntry(
                    DisplayName: displayName,
                    PackageFamilyName: ExtendedDiscoveryRules
                        .PackageFamilyNameFromFullName(fullName),
                    InstallLocation: packageKey.GetValue("PackageRootFolder") as string,
                    Publisher: packageKey.GetValue("PublisherDisplayName") as string,
                    IsFramework: packageKey.GetValue("IsFramework") is int fw && fw == 1,
                    IsResourcePackage: packageKey.GetValue("IsResourcePackage") is int rp && rp == 1));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or System.Security.SecurityException) { }
        return ExtendedDiscoveryRules.BuildStoreGames(packages);
    }

    // ---------- Dossiers portables / hors store (v0.8.4) ----------

    /// <summary>
    /// Jeux hors vrais stores : sous-dossiers de Program Files,
    /// Program Files (x86), %LocalAppData%, %LocalAppData%\Programs
    /// et %AppData% avec exe réel + structure de jeu, plus les
    /// installations à versions (Roblox\Versions\version-xxx).
    /// Lecture seule, un niveau seulement : aucun scan récursif du
    /// disque, IGDB tranche ensuite sur chaque candidat.
    /// </summary>
    private static List<GameEntry> DiscoverPortableFolders(
        CancellationToken cancellationToken)
    {
        var games = new List<GameEntry>();
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs"),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
        };
        foreach (string root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                continue;
            List<string> folders;
            try
            {
                folders = Directory.EnumerateDirectories(root).Take(400).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (string folder in folders)
            {
                try
                {
                    // Installation à versions : Versions\version-xxx\*.exe
                    string versions = Path.Combine(folder, "Versions");
                    if (Directory.Exists(versions))
                    {
                        var versionExes = Directory
                            .EnumerateDirectories(versions)
                            .SelectMany(ListTopExecutables)
                            .ToList();
                        var versioned = ExtendedDiscoveryRules
                            .BuildVersionedInstallGame(folder, versionExes);
                        if (versioned is not null)
                        {
                            games.Add(versioned);
                            continue;
                        }
                    }
                    var subNames = Directory.EnumerateDirectories(folder)
                        .Select(Path.GetFileName)
                        .Where(n => n is not null)
                        .Cast<string>()
                        .ToList();
                    var portable = ExtendedDiscoveryRules.BuildPortableFolderGame(
                        folder, ListGameExecutables(folder), subNames);
                    if (portable is not null)
                        games.Add(portable);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        return games;
    }

    // ---------- Raccourcis menu Démarrer / Bureau ----------

    private static List<GameEntry> DiscoverShortcuts(CancellationToken cancellationToken)
    {
        var shortcuts = new List<ShortcutEntry>();
        var folders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
        };
        foreach (string folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                continue;
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(
                        folder, "*.*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ||
                                f.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
                    .Take(2000)
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (string file in files)
            {
                string name = Path.GetFileNameWithoutExtension(file);
                try
                {
                    if (file.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
                    {
                        var parsed = GameLibraryDiscoveryRules.ParseUrlShortcut(
                            name, File.ReadAllText(file));
                        if (parsed is not null) shortcuts.Add(parsed);
                    }
                    else if (ResolveShortcutTarget(file) is { } target)
                    {
                        shortcuts.Add(new ShortcutEntry(name, target));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        return GameLibraryDiscoveryRules.BuildShortcutGames(shortcuts, File.Exists);
    }

    /// <summary>Cible d'un .lnk via WScript.Shell (COM, lecture seule).</summary>
    private static string? ResolveShortcutTarget(string shortcutPath)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return null;
            object? shell = Activator.CreateInstance(shellType);
            if (shell is null) return null;
            object? shortcut = shellType.InvokeMember(
                "CreateShortcut",
                System.Reflection.BindingFlags.InvokeMethod,
                null, shell, new object[] { shortcutPath });
            if (shortcut is null) return null;
            return shortcut.GetType().InvokeMember(
                "TargetPath",
                System.Reflection.BindingFlags.GetProperty,
                null, shortcut, null) as string;
        }
        catch (Exception)
        {
            return null; // raccourci illisible : ignoré, jamais bloquant
        }
    }

    // ---------- Énumération d'exécutables ----------

    private static IEnumerable<string> ListTopExecutables(string folder)
    {
        try
        {
            return Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, "*.exe", SearchOption.TopDirectoryOnly)
                    .ToList()
                : Enumerable.Empty<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Enumerable.Empty<string>();
        }
    }

    /// <summary>Exe du dossier de jeu et de ses sous-dossiers directs (Binaries\Win64…).</summary>
    private static IEnumerable<string> ListGameExecutables(string folder)
    {
        var executables = new List<string>(ListTopExecutables(folder));
        try
        {
            if (!Directory.Exists(folder))
                return executables;
            foreach (string sub in Directory.EnumerateDirectories(folder))
                executables.AddRange(ListTopExecutables(sub));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return executables;
    }
}
