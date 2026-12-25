using System.Collections.ObjectModel;
using LumizLauncher.Core.Data;
using LumizLauncher.Modules.ProjectManager.Models;

namespace LumizLauncher.Modules.ProjectManager.Services;

/// <summary>Projets, stockés dans la base SQLite unique (lumiz.db).</summary>
public sealed class ProjectStore
{
    private readonly LumizDatabase _database;

    public ObservableCollection<ProjectEntry> Projects { get; private set; } = new();

    public ProjectStore() : this(LumizDatabase.Shared) { }

    public ProjectStore(LumizDatabase database) => _database = database;

    public void Load() =>
        Projects = new ObservableCollection<ProjectEntry>(_database.LoadProjects());

    public void Save() => _database.SaveProjects(Projects);
}
