
namespace LumizLauncher.Modules.GamingHub.Models;

public class GameLibraryData
{
    // Jeux présents dans la bibliothèque (source de vérité : la base SQLite)
    public List<GameEntry> Games { get; set; } = new();

    // Applications explicitement ignorées
    public List<string> IgnoredApplications { get; set; } = new();

    // Applications mises en attente (« À vérifier » du Gaming Hub)
    public List<string> DeferredApplications { get; set; } = new();

    // Applications refusées par l'utilisateur (réponse « non », v0.5.0) :
    // jamais reproposées, ni au scan ni en arrière-plan.
    public List<string> RejectedApplications { get; set; } = new();

    // Toutes les décisions durables (confirmed/rejected/ignored/deferred)
    // avec date et nom affiché, telles que stockées en base.
    public List<GameDecisionRecord> Decisions { get; set; } = new();

    // Version du format de sauvegarde
    public int Version { get; set; } = 1;

    // Date de dernière sauvegarde
    public DateTime LastSaved { get; set; } = DateTime.Now;
}
