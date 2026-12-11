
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
    public string? VerificationSource { get; set; }
    public DateTime? MetadataLastUpdated { get; set; }

    // Statistiques
    public DateTime? LastPlayed { get; set; }
    public TimeSpan PlayTime { get; set; }
}
