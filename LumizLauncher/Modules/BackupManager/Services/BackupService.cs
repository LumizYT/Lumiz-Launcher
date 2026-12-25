using System.IO;
using System.IO.Compression;

namespace LumizLauncher.Modules.BackupManager.Services;

public sealed class BackupService
{
    private readonly string _dataRoot;

    public string DefaultBackupDirectory { get; }

    public BackupService(string? dataRoot = null, string? backupDirectory = null)
    {
        _dataRoot = dataRoot ??
            LumizLauncher.Core.Services.AppIdentity.DefaultDataDirectory;
        DefaultBackupDirectory = backupDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            LumizLauncher.Core.Services.AppIdentity.BackupDirectoryName);
    }

    // "GameTracker" : dossier historique conservé dans les sauvegardes
    // même si le module a été supprimé en v0.7.0, pour ne rien perdre.
    private static readonly string[] IncludedFolders =
    {
        "GamingHub", "ProjectManager", "Notes", "GameTracker"
    };

    public int CreateBackup(string destinationPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        var files = IncludedFolders
            .Select(folder => Path.Combine(_dataRoot, folder))
            .Where(Directory.Exists)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            .Where(path => !path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (files.Count == 0)
            return 0;

        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        using (var stream = new FileStream(destinationPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            foreach (var file in files)
            {
                var relative = Path.GetRelativePath(_dataRoot, file);
                archive.CreateEntryFromFile(file, relative, CompressionLevel.Optimal);
            }
        }

        using var verifyStream = File.OpenRead(destinationPath);
        using var verifyArchive = new ZipArchive(verifyStream, ZipArchiveMode.Read);
        if (verifyArchive.Entries.Count != files.Count)
            throw new InvalidDataException("La vérification de la sauvegarde a échoué.");

        return files.Count;
    }

    public (int RestoredFiles, string? SafetyBackupPath) RestoreBackup(string archivePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        if (!File.Exists(archivePath))
            throw new FileNotFoundException("Archive de sauvegarde introuvable.", archivePath);

        var stagingDirectory = Path.Combine(_dataRoot, ".restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingDirectory);

        try
        {
            int restoredFiles = 0;
            string stagingRoot = Path.GetFullPath(stagingDirectory) + Path.DirectorySeparatorChar;

            using (var archive = ZipFile.OpenRead(archivePath))
            {
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrWhiteSpace(entry.FullName) || entry.FullName.EndsWith('/'))
                        continue;

                    var segments = entry.FullName.Replace('\\', '/').Split('/');
                    if (segments.Length < 2 ||
                        !IncludedFolders.Contains(segments[0], StringComparer.OrdinalIgnoreCase) ||
                        segments.Any(segment => segment is "" or "." or ".." || segment.Contains(':') ||
                            segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                        throw new InvalidDataException("L'archive contient un chemin non autorisé.");

                    string relativePath = Path.Combine(segments);
                    string destination = Path.GetFullPath(Path.Combine(stagingDirectory, relativePath));
                    if (!destination.StartsWith(stagingRoot, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("L'archive tente de sortir du dossier de restauration.");

                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    entry.ExtractToFile(destination, overwrite: false);
                    restoredFiles++;
                }
            }

            if (restoredFiles == 0)
                throw new InvalidDataException(
                "Cette archive ne contient aucune donnée reconnue.");

            var existingData = IncludedFolders
                .Select(folder => Path.Combine(_dataRoot, folder))
                .Where(Directory.Exists)
                .SelectMany(directory => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                .ToList();

            string? safetyBackup = null;
            if (existingData.Count > 0)
            {
                Directory.CreateDirectory(DefaultBackupDirectory);
                safetyBackup = Path.Combine(
                    DefaultBackupDirectory,
                    $"{LumizLauncher.Core.Services.AppIdentity.BackupFilePrefix}_before_restore_{DateTime.Now:yyyyMMdd_HHmmss}.zip");
                CreateBackup(safetyBackup);
            }

            foreach (var stagedFile in Directory.EnumerateFiles(stagingDirectory, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(stagingDirectory, stagedFile);
                string destination = Path.Combine(_dataRoot, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(stagedFile, destination, overwrite: true);
            }

            return (restoredFiles, safetyBackup);
        }
        finally
        {
            if (Directory.Exists(stagingDirectory))
                Directory.Delete(stagingDirectory, recursive: true);
        }
    }

    public IReadOnlyList<FileInfo> GetBackups()
    {
        if (!Directory.Exists(DefaultBackupDirectory))
            return Array.Empty<FileInfo>();

        // Ne lister que les fichiers encore présents sur le disque :
        // une sauvegarde supprimée (Explorateur, autre app…) ne doit
        // jamais rester affichée. FileInfo est relu à chaque appel.
        return Directory.GetFiles(DefaultBackupDirectory,
                LumizLauncher.Core.Services.AppIdentity.BackupFilePrefix + "_*.zip")
            .Where(File.Exists)
            .Select(path => new FileInfo(path))
            .Where(file => { file.Refresh(); return file.Exists; })
            .OrderByDescending(file => file.CreationTime)
            .ToList();
    }
}
