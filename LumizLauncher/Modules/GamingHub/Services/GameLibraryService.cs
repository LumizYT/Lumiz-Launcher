using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>Bibliothèque de jeux, stockée dans la base SQLite unique (lumiz.db).</summary>
public class GameLibraryService
{
    private readonly LumizDatabase _database;

    public GameLibraryData Data { get; private set; } = new();

    public string FilePath => _database.DatabasePath;

    public GameLibraryService() : this(LumizDatabase.Shared) { }

    public GameLibraryService(LumizDatabase database) => _database = database;

    public void Load() => Data = _database.LoadLibrary();

    public void Save()
    {
        Data.LastSaved = DateTime.Now;
        _database.SaveLibrary(Data);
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
