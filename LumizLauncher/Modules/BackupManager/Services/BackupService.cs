using System.IO;
using System.IO.Compression;

namespace LumizLauncher.Modules.BackupManager.Services;

public sealed class BackupService
{
    private readonly string _dataRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Laboratoire Lumiz", "Lumiz Launcher");

    public string DefaultBackupDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "Lumiz Backups");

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

    public IReadOnlyList<FileInfo> GetBackups()
    {
        if (!Directory.Exists(DefaultBackupDirectory))
            return Array.Empty<FileInfo>();

        return Directory.GetFiles(DefaultBackupDirectory, "LumizBackup_*.zip")
            .Select(path => new FileInfo(path))
            .OrderByDescending(file => file.CreationTime)
            .ToList();
    }
}
