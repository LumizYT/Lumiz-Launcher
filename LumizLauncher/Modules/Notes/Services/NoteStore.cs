using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using LumizLauncher.Modules.Notes.Models;

namespace LumizLauncher.Modules.Notes.Services;

public sealed class NoteStore
{
    private readonly string _directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Laboratoire Lumiz", "Lumiz Launcher", "Notes");
    private string FilePath => Path.Combine(_directory, "notes.json");
    private string BackupPath => FilePath + ".bak";

    private readonly JsonSerializerOptions _options = new() { WriteIndented = true };

    public ObservableCollection<NoteEntry> Notes { get; private set; } = new();

    public void Load()
    {
        Directory.CreateDirectory(_directory);
        if (!File.Exists(FilePath))
        {
            Notes = new ObservableCollection<NoteEntry>();
            Save();
            return;
        }

        try
        {
            Notes = Read(FilePath);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
        {
            if (!File.Exists(BackupPath))
                throw new InvalidDataException(
                    "Les notes sont illisibles et aucune sauvegarde n'est disponible. Le fichier original a été conservé.", ex);

            Notes = Read(BackupPath);
            Save();
        }
    }

    private ObservableCollection<NoteEntry> Read(string path) =>
        JsonSerializer.Deserialize<ObservableCollection<NoteEntry>>(File.ReadAllText(path), _options)
        ?? throw new InvalidDataException("Le fichier de notes est vide ou invalide.");

    public void Save()
    {
        Directory.CreateDirectory(_directory);
        string temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(Notes, _options));
        if (File.Exists(FilePath))
            File.Copy(FilePath, BackupPath, true);
        File.Move(temporary, FilePath, true);
    }
}
