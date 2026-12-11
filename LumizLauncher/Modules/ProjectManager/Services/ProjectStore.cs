using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using LumizLauncher.Modules.ProjectManager.Models;

namespace LumizLauncher.Modules.ProjectManager.Services;

public sealed class ProjectStore
{
    private readonly string _directory;
    private readonly string _filePath;
    private readonly string _backupPath;
    private readonly JsonSerializerOptions _options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public ObservableCollection<ProjectEntry> Projects { get; private set; } = new();

    public ProjectStore()
    {
        _directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Laboratoire Lumiz",
            "Lumiz Launcher",
            "ProjectManager");

        _filePath = Path.Combine(_directory, "projects.json");
        _backupPath = _filePath + ".bak";
    }

    public void Load()
    {
        Directory.CreateDirectory(_directory);

        if (!File.Exists(_filePath))
        {
            Projects = new ObservableCollection<ProjectEntry>();
            Save();
            return;
        }

        try
        {
            Projects = Read(_filePath);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
        {
            if (!File.Exists(_backupPath))
                throw new InvalidDataException(
                    "Les projets sont illisibles et aucune sauvegarde n'est disponible. Le fichier original a été conservé.",
                    ex);

            Projects = Read(_backupPath);
            Save();
        }
    }

    private ObservableCollection<ProjectEntry> Read(string path)
    {
        var projects = JsonSerializer.Deserialize<ObservableCollection<ProjectEntry>>(
            File.ReadAllText(path), _options);

        return projects ?? throw new InvalidDataException("Le fichier de projets est vide ou invalide.");
    }

    public void Save()
    {
        Directory.CreateDirectory(_directory);
        var temporaryPath = _filePath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(Projects, _options));

        if (File.Exists(_filePath))
            File.Copy(_filePath, _backupPath, overwrite: true);

        File.Move(temporaryPath, _filePath, overwrite: true);
    }
}
