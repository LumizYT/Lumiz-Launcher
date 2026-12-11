using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using LumizLauncher.Modules.GameTracker.Models;

namespace LumizLauncher.Modules.GameTracker.Services;

public sealed class GameTrackerStore
{
    private readonly string _directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Laboratoire Lumiz", "Lumiz Launcher", "GameTracker");
    private string FilePath => Path.Combine(_directory, "games.json");
    private string BackupPath => FilePath + ".bak";
    private readonly JsonSerializerOptions _options = new() { WriteIndented = true };

    public ObservableCollection<TrackedGame> Games { get; private set; } = new();

    public void Load()
    {
        Directory.CreateDirectory(_directory);
        if (!File.Exists(FilePath))
        {
            Games = new ObservableCollection<TrackedGame>();
            Save();
            return;
        }

        try
        {
            Games = Read(FilePath);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
        {
            if (!File.Exists(BackupPath))
                throw new InvalidDataException(
                    "Le suivi des jeux est illisible et aucune sauvegarde n'est disponible. Le fichier original a été conservé.", ex);

            Games = Read(BackupPath);
            Save();
        }
    }

    private ObservableCollection<TrackedGame> Read(string path) =>
        JsonSerializer.Deserialize<ObservableCollection<TrackedGame>>(File.ReadAllText(path), _options)
        ?? throw new InvalidDataException("Le fichier de suivi est vide ou invalide.");

    public void Save()
    {
        Directory.CreateDirectory(_directory);
        string temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(Games, _options));
        if (File.Exists(FilePath)) File.Copy(FilePath, BackupPath, true);
        File.Move(temporary, FilePath, true);
    }
}
