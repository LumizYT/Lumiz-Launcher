
namespace LumizLauncher.Modules.GamingHub.Models;

public class GameLibraryData
{
    // Jeux présents dans la bibliothèque
    public List<GameEntry> Games { get; set; } = new();

    // Applications explicitement ignorées
    public List<string> IgnoredApplications { get; set; } = new();

    // Applications mises en attente
    public List<string> DeferredApplications { get; set; } = new();

    // Version du format de sauvegarde
    public int Version { get; set; } = 1;

    // Date de dernière sauvegarde
    public DateTime LastSaved { get; set; } = DateTime.Now;
}
