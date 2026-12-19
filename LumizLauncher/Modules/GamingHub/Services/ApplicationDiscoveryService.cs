
using System.IO;
using Microsoft.Win32;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

public class ApplicationDiscoveryService : IGameDiscovery
{
    Task<IReadOnlyList<GameEntry>> IGameDiscovery.DiscoverAsync(
        CancellationToken cancellationToken) =>
        DiscoverApplicationsAsync(cancellationToken);

    private static readonly string[] UninstallRegistryPaths =
    {
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
    };

    public Task<IReadOnlyList<GameEntry>> DiscoverApplicationsAsync(
        CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<GameEntry>>(() =>
        {
            var applications = new List<GameEntry>();

            var seenPaths = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            foreach (var registryPath in UninstallRegistryPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();

                DiscoverFromRegistry(
                    Registry.LocalMachine,
                    registryPath,
                    applications,
                    seenPaths,
                    cancellationToken);

                DiscoverFromRegistry(
                    Registry.CurrentUser,
                    registryPath,
                    applications,
                    seenPaths,
                    cancellationToken);
            }

            return applications;
        }, cancellationToken);
    }

    private static void DiscoverFromRegistry(
        RegistryKey root,
        string registryPath,
        List<GameEntry> applications,
        HashSet<string> seenPaths,
        CancellationToken cancellationToken)
    {
        using var uninstallKey = root.OpenSubKey(registryPath);

        if (uninstallKey is null)
            return;

        foreach (var subKeyName in uninstallKey.GetSubKeyNames())
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var applicationKey =
                uninstallKey.OpenSubKey(subKeyName);

            if (applicationKey is null)
                continue;

            var name =
                applicationKey.GetValue("DisplayName") as string;

            var executablePath =
                applicationKey.GetValue("DisplayIcon") as string;

            var installPath =
                applicationKey.GetValue("InstallLocation") as string;

            var publisher =
                applicationKey.GetValue("Publisher") as string;

            var displayVersion =
                applicationKey.GetValue("DisplayVersion") as string;

            if (string.IsNullOrWhiteSpace(name))
                continue;

            executablePath = NormalizeExecutablePath(
                executablePath ?? string.Empty);

            installPath ??= string.Empty;

            var identity = !string.IsNullOrWhiteSpace(executablePath)
                ? executablePath
                : $"{name}|{installPath}";

            if (!seenPaths.Add(identity))
                continue;

            applications.Add(new GameEntry
            {
                Name = name.Trim(),

                ExecutablePath = executablePath,

                InstallPath = installPath,

                ExecutableName = string.IsNullOrWhiteSpace(executablePath)
                    ? null
                    : Path.GetFileName(executablePath),

                InstalledPublisher = publisher?.Trim(),

                InstalledDisplayVersion = displayVersion?.Trim(),

                IsInstalled = true
            });
        }
    }

    private static string NormalizeExecutablePath(string path)
    {
        path = path.Trim().Trim('"');

        var commaIndex = path.IndexOf(',');

        if (commaIndex >= 0)
            path = path[..commaIndex].Trim().Trim('"');

        return path;
    }
}
