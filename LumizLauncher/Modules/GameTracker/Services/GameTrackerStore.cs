using System.Collections.ObjectModel;
using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GameTracker.Models;

namespace LumizLauncher.Modules.GameTracker.Services;

/// <summary>Suivi des jeux, stocké dans la base SQLite unique (lumiz.db).</summary>
public sealed class GameTrackerStore
{
    private readonly LumizDatabase _database;

    public ObservableCollection<TrackedGame> Games { get; private set; } = new();

    public GameTrackerStore() : this(LumizDatabase.Shared) { }

    public GameTrackerStore(LumizDatabase database) => _database = database;

    public void Load() =>
        Games = new ObservableCollection<TrackedGame>(_database.LoadTracker());

    public void Save() => _database.SaveTracker(Games);
}
