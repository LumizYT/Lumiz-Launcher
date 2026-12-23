using System.IO;
using Microsoft.Win32;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>
/// Découverte de TOUTES les applications installées (v0.8.2) : clé
/// registre Uninstall en lecture seule, HKLM et HKCU, vues 64 bits et
/// 32 bits explicites (RegistryView), pour qu'aucun jeu installé ne
/// manque au scan, qu'il soit installé pour tous les utilisateurs ou
/// pour Liam seul, en 64 ou 32 bits. L'exécutable réel de chaque
/// entrée est résolu par <see cref="ApplicationDiscoveryRules"/> :
/// une entrée sans DisplayIcon exploitable n'est plus perdue.
/// Aucune écriture registre, aucune intégration « Programmes et
/// fonctionnalités » (décision de Liam, app non validée).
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
            var entries = new List<RegistryApplicationEntry>();
            foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReadUninstallKey(hive, view, entries, cancellationToken);
            }

            return ApplicationDiscoveryRules.BuildApplications(
                entries,
                File.Exists,
                folder =>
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
                });
        }, cancellationToken);
    }

    private static void ReadUninstallKey(
        RegistryHive hive,
        RegistryView view,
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
            return; // vue indisponible : les autres vues restent inspectées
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
}
