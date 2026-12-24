using System.IO.Compression;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace InstallLauncher.Core;

/// <summary>Configuration de l'installateur (URL du manifeste, clé publique).</summary>
public sealed record InstallerConfig(Uri ManifestUrl, string? ManifestPublicKeyPem)
{
    /// <summary>
    /// URL par défaut embarquée : manifeste de la dernière release
    /// publique GitHub (dernière release, v0.9.2). Elle peut
    /// aussi être fournie
    /// sans recompiler, par ordre de priorité :
    ///   1. argument --manifest-url &lt;url&gt;
    ///   2. variable d'environnement LAUNCHER_MANIFEST_URL
    ///   3. fichier installer.config.json à côté de l'installateur
    ///      { "manifestUrl": "https://…", "manifestPublicKeyPem": "-----BEGIN PUBLIC KEY-----…" }
    ///   4. cette valeur par défaut.
    /// </summary>
    public const string DefaultManifestUrl =
        "https://github.com/LumizYT/Lumiz-Launcher/releases/latest/download/manifest.json";

    public static InstallerConfig Load(string[] args, string executableDirectory)
    {
        string? url = null;
        string? publicKey = null;

        string configPath = Path.Combine(executableDirectory, "installer.config.json");
        if (File.Exists(configPath))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(
                    File.ReadAllText(configPath, Encoding.UTF8));
                if (doc.RootElement.TryGetProperty("manifestUrl", out JsonElement u)
                    && u.ValueKind == JsonValueKind.String)
                    url = u.GetString();
                if (doc.RootElement.TryGetProperty("manifestPublicKeyPem", out JsonElement k)
                    && k.ValueKind == JsonValueKind.String)
                    publicKey = k.GetString();
            }
            catch (JsonException)
            {
                // Config illisible : on continue avec les autres sources,
                // l'URL finale est affichée dans l'interface.
            }
            catch (IOException)
            {
            }
        }

        string? env = Environment.GetEnvironmentVariable("LAUNCHER_MANIFEST_URL");
        if (!string.IsNullOrWhiteSpace(env))
            url = env;

        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--manifest-url")
                url = args[i + 1];
        }

        if (string.IsNullOrWhiteSpace(url))
            url = DefaultManifestUrl;
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? manifestUri))
            throw new InvalidDataException($"URL du manifeste illisible : {url}");
        ManifestParser.EnsureSecureUrl(manifestUri, "L'URL du manifeste");
        return new InstallerConfig(manifestUri, publicKey);
    }
}

/// <summary>
/// Choix d'installation. Le raccourci du menu Démarrer est toujours
/// créé (installation classique) ; celui du Bureau est une option.
/// </summary>
public sealed record InstallOptions(
    string DestinationDirectory,
    bool CreateDesktopShortcut,
    bool IsAdministrator = false,
    KnownFolders? Folders = null);

/// <summary>
/// Destination machine (Program Files…) sans droits administrateur :
/// l'installation doit être relancée élevée (UAC) AVANT tout
/// téléchargement, ou refusée clairement. Rien n'a été téléchargé.
/// </summary>
public sealed class ElevationRequiredException(string message)
    : InvalidOperationException(message);

/// <summary>Vrai si le processus courant est administrateur (Windows).</summary>
public static class AdminCheck
{
    public static bool IsAdministrator()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity)
                .IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}

public sealed record InstallProgress(string Step, double? Fraction);

public sealed record InstallResult(
    DistributionManifest Manifest,
    string DestinationDirectory,
    string ExecutablePath,
    string? UninstallerPath,
    IReadOnlyList<string> Warnings,
    InstallScope Scope = InstallScope.PerUser);

/// <summary>
/// Moteur d'installation classique en ligne (v0.9.2) : valide la
/// destination et sa portée (utilisateur HKCU sans admin, ou machine
/// HKLM avec élévation demandée avant tout téléchargement),
/// télécharge le manifeste, vérifie sa signature si une clé publique
/// est configurée, télécharge le payload zip dans un dossier
/// temporaire (jamais dans Téléchargements ni Documents), vérifie
/// son SHA-256, extrait dans le dossier choisi (Launcher.exe,
/// Uninstaller.exe, bibliothèques et ressources), crée le raccourci
/// menu Démarrer (toujours) et Bureau (option), écrit la trace et
/// l'entrée « Applications installées » de Windows.
///
/// L'utilisateur ne télécharge que « Install Launcher.exe » : le
/// payload, le manifeste et Uninstaller.exe sont des assets
/// techniques téléchargés et vérifiés automatiquement.
/// </summary>
public sealed class InstallerEngine
{
    private readonly HttpClient _http;

    public InstallerEngine(HttpClient? http = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("InstallLauncher/1.0");
    }

    public async Task<InstallResult> InstallAsync(
        InstallerConfig config,
        InstallOptions options,
        IProgress<InstallProgress> progress,
        CancellationToken cancellationToken)
    {
        var warnings = new List<string>();
        KnownFolders folders = options.Folders ?? DestinationPolicy.CurrentFolders();
        string destination = Path.GetFullPath(options.DestinationDirectory);
        string? destinationError = DestinationPolicy.Validate(destination, folders);
        if (destinationError is not null)
            throw new InvalidOperationException(destinationError);
        InstallScope scope = DestinationPolicy.ClassifyScope(destination, folders);
        if (scope == InstallScope.Machine && !options.IsAdministrator)
        {
            // Refus clair AVANT tout téléchargement : l'interface
            // propose la relance élevée (UAC) ; le moteur ne
            // télécharge jamais dans une zone machine sans admin.
            throw new ElevationRequiredException(
                "Ce dossier est une zone machine (Program Files) : " +
                "l'installation pour tous les utilisateurs demande une " +
                "confirmation administrateur. Rien n'a été téléchargé " +
                "ni installé.");
        }
        InstallRecord? previousRecord =
            InstallRecord.TryLoadFromDirectory(destination);

        progress.Report(new InstallProgress("Téléchargement du manifeste…", null));
        byte[] manifestBytes = await DownloadBytesAsync(config.ManifestUrl, cancellationToken)
            .ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(config.ManifestPublicKeyPem))
        {
            progress.Report(new InstallProgress("Vérification de la signature du manifeste…", null));
            var signatureUri = new Uri(config.ManifestUrl + ".sig");
            byte[] signatureBase64 = await DownloadBytesAsync(signatureUri, cancellationToken)
                .ConfigureAwait(false);
            byte[] signature;
            try
            {
                signature = Convert.FromBase64String(
                    Encoding.ASCII.GetString(signatureBase64).Trim());
            }
            catch (FormatException)
            {
                throw new InvalidDataException(
                    "Signature du manifeste illisible. Installation refusée.");
            }
            if (!Integrity.VerifyManifestSignature(
                    manifestBytes, signature, config.ManifestPublicKeyPem))
                throw new InvalidDataException(
                    "Signature du manifeste invalide. Installation refusée.");
        }
        else
        {
            warnings.Add(
                "Manifeste non signé (aucune clé publique configurée) : " +
                "confiance basée sur HTTPS et le SHA-256 du payload.");
        }

        DistributionManifest manifest = ManifestParser.Parse(manifestBytes, config.ManifestUrl);

        bool freshInstall = !Directory.Exists(destination)
            || !Directory.EnumerateFileSystemEntries(destination).Any();
        bool isUpdate = previousRecord is not null;
        if (!freshInstall && !isUpdate)
        {
            throw new InvalidOperationException(
                "Le dossier de destination existe déjà et contient des fichiers " +
                "qui ne viennent pas d'une installation précédente. " +
                "Choisis un autre dossier pour ne rien écraser.");
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(), "InstallLauncher", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        var extractedFiles = new List<string>();
        var createdShortcuts = new List<string>();
        bool registryWritten = false;
        long extractedBytes = 0;
        try
        {
            string payloadPath = Path.Combine(tempDirectory, "payload.zip");
            progress.Report(new InstallProgress(
                $"Téléchargement de {manifest.AppName} {manifest.Version}…", 0));
            await DownloadToFileAsync(
                manifest.PayloadUrl,
                payloadPath,
                manifest.SizeBytes,
                fraction => progress.Report(new InstallProgress(
                    $"Téléchargement de {manifest.AppName} {manifest.Version}…", fraction)),
                cancellationToken).ConfigureAwait(false);

            progress.Report(new InstallProgress("Vérification SHA-256 du téléchargement…", null));
            string actualHash;
            await using (FileStream stream = File.OpenRead(payloadPath))
            {
                actualHash = await Integrity.Sha256HexAsync(stream, cancellationToken)
                    .ConfigureAwait(false);
            }
            if (!Integrity.HashMatches(actualHash, manifest.Sha256))
            {
                throw new InvalidDataException(
                    "Le fichier téléchargé ne correspond pas au SHA-256 du manifeste. " +
                    "Téléchargement corrompu ou modifié : installation refusée, " +
                    "rien n'a été installé.");
            }

            // Contrôle du contenu avant toute écriture dans la destination.
            using (ZipArchive check = ZipFile.OpenRead(payloadPath))
            {
                bool hasExe = check.Entries.Any(entry =>
                    string.Equals(
                        entry.FullName.Replace('\\', '/'),
                        manifest.ExeName,
                        StringComparison.OrdinalIgnoreCase));
                if (!hasExe)
                {
                    throw new InvalidDataException(
                        $"Le payload ne contient pas {manifest.ExeName} à sa racine. " +
                        "Installation refusée, rien n'a été installé.");
                }
                foreach (ZipArchiveEntry entry in check.Entries)
                {
                    if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                        continue;
                    if (ZipSafety.SafeDestinationPath(destination, entry.FullName) is null)
                    {
                        throw new InvalidDataException(
                            $"Le payload contient un chemin interdit ({entry.FullName}). " +
                            "Installation refusée, rien n'a été installé.");
                    }
                }
                // Installation classique : le désinstallateur doit être
                // garanti AVANT extraction (dans le payload, sous son
                // nom actuel ou historique, ou téléchargeable vérifié).
                bool hasUninstaller = check.Entries.Any(entry =>
                    UninstallerNames.IsUninstallerName(
                        entry.FullName.Replace('\\', '/'))
                    || string.Equals(
                        entry.FullName.Replace('\\', '/'),
                        manifest.UninstallerFileName,
                        StringComparison.OrdinalIgnoreCase));
                bool canDownloadUninstaller =
                    manifest.UninstallerUrl is not null
                    && manifest.UninstallerSha256 is not null;
                if (!hasUninstaller && !canDownloadUninstaller)
                {
                    throw new InvalidDataException(
                        "Le payload ne contient pas " +
                        UninstallerNames.Current +
                        " : installation refusée, rien n'a été installé.");
                }
            }

            Directory.CreateDirectory(destination);
            progress.Report(new InstallProgress("Extraction des fichiers…", 0));
            using (ZipArchive archive = ZipFile.OpenRead(payloadPath))
            {
                long totalBytes = archive.Entries.Sum(e => e.Length);
                long doneBytes = 0;
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                        continue;
                    string target = ZipSafety.SafeDestinationPath(destination, entry.FullName)!;
                    // Nom historique ou déclaré du désinstallateur :
                    // toujours installé sous le nom exact actuel.
                    string entryName = entry.FullName.Replace('\\', '/');
                    if (UninstallerNames.IsUninstallerName(entryName)
                        || string.Equals(entryName, manifest.UninstallerFileName,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        target = Path.Combine(destination, UninstallerNames.Current);
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entry.ExtractToFile(target, overwrite: true);
                    string relativeName =
                        Path.GetRelativePath(destination, target).Replace('\\', '/');
                    if (!extractedFiles.Contains(
                            relativeName, StringComparer.OrdinalIgnoreCase))
                    {
                        extractedFiles.Add(relativeName);
                    }
                    extractedBytes += entry.Length;
                    doneBytes += entry.Length;
                    progress.Report(new InstallProgress(
                        "Extraction des fichiers…",
                        totalBytes > 0 ? (double)doneBytes / totalBytes : null));
                }
            }

            // Désinstallateur : normalement inclus dans le payload.
            // Sinon, téléchargement séparé vérifié par hash. Toujours
            // installé sous le nom exact « Uninstaller.exe », quel que
            // soit le nom de l'asset technique ou du manifeste.
            string uninstallerPath = Path.Combine(destination, UninstallerNames.Current);
            if (!File.Exists(uninstallerPath)
                && manifest.UninstallerUrl is not null
                && manifest.UninstallerSha256 is not null)
            {
                progress.Report(new InstallProgress("Téléchargement du désinstallateur…", null));
                string tempUninstaller = Path.Combine(tempDirectory, "uninstaller.exe");
                await DownloadToFileAsync(
                    manifest.UninstallerUrl, tempUninstaller, 0, null, cancellationToken)
                    .ConfigureAwait(false);
                string uninstallerHash;
                await using (FileStream stream = File.OpenRead(tempUninstaller))
                {
                    uninstallerHash = await Integrity.Sha256HexAsync(stream, cancellationToken)
                        .ConfigureAwait(false);
                }
                if (!Integrity.HashMatches(uninstallerHash, manifest.UninstallerSha256))
                {
                    throw new InvalidDataException(
                        "Le désinstallateur téléchargé ne correspond pas à son SHA-256. " +
                        "Installation interrompue.");
                }
                File.Copy(tempUninstaller, uninstallerPath, overwrite: true);
                if (!extractedFiles.Contains(
                        UninstallerNames.Current, StringComparer.OrdinalIgnoreCase))
                {
                    extractedFiles.Add(UninstallerNames.Current);
                }
                extractedBytes += new FileInfo(uninstallerPath).Length;
            }
            if (!File.Exists(uninstallerPath))
            {
                throw new InvalidDataException(
                    UninstallerNames.Current +
                    " est introuvable après extraction : installation " +
                    "interrompue plutôt que de laisser une application " +
                    "sans désinstallateur.");
            }

            // Compatibilité anciennes installations : retirer le
            // désinstallateur historique et les fichiers de l'ancienne
            // trace absents du nouveau payload (bibliothèques
            // obsolètes), uniquement des chemins déclarés et vérifiés
            // dans le dossier d'installation.
            foreach (string legacyName in UninstallerNames.Candidates(
                         previousRecord?.UninstallerFileName))
            {
                if (string.Equals(legacyName, UninstallerNames.Current,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                TryDeleteFile(Path.Combine(destination, legacyName));
            }
            if (previousRecord is not null)
            {
                foreach (string oldRelative in previousRecord.Files)
                {
                    if (extractedFiles.Contains(
                            oldRelative, StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    string? oldTarget = ZipSafety.SafeDestinationPath(
                        destination, oldRelative);
                    if (oldTarget is not null)
                        TryDeleteFile(oldTarget);
                }
            }

            string executablePath = Path.Combine(destination, manifest.ExeName);

            // Raccourcis classiques : menu Démarrer toujours, Bureau
            // en option ; communs si portée machine, utilisateur sinon.
            var shortcuts = new List<string>();
            foreach (ShortcutTarget target in ShortcutPlan.Build(
                         scope, folders, manifest.AppName,
                         options.CreateDesktopShortcut))
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target.Path)!);
                    ShortcutWriter.Create(target.Path, executablePath, destination,
                        manifest.AppName + " " + manifest.Version);
                    shortcuts.Add(target.Path);
                    createdShortcuts.Add(target.Path);
                }
                catch (Exception ex) when (
                    ex is IOException or UnauthorizedAccessException
                    or COMException)
                {
                    warnings.Add(
                        "Raccourci non créé (" + target.Path + ") : " +
                        ex.Message);
                }
            }

            // Mise à jour : un raccourci de l'ancienne trace non
            // recréé (option Bureau décochée, portée changée) est
            // retiré s'il pointe toujours sur notre exécutable.
            if (previousRecord is not null)
            {
                foreach (string oldShortcut in previousRecord.Shortcuts)
                {
                    if (shortcuts.Contains(
                            oldShortcut, StringComparer.OrdinalIgnoreCase)
                        || !File.Exists(oldShortcut))
                    {
                        continue;
                    }
                    try
                    {
                        string? oldTarget = ShortcutWriter.ReadTarget(oldShortcut);
                        if (oldTarget is not null
                            && string.Equals(oldTarget, executablePath,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            File.Delete(oldShortcut);
                        }
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
            }

            var record = new InstallRecord(
                manifest.AppName,
                manifest.Version,
                manifest.ExeName,
                UninstallerNames.Current,
                manifest.DataDirectoryName,
                destination,
                extractedFiles,
                shortcuts,
                DateTimeOffset.UtcNow,
                InstallScopeNames.ToRecordValue(scope));
            await File.WriteAllTextAsync(
                Path.Combine(destination, InstallRecord.FileName),
                record.ToJson(),
                Encoding.UTF8,
                cancellationToken).ConfigureAwait(false);

            // Entrée « Applications installées » : HKCU en portée
            // utilisateur, HKLM en portée machine. Une ancienne entrée
            // de l'autre ruche pointant sur ce dossier est retirée
            // (changement de portée), jamais celle d'un autre dossier.
            UninstallRegistryEntry registryEntry = UninstallRegistryEntry.Build(
                scope,
                manifest.AppName,
                manifest.Version,
                destination,
                executablePath,
                uninstallerPath,
                extractedBytes / 1024,
                DateTime.Now);
            try
            {
                WindowsRegistryIntegration.WriteUninstallEntry(registryEntry);
                registryWritten = true;
                WindowsRegistryIntegration.RemoveUninstallEntryIfMatches(
                    scope == InstallScope.Machine
                        ? InstallScope.PerUser
                        : InstallScope.Machine,
                    manifest.AppName,
                    destination);
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException
                or System.Security.SecurityException)
            {
                warnings.Add(
                    "Entrée « Applications installées » (" +
                    registryEntry.HiveName + ") non écrite : " + ex.Message +
                    " La désinstallation reste possible via " +
                    UninstallerNames.Current + " dans le dossier.");
            }

            progress.Report(new InstallProgress("Installation terminée.", 1));
            return new InstallResult(
                manifest,
                destination,
                executablePath,
                uninstallerPath,
                warnings,
                scope);
        }
        catch
        {
            // Nouvelle installation interrompue : on retire ce qui a
            // été extrait pour ne pas laisser une installation à
            // moitié faite. Mise à jour interrompue : on ne supprime
            // rien, l'ancienne trace reste la référence.
            if (freshInstall)
            {
                foreach (string shortcut in createdShortcuts)
                    TryDeleteFile(shortcut);
                if (registryWritten)
                {
                    try
                    {
                        WindowsRegistryIntegration
                            .RemoveUninstallEntryIfMatches(
                                scope, manifest.AppName,
                                destination);
                    }
                    catch
                    {
                    }
                }
                foreach (string relative in extractedFiles)
                {
                    try
                    {
                        string path = Path.Combine(
                            destination, relative.Replace('/', Path.DirectorySeparatorChar));
                        if (File.Exists(path))
                            File.Delete(path);
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
            }
            throw;
        }
        finally
        {
            try
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    internal static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private async Task<byte[]> DownloadBytesAsync(Uri url, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await _http.GetAsync(
            url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task DownloadToFileAsync(
        Uri url,
        string path,
        long expectedSize,
        Action<double?>? onFraction,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("identity"));
        using HttpResponseMessage response = await _http.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength
            ?? (expectedSize > 0 ? expectedSize : 0);

        await using Stream source = await response.Content
            .ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var target = new FileStream(
            path, FileMode.Create, FileAccess.Write, FileShare.None,
            bufferSize: 81920, useAsync: true);
        byte[] buffer = new byte[81920];
        long done = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken)
                   .ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken)
                .ConfigureAwait(false);
            done += read;
            onFraction?.Invoke(total > 0 ? Math.Min(1, (double)done / total) : null);
        }
        await target.FlushAsync(cancellationToken).ConfigureAwait(false);
        if (expectedSize > 0 && done != expectedSize)
        {
            throw new InvalidDataException(
                $"Taille téléchargée incorrecte ({done} octets, {expectedSize} attendus). " +
                "Installation refusée.");
        }
    }
}

/// <summary>
/// Écriture/retrait réels de l'entrée registre Uninstall (Windows) :
/// HKCU pour une installation utilisateur, HKLM (vue 64 bits) pour
/// une installation machine élevée. Le retrait ne touche une entrée
/// que si elle désigne bien le dossier d'installation concerné.
/// </summary>
public static class WindowsRegistryIntegration
{
    private static RegistryKey OpenHive(InstallScope scope) =>
        scope == InstallScope.Machine
            ? RegistryKey.OpenBaseKey(
                RegistryHive.LocalMachine, RegistryView.Registry64)
            : Registry.CurrentUser;

    public static void WriteUninstallEntry(UninstallRegistryEntry entry)
    {
        using RegistryKey hive = OpenHive(entry.Scope);
        using RegistryKey key = hive.CreateSubKey(entry.KeyPath, writable: true);
        foreach ((string name, object value) in entry.Values)
        {
            key.SetValue(
                name,
                value,
                value is int
                    ? RegistryValueKind.DWord
                    : RegistryValueKind.String);
        }
    }

    /// <summary>
    /// Retire l'entrée Uninstall de la ruche donnée si elle désigne
    /// ce dossier d'installation. Retourne vrai si retirée.
    /// </summary>
    public static bool RemoveUninstallEntryIfMatches(
        InstallScope scope, string appName, string installDirectory)
    {
        using RegistryKey hive = OpenHive(scope);
        string keyPath = UninstallRegistryEntry.KeyPathFor(appName);
        using (RegistryKey? key = hive.OpenSubKey(keyPath, writable: false))
        {
            if (key is null)
                return false;
            string? location = key.GetValue("InstallLocation") as string;
            string? uninstall = key.GetValue("UninstallString") as string;
            if (!UninstallRegistryEntry.ShouldRemoveExistingEntry(
                    location, uninstall, installDirectory))
            {
                return false;
            }
        }
        hive.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        return true;
    }

    /// <summary>
    /// Retire la valeur de démarrage automatique (clé Run) de la
    /// ruche donnée, seulement si elle pointe sur notre exécutable.
    /// </summary>
    public static void RemoveAutostartValueIfMatches(
        InstallScope scope, string appName, string executablePath)
    {
        try
        {
            using RegistryKey hive = OpenHive(scope);
            using RegistryKey? run = hive.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run",
                writable: true);
            if (run?.GetValue(appName) is string command
                && UninstallDataPlan.ShouldRemoveAutostartValue(
                    command, executablePath))
            {
                run.DeleteValue(appName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Registre inaccessible : la désinstallation continue.
        }
    }
}

/// <summary>
/// Création de raccourcis .lnk via l'interface COM IShellLink du
/// shell Windows (aucune dépendance, aucun script).
/// </summary>
public static class ShortcutWriter
{
    public static void Create(
        string shortcutPath, string targetPath, string workingDirectory, string description)
    {
        var link = (IShellLinkW)Activator.CreateInstance(
            Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"))!)!;
        try
        {
            link.SetPath(targetPath);
            link.SetWorkingDirectory(workingDirectory);
            link.SetDescription(description);
            link.SetIconLocation(targetPath, 0);
            var file = (IPersistFile)link;
            file.Save(shortcutPath, true);
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }
    }

    /// <summary>Cible d'un raccourci existant, ou null si illisible.</summary>
    public static string? ReadTarget(string shortcutPath)
    {
        var link = (IShellLinkW)Activator.CreateInstance(
            Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"))!)!;
        try
        {
            var file = (IPersistFile)link;
            file.Load(shortcutPath, 0);
            var buffer = new StringBuilder(1024);
            link.GetPath(buffer, buffer.Capacity, IntPtr.Zero, 0);
            string target = buffer.ToString();
            return target.Length > 0 ? target : null;
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private sealed class ShellLink
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [CoClass(typeof(ShellLink))]
    private interface IShellLinkW
    {
        void GetPath(
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile,
            int cchMaxPath,
            IntPtr pfd,
            int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription(
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory(
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments(
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation(
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath,
            int cchIconPath,
            out int piIcon);
        void SetIconLocation(
            [MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        void IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, int dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
}
