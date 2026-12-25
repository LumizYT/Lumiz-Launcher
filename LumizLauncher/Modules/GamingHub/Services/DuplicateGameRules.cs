using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>
/// Doublons d'un même jeu sous plusieurs accès (v0.9.9, retour réel
/// de Liam : Minecraft compté deux fois, version Microsoft Store et
/// Minecraft Launcher). Un seul jeu doit rester en bibliothèque,
/// avec le lancement le plus fiable et la jaquette disponible.
///
/// Famille reconnue : Minecraft sous ses accès Windows —
/// « Minecraft » (Store/Bedrock, shell:AppsFolder), « Minecraft
/// Launcher » (exe réel qui lance Java et Bedrock), « Minecraft for
/// Windows ». « Minecraft Dungeons », « Minecraft Legends »,
/// « Minecraft Story Mode »… sont d'autres jeux : jamais fusionnés.
/// La règle est volontairement limitée à cette famille établie :
/// fusionner sur le seul titre identique risquerait de confondre
/// des homonymes (remakes, éditions distinctes d'autres jeux).
/// </summary>
public static class DuplicateGameRules
{
    private static readonly HashSet<string> MinecraftAccessNames =
        new(StringComparer.Ordinal)
        {
            "minecraft",
            "minecraft launcher",
            "minecraft for windows",
            "minecraft windows 10 edition",
            "minecraft bedrock",
            "minecraft bedrock edition"
        };

    /// <summary>
    /// Clé de famille doublon, ou null si le jeu n'appartient à
    /// aucune famille dédupliquée. Deux entrées de même clé = un
    /// seul jeu en bibliothèque.
    /// </summary>
    public static string? DuplicateFamilyKey(GameEntry game)
    {
        string normalized = GameRecognitionService.NormalizeName(game.Name);
        string cleaned = GameRecognitionService.NormalizeName(
            ExtendedDiscoveryRules.CleanCandidateName(game.Name));
        if (MinecraftAccessNames.Contains(normalized) ||
            MinecraftAccessNames.Contains(cleaned))
            return "minecraft";
        // Package Store Bedrock même si le nom affiché varie.
        string path = (game.ExecutablePath + " " + game.InstallPath + " " +
                       (game.PlatformGameId ?? string.Empty))
            .ToLowerInvariant();
        if (path.Contains("minecraftuwp"))
            return "minecraft";
        return null;
    }

    public static bool AreDuplicates(GameEntry first, GameEntry second)
    {
        string? key = DuplicateFamilyKey(first);
        return key is not null && key == DuplicateFamilyKey(second);
    }

    /// <summary>
    /// Score de préférence de l'entrée à garder : exe réel du
    /// Minecraft Launcher d'abord (lancement fiable des deux
    /// éditions), puis exe réel quelconque, puis accès Store
    /// (shell:AppsFolder) en dernier. Jaquette locale et ajout
    /// manuel départagent ensuite.
    /// </summary>
    public static int LaunchPreferenceScore(GameEntry game)
    {
        string path = (game.ExecutablePath ?? string.Empty)
            .Replace('/', '\\').ToLowerInvariant();
        int score = 0;
        if (path.Contains("minecraft launcher") ||
            path.EndsWith("\\minecraftlauncher.exe"))
            score += 100;
        else if (path.EndsWith(".exe"))
            score += 50;
        if (path.StartsWith("shell:appsfolder"))
            score -= 40;
        if (game.IsManuallyAdded)
            score += 10;
        if (!string.IsNullOrWhiteSpace(game.CoverImagePath))
            score += 5;
        if (game.PlayTime > TimeSpan.Zero || game.LastPlayed is not null)
            score += 3;
        return score;
    }

    /// <summary>L'entrée à garder entre deux doublons (lancement correct).</summary>
    public static GameEntry Preferred(GameEntry first, GameEntry second) =>
        LaunchPreferenceScore(second) > LaunchPreferenceScore(first)
            ? second : first;

    /// <summary>
    /// Fusionne le doublon écarté dans l'entrée gardée : jaquette
    /// (locale d'abord, sinon URL), épinglage, ajout manuel et métadonnées manquantes
    /// repris. Le nom gardé devient le titre propre « Minecraft »
    /// et le chemin de lancement reste celui de l'entrée préférée.
    /// </summary>
    public static void MergeInto(GameEntry kept, GameEntry duplicate)
    {
        if (string.IsNullOrWhiteSpace(kept.CoverImagePath) &&
            !string.IsNullOrWhiteSpace(duplicate.CoverImagePath))
            kept.CoverImagePath = duplicate.CoverImagePath;
        if (string.IsNullOrWhiteSpace(kept.CoverImageUrl) &&
            !string.IsNullOrWhiteSpace(duplicate.CoverImageUrl))
            kept.CoverImageUrl = duplicate.CoverImageUrl;
        if (duplicate.PlayTime > kept.PlayTime)
            kept.PlayTime = duplicate.PlayTime;
        if (duplicate.LastPlayed is { } played &&
            (kept.LastPlayed is null || played > kept.LastPlayed))
            kept.LastPlayed = played;
        kept.IsManuallyAdded = kept.IsManuallyAdded || duplicate.IsManuallyAdded;
        kept.IsPinned = kept.IsPinned || duplicate.IsPinned;
        kept.Description ??= duplicate.Description;
        kept.Developer ??= duplicate.Developer;
        kept.Publisher ??= duplicate.Publisher;
        kept.ReleaseYear ??= duplicate.ReleaseYear;
        kept.CommunityRating ??= duplicate.CommunityRating;
        if (kept.Genres.Count == 0 && duplicate.Genres.Count > 0)
            kept.Genres = new List<string>(duplicate.Genres);
        if (DuplicateFamilyKey(kept) == "minecraft")
            kept.Name = "Minecraft";
    }
}
