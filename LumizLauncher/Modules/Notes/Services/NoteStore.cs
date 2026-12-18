using System.Collections.ObjectModel;
using LumizLauncher.Core.Data;
using LumizLauncher.Modules.Notes.Models;

namespace LumizLauncher.Modules.Notes.Services;

/// <summary>Notes, stockées dans la base SQLite unique (lumiz.db).</summary>
public sealed class NoteStore
{
    private readonly LumizDatabase _database;

    public ObservableCollection<NoteEntry> Notes { get; private set; } = new();

    public NoteStore() : this(LumizDatabase.Shared) { }

    public NoteStore(LumizDatabase database) => _database = database;

    public void Load() =>
        Notes = new ObservableCollection<NoteEntry>(_database.LoadNotes());

    public void Save() => _database.SaveNotes(Notes);
}
