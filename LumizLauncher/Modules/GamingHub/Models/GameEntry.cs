
namespace LumizLauncher.Modules.GamingHub.Models;

public class GameEntry
{
    // Identification
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = string.Empty;

    // Installation locale
    public string ExecutablePath { get; set; } = string.Empty;
    public string InstallPath { get; set; } = string.Empty;
    public string? ExecutableName { get; set; }
    public bool IsInstalled { get; set; } = true;

    // Informations de l'application installée
    public string? InstalledPublisher { get; set; }
    public string? InstalledDisplayVersion { get; set; }

    // Informations du jeu
    public string? Description { get; set; }
    public string? Developer { get; set; }
    public string? Publisher { get; set; }
    public List<string> Genres { get; set; } = new();
    public DateTime? ReleaseDate { get; set; }
    public int? ReleaseYear { get; set; }
    public double? CommunityRating { get; set; }
    public int? CommunityRatingCount { get; set; }
    public int? MaxPlayers { get; set; }
    public string? ReleaseType { get; set; }
    public string? ESRB { get; set; }
    public string? VideoUrl { get; set; }
    public string? WebsiteUrl { get; set; }

    // Images
    public string? CoverImagePath { get; set; }
    public string? CoverImageUrl { get; set; }

    // Identification de la source
    public string? Platform { get; set; }
    public string? PlatformGameId { get; set; }

    /// <summary>
    /// Identifiant IGDB, séparé de l'identifiant boutique (v1.1) :
    /// avant, les deux partageaient PlatformGameId, donc une entrée
    /// Steam (appid) et la même entrée registre (id IGDB) semblaient
    /// deux jeux différents. Persisté en base (schéma v7).
    /// </summary>
    public string? IgdbGameId { get; set; }
    public string? VerificationSource { get; set; }
    public DateTime? MetadataLastUpdated { get; set; }

    /// <summary>
    /// Source de découverte (v0.8.3) : Registre, Steam, Epic Games, GOG,
    /// HoYoPlay, Dossier jeux, Raccourci… Signal de reconnaissance : un
    /// jeu trouvé dans une bibliothèque de boutique est un signal
    /// convergent, un nom identique seul ne suffit plus. Non persisté.
    /// </summary>
    public string? DiscoverySource { get; set; }

    /// <summary>Plateformes IGDB du jeu correspondant (non persisté).</summary>
    public List<string> IgdbPlatforms { get; set; } = new();

    /// <summary>Catégorie IGDB (0 = jeu principal, non persisté).</summary>
    public int? IgdbCategory { get; set; }

    /// <summary>
    /// Jaquette affichée : fichier local téléchargé d'abord, sinon URL
    /// IGDB directe. Avant la v0.8.3, seule la jaquette locale était
    /// liée à l'écran : Genshin Impact (URL IGDB présente, aucun fichier
    /// local) affichait une carte noire.
    /// </summary>
    public string? DisplayCoverSource =>
        !string.IsNullOrWhiteSpace(CoverImagePath) ? CoverImagePath : CoverImageUrl;

    public bool HasCover => !string.IsNullOrWhiteSpace(DisplayCoverSource);

    /// <summary>Initiale du placeholder jaquette (jamais de carte noire vide).</summary>
    public string CoverInitial =>
        string.IsNullOrWhiteSpace(Name) ? "?" : Name.Trim()[..1].ToUpperInvariant();

    /// <summary>
    /// Ajouté manuellement par Liam (v0.8.4, bouton Paramètres) :
    /// jamais retiré par un scan, un nettoyage ou une réindexation.
    /// Seul « Retirer » dans le Gaming Hub peut l'enlever. Persisté.
    /// </summary>
    public bool IsManuallyAdded { get; set; }

    /// <summary>
    /// Épinglé en haut de la bibliothèque (v1.0, demande de Liam).
    /// Persisté en base ; le tri place toujours les épinglés d'abord.
    /// </summary>
    public bool IsPinned { get; set; }

    /// <summary>Libellé du bouton d'épinglage de la plaquette.</summary>
    public string PinButtonText => IsPinned ? "📌 Épinglé" : "📌 Épingler";

    // Champs historiques conservés en base pour ne casser aucune donnée
    // existante. Depuis la v1.0 modifiée, le temps de jeu n'est plus
    // affiché ni suivi ; ces valeurs ne sont plus alimentées.
    public DateTime? LastPlayed { get; set; }
    public TimeSpan PlayTime { get; set; }
}
