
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

    // Registre caché des titres vus (v1.1) : jamais affiché, il sert
    // uniquement à reconnaître une deuxième copie du même jeu.
    public List<SeenGameRecord> SeenGames { get; set; } = new();

    // Version du format de sauvegarde
    public int Version { get; set; } = 1;

    // Date de dernière sauvegarde
    public DateTime LastSaved { get; set; } = DateTime.Now;
}

/// <summary>
/// Registre caché des titres vus pendant l'indexation (v1.1, idée
/// de Liam) : chaque jeu/titre rencontré est noté dans son coin,
/// sans changer l'indexation. La deuxième copie du même titre est
/// reconnue et enlevée/fusionnée, même si elle arrive par une autre
/// source avec un autre exe. Homonymes et éditions distinctes sont
/// distingués par année, éditeur/développeur, id IGDB/boutique et
/// mots d'édition : ils ont chacun leur ligne au même titre.
/// </summary>
public sealed class SeenGameRecord
{
    public string CanonicalTitle { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
    public string? KeptExecutablePath { get; set; }
    /// <summary>present = plaquette gardée, duplicate = copie écartée,
    /// removed = retiré par l'utilisateur (ne jamais ré-ajouter).</summary>
    public string State { get; set; } = "present";
    public string? InstallPath { get; set; }
    public string? Publisher { get; set; }
    public string? Developer { get; set; }
    public string? InstalledPublisher { get; set; }
    public int? ReleaseYear { get; set; }
    public string? Platform { get; set; }
    public string? PlatformGameId { get; set; }
    public string? IgdbGameId { get; set; }
    public string? CoverImageUrl { get; set; }
    public string? CoverImagePath { get; set; }
    public bool IsManuallyAdded { get; set; }
    public bool IsPinned { get; set; }
    public string? DiscoverySource { get; set; }

    /// <summary>Entrée comparable pour DuplicateGameRules.</summary>
    public GameEntry ToGameEntry() => new()
    {
        Name = DisplayName ?? CanonicalTitle,
        ExecutablePath = ExecutablePath,
        InstallPath = InstallPath ?? string.Empty,
        Publisher = Publisher,
        Developer = Developer,
        InstalledPublisher = InstalledPublisher,
        ReleaseYear = ReleaseYear,
        Platform = Platform,
        PlatformGameId = PlatformGameId,
        IgdbGameId = IgdbGameId,
        CoverImageUrl = CoverImageUrl,
        CoverImagePath = CoverImagePath,
        IsManuallyAdded = IsManuallyAdded,
        IsPinned = IsPinned,
        DiscoverySource = DiscoverySource,
        VerificationSource = IgdbGameId is null ? null : "IGDB"
    };
}
