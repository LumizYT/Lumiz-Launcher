using System.IO;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>
/// Signaux « pas un jeu » établis (v0.8.3, retour réel du 23/12 :
/// Photos, application Windows, et Windhawk, outil de barre des tâches,
/// ajoutés comme jeux IGDB parce que le nom identique seul suffisait
/// quand l'éditeur installé était inconnu).
///
/// Ces signaux sont des faits d'installation, pas une liste d'outils
/// ordinaires : chemin système Windows (WindowsApps, SystemApps,
/// System32), application Microsoft intégrée au nom générique, ou
/// exécutable d'outil établi par le retour réel (windhawk.exe).
/// Un signal établi = skip silencieux, jamais d'ajout automatique,
/// jamais de question. Les outils ordinaires (7-Zip, Android Studio…)
/// restent tranchés par IGDB seul, comme en v0.8.2.
/// </summary>
public static class NonGameSignalRules
{
    /// <summary>Noms génériques des applications Microsoft intégrées à Windows.</summary>
    private static readonly HashSet<string> MicrosoftInboxNames = new(StringComparer.Ordinal)
    {
        "photos", "microsoft photos", "paint", "microsoft paint", "notepad",
        "bloc notes", "calculator", "calculatrice", "calendar", "calendrier",
        "mail", "courrier", "maps", "cartes", "weather", "meteo", "news",
        "actualites", "microsoft store", "store", "edge", "microsoft edge",
        "media player", "lecteur multimedia", "movies tv", "films et tv",
        "camera", "appareil photo", "clock", "horloge", "alarms clock",
        "snipping tool", "outil capture d ecran", "voice recorder",
        "enregistreur vocal", "get help", "obtenir de l aide", "tips",
        "microsoft tips"
    };

    /// <summary>
    /// Exécutables d'outils établis par un retour réel : windhawk.exe est
    /// l'outil de personnalisation de la barre des tâches, pas le jeu
    /// Windhawk (2010, Armor Games) que le nom seul avait fait ajouter.
    /// </summary>
    private static readonly HashSet<string> EstablishedToolExecutables =
        new(StringComparer.OrdinalIgnoreCase) { "windhawk.exe", "robloxstudiobeta.exe" };

    /// <summary>Vrai si les signaux d'installation établissent « pas un jeu ».</summary>
    public static bool IsEstablishedNonGame(
        string? name, string? executablePath, string? installPath,
        string? installedPublisher)
    {
        string path = ((installPath ?? string.Empty) + " " +
                       (executablePath ?? string.Empty))
            .Replace('/', '\\').ToLowerInvariant();
        // Applications système Windows : jamais des jeux installés par
        // Liam. Exception v0.8.4 : un jeu Microsoft Store vit aussi
        // dans WindowsApps (Minecraft Bedrock) — le chemin seul ne le
        // condamne plus si le nom n'est pas celui d'une application
        // Microsoft intégrée ; IGDB + source Store trancheront.
        string normalizedEarly = GameRecognitionService.NormalizeName(name ?? string.Empty);
        if (path.Contains("\\systemapps\\") ||
            path.Contains("\\windows\\system32\\") ||
            path.Contains("\\windows\\syswow64\\"))
            return true;
        if (path.Contains("\\windowsapps\\") &&
            MicrosoftInboxNames.Contains(normalizedEarly))
            return true;

        string exe = string.IsNullOrWhiteSpace(executablePath)
            ? string.Empty
            : executablePath.Trim().Trim('"')
                .Split('\\', '/').LastOrDefault() ?? string.Empty;
        if (EstablishedToolExecutables.Contains(exe))
            return true;

        // Roblox Studio est un outil de création, pas le jeu Roblox :
        // jamais ajouté automatiquement (ajout manuel toujours possible).
        if (normalizedEarly is "roblox studio")
            return true;

        // Application Microsoft intégrée au nom générique (Photos…) :
        // le nom identique d'un jeu IGDB homonyme ne doit rien déclencher.
        string normalized = normalizedEarly;
        string publisher = GameRecognitionService.NormalizeName(installedPublisher ?? string.Empty);
        if (MicrosoftInboxNames.Contains(normalized) &&
            (publisher.Contains("microsoft") || path.Contains("\\microsoft")))
            return true;

        return false;
    }

    public static bool IsEstablishedNonGame(GameEntry application) =>
        IsEstablishedNonGame(
            application.Name, application.ExecutablePath,
            application.InstallPath, application.InstalledPublisher);

    /// <summary>
    /// Sources de découverte qui sont des bibliothèques de jeux : y être
    /// installé est un signal convergent fort (Steam, Epic, GOG, Xbox,
    /// HoYoPlay, dossier de jeux connu), contrairement au registre seul.
    /// </summary>
    public static bool IsTrustedGameSource(string? discoverySource) =>
        discoverySource is "Steam" or "Epic Games" or "GOG" or "Xbox" or
            "HoYoPlay" or "Dossier jeux" or "Microsoft Store" or "Riot" or
            "EA" or "Ubisoft" or "Battle.net" or "Rockstar" or
            "Amazon Games" or "itch.io" or "Dossier portable";

    /// <summary>
    /// Bibliothèque de boutique établie (v0.8.4) : y être installé
    /// suffit, même si IGDB ne connaît pas le jeu (jeu retiré,
    /// régional, hors catalogue). Microsoft Store exclu : il contient
    /// surtout des applications, IGDB doit y trancher. Les dossiers
    /// jeux/portables exclus aussi : structure seule insuffisante.
    /// </summary>
    public static bool IsEstablishedStoreSource(string? discoverySource) =>
        discoverySource is "Steam" or "Epic Games" or "GOG" or "Xbox" or
            "HoYoPlay" or "Riot" or "EA" or "Ubisoft" or "Battle.net" or
            "Rockstar" or "Amazon Games" or "itch.io";

    /// <summary>
    /// Dossier d'installation typique d'un jeu (bibliothèque boutique ou
    /// dossier jeux), signal convergent pour la reconnaissance.
    /// </summary>
    public static bool HasGameFolderSignal(GameEntry application)
    {
        string path = ((application.InstallPath ?? string.Empty) + " " +
                       (application.ExecutablePath ?? string.Empty))
            .Replace('/', '\\').ToLowerInvariant();
        return path.Contains("\\steamapps\\") ||
               path.Contains("\\epic games\\") ||
               path.Contains("\\gog games\\") ||
               path.Contains("\\gog galaxy\\games\\") ||
               path.Contains("\\xboxgames\\") ||
               path.Contains("\\hoyoplay\\") ||
               path.Contains("\\games\\") ||
               path.Contains("\\jeux\\") ||
               path.Contains("\\riot games\\") ||
               path.Contains("\\ea games\\") ||
               path.Contains("\\origin games\\") ||
               path.Contains("\\ubisoft game launcher\\games\\") ||
               path.Contains("\\amazon games\\") ||
               path.Contains("\\itch\\apps\\") ||
               path.Contains("\\windowsapps\\") ||
               path.Contains("\\roblox\\versions\\") ||
               path.Contains("\\minecraft");
    }
}
