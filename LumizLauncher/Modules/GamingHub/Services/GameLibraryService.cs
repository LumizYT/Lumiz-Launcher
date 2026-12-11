
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

public class GameLibraryService
{
    private readonly string _directoryPath;
    private readonly string _filePath;
    private readonly string _backupPath;

    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public GameLibraryData Data { get; private set; } = new();

    public string FilePath => _filePath;

    public GameLibraryService()
    {
        _directoryPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Laboratoire Lumiz",
            "Lumiz Launcher",
            "GamingHub");

        _filePath = Path.Combine(_directoryPath, "library.json");
        _backupPath = _filePath + ".bak";
    }

    public void Load()
    {
        Directory.CreateDirectory(_directoryPath);

        if (!File.Exists(_filePath))
        {
            Data = new GameLibraryData();
            Save();
            return;
        }

        try
        {
            Data = ReadLibrary(_filePath);
        }
        catch (Exception ex) when (
            ex is JsonException or IOException or InvalidDataException)
        {
            if (File.Exists(_backupPath))
            {
                Data = ReadLibrary(_backupPath);
                Save();
                return;
            }

            throw new InvalidDataException(
                "La bibliothèque est invalide et aucune sauvegarde de secours n'est disponible. Le fichier original a été conservé.",
                ex);
        }
    }

    private GameLibraryData ReadLibrary(string path)
    {
        string json = File.ReadAllText(path);

        return JsonSerializer.Deserialize<GameLibraryData>(
            json, _jsonOptions)
            ?? throw new InvalidDataException("Bibliothèque vide ou invalide.");
    }

    public void Save()
    {
        Directory.CreateDirectory(_directoryPath);

        Data.LastSaved = DateTime.Now;

        string temporaryPath = _filePath + ".tmp";

        string json = JsonSerializer.Serialize(Data, _jsonOptions);

        File.WriteAllText(temporaryPath, json);

        if (File.Exists(_filePath))
        {
            File.Copy(_filePath, _backupPath, overwrite: true);
        }

        File.Move(temporaryPath, _filePath, overwrite: true);
    }

    public bool AddGame(GameEntry game)
    {
        ArgumentNullException.ThrowIfNull(game);

        bool exists = Data.Games.Any(existing =>
            existing.Id == game.Id ||
            SamePath(existing.ExecutablePath, game.ExecutablePath));

        if (exists)
            return false;

        Data.Games.Add(game);

        RemoveApplicationDecision(game.ExecutablePath);

        Save();
        return true;
    }

    public bool RemoveGame(string gameId)
    {
        var game = Data.Games.FirstOrDefault(g => g.Id == gameId);

        if (game == null)
            return false;

        Data.Games.Remove(game);
        Save();

        return true;
    }

    public void UpdateGame(GameEntry updatedGame)
    {
        ArgumentNullException.ThrowIfNull(updatedGame);

        int index = Data.Games.FindIndex(g => g.Id == updatedGame.Id);

        if (index < 0)
            throw new InvalidOperationException("Jeu introuvable.");

        Data.Games[index] = updatedGame;
        Save();
    }

    public void IgnoreApplication(string executablePath)
    {
        ValidatePath(executablePath);

        AddUniquePath(Data.IgnoredApplications, executablePath);

        Data.DeferredApplications.RemoveAll(path =>
            SamePath(path, executablePath));

        Save();
    }

    public void DeferApplication(string executablePath)
    {
        ValidatePath(executablePath);

        if (IsIgnored(executablePath))
            return;

        AddUniquePath(Data.DeferredApplications, executablePath);
        Save();
    }

    public bool IsIgnored(string executablePath) =>
        Data.IgnoredApplications.Any(path => SamePath(path, executablePath));

    public bool IsDeferred(string executablePath) =>
        Data.DeferredApplications.Any(path => SamePath(path, executablePath));

    public void RemoveApplicationDecision(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            return;

        Data.IgnoredApplications.RemoveAll(path =>
            SamePath(path, executablePath));

        Data.DeferredApplications.RemoveAll(path =>
            SamePath(path, executablePath));
    }

    private static bool SamePath(string first, string second)
    {
        if (string.IsNullOrWhiteSpace(first) ||
            string.IsNullOrWhiteSpace(second))
            return false;

        return string.Equals(
            first.Trim().TrimEnd('\\'),
            second.Trim().TrimEnd('\\'),
            StringComparison.OrdinalIgnoreCase);
    }

    private static void ValidatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Le chemin ne peut pas être vide.", nameof(path));
    }

    private static void AddUniquePath(List<string> paths, string path)
    {
        if (!paths.Any(existing => SamePath(existing, path)))
            paths.Add(path);
    }
}
