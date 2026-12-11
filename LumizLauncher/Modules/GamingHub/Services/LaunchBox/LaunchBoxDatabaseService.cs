
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Xml;

namespace LumizLauncher.Modules.GamingHub.Services.LaunchBox;

public class LaunchBoxDatabaseService
{
    private const string DatabaseUrl =
        "https://gamesdb.launchbox-app.com/Metadata.zip";

    private static readonly string[] RequiredFiles =
    {
        "Metadata.xml",
        "Mame.xml",
        "Files.xml",
        "Platforms.xml"
    };

    private static readonly HttpClient HttpClient = new()
    {
        Timeout = TimeSpan.FromMinutes(15)
    };

    private readonly string _rootDirectory;
    private readonly string _currentDirectory;
    private readonly string _stagingDirectory;
    private readonly string _previousDirectory;
    private readonly string _archivePath;
    private readonly string _partialArchivePath;
    private readonly string _newArchivePath;

    public LaunchBoxDatabaseService()
    {
        var localDataDirectory = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData),
            "Laboratoire Lumiz",
            "Lumiz Launcher");

        _rootDirectory = Path.Combine(
            localDataDirectory, "LaunchBox");

        _currentDirectory = Path.Combine(
            _rootDirectory, "Current");

        _stagingDirectory = Path.Combine(
            _rootDirectory, "Staging");

        _previousDirectory = Path.Combine(
            _rootDirectory, "Previous");

        _archivePath = Path.Combine(
            _rootDirectory, "Metadata.download.zip");

        _partialArchivePath = Path.Combine(
            _rootDirectory, "Metadata.partial.zip");

        _newArchivePath = Path.Combine(
            _rootDirectory, "Metadata.new.zip");
    }

    public string MetadataPath =>
        Path.Combine(_currentDirectory, "Metadata.xml");

public Task<bool> TestLocalArchiveAsync(
    string archivePath,
    CancellationToken cancellationToken = default)
{
    return Task.Run(() =>
    {
        if (!File.Exists(archivePath))
            throw new FileNotFoundException(
                "Archive introuvable.", archivePath);

        try
        {
            ExtractAndValidateArchive(
                archivePath,
                cancellationToken);

            return true;
        }
        catch
        {
            SafeCleanupDirectory(_stagingDirectory);
            throw;
        }
    }, cancellationToken);
}
    public async Task<bool> UpdateDatabaseIfNeededAsync(
        CancellationToken cancellationToken = default)
    {
        
Directory.CreateDirectory(_rootDirectory);

RecoverPreviousDatabase();

// Import initial de l'archive locale si aucune base n'existe.
var localArchivePath = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
    "Metadata.zip");

if (!Directory.Exists(_currentDirectory) &&
    File.Exists(localArchivePath))
{
    try
    {
        ExtractAndValidateArchive(
            localArchivePath,
            cancellationToken);

        SaveUpdateDate(_stagingDirectory);
        ReplaceDatabase();
        CleanupAfterSuccess();

        return true;
    }
    catch (OperationCanceledException)
        when (cancellationToken.IsCancellationRequested)
    {
        SafeCleanupDirectory(_stagingDirectory);
        throw;
    }
    catch
    {
        SafeCleanupDirectory(_stagingDirectory);
        // Si l'import local échoue, on tentera le téléchargement.
    }
}

if (IsDatabaseUpToDate())
    return true;


        try
        {
            await DownloadArchiveAsync(cancellationToken);

            ExtractAndValidateArchive(
                _newArchivePath,
                cancellationToken);

            SaveUpdateDate(_stagingDirectory);

            ReplaceDatabase();

            CleanupAfterSuccess();

            return true;
        }
        catch (OperationCanceledException)
        {
            SafeCleanup(_newArchivePath);
            SafeCleanupDirectory(_stagingDirectory);
            throw;
        }
        catch
        {
            SafeCleanup(_partialArchivePath);
            SafeCleanupDirectory(_stagingDirectory);
            return false;
        }
    }

    private void RecoverPreviousDatabase()
    {
        if (!Directory.Exists(_currentDirectory) &&
            Directory.Exists(_previousDirectory))
        {
            Directory.Move(
                _previousDirectory,
                _currentDirectory);
        }
        else if (Directory.Exists(_currentDirectory) &&
                 Directory.Exists(_previousDirectory))
        {
            SafeCleanupDirectory(_previousDirectory);
        }
    }

    private bool IsDatabaseUpToDate()
    {
        var updateInfoPath = Path.Combine(
            _currentDirectory,
            "update-info.txt");

        if (!File.Exists(updateInfoPath))
            return false;

        foreach (var file in RequiredFiles)
        {
            if (!File.Exists(
                Path.Combine(_currentDirectory, file)))
                return false;
        }

        if (!DateTime.TryParse(
            File.ReadAllText(updateInfoPath),
            out var lastUpdate))
            return false;

        return lastUpdate.Date == DateTime.Today;
    }

    private async Task DownloadArchiveAsync(
        CancellationToken cancellationToken)
    {
        SafeCleanup(_partialArchivePath);

        using var response = await HttpClient.GetAsync(
            DatabaseUrl,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        await using var source =
            await response.Content.ReadAsStreamAsync(
                cancellationToken);

        await using var destination = new FileStream(
            _partialArchivePath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            81920,
            useAsync: true);

        await source.CopyToAsync(
            destination,
            cancellationToken);

        await destination.FlushAsync(cancellationToken);

        File.Move(
            _partialArchivePath,
            _newArchivePath,
            overwrite: true);
    }

    private void ExtractAndValidateArchive(
        string archivePath,
        CancellationToken cancellationToken)
    {
        SafeCleanupDirectory(_stagingDirectory);

        Directory.CreateDirectory(_stagingDirectory);

        using var archive = ZipFile.OpenRead(archivePath);

        foreach (var requiredFile in RequiredFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var entry = archive.GetEntry(requiredFile);

            if (entry is null || entry.Length <= 0)
            {
                throw new InvalidDataException(
                    $"Fichier manquant ou vide : {requiredFile}");
            }

            var destinationPath = Path.Combine(
                _stagingDirectory,
                requiredFile);

            using (var input = entry.Open())
using (var output = new FileStream(
    destinationPath,
    FileMode.CreateNew,
    FileAccess.Write,
    FileShare.None))
{
    input.CopyTo(output);
}

// Le fichier est maintenant fermé : on peut le lire.
if (new FileInfo(destinationPath).Length != entry.Length)
{
    throw new InvalidDataException(
        $"Extraction incomplète : {requiredFile}");
}

ValidateXml(destinationPath);
        }
    }

    private static void ValidateXml(string path)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreWhitespace = true
        };

        using var reader = XmlReader.Create(path, settings);

        while (reader.Read())
        {
            // Lecture en flux : aucun chargement complet en mémoire.
        }
    }

    private static void SaveUpdateDate(string directory)
    {
        var updateInfoPath = Path.Combine(
            directory,
            "update-info.txt");

        File.WriteAllText(
            updateInfoPath,
            DateTime.Today.ToString("O"));
    }

    private void ReplaceDatabase()
    {
        if (Directory.Exists(_previousDirectory))
            Directory.Delete(_previousDirectory, true);

        if (Directory.Exists(_currentDirectory))
        {
            Directory.Move(
                _currentDirectory,
                _previousDirectory);
        }

        try
        {
            Directory.Move(
                _stagingDirectory,
                _currentDirectory);
        }
        catch
        {
            if (!Directory.Exists(_currentDirectory) &&
                Directory.Exists(_previousDirectory))
            {
                Directory.Move(
                    _previousDirectory,
                    _currentDirectory);
            }

            throw;
        }
    }

    private void CleanupAfterSuccess()
    {
        SafeCleanupDirectory(_previousDirectory);
        SafeCleanup(_archivePath);
        SafeCleanup(_newArchivePath);
        SafeCleanup(_partialArchivePath);
    }

    private static void SafeCleanup(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Un nettoyage impossible ne doit pas casser la base.
        }
    }

    private static void SafeCleanupDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, true);
        }
        catch
        {
            // Un nettoyage impossible ne doit pas casser la base.
        }
    }
}
