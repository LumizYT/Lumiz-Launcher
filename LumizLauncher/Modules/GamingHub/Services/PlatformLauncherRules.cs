using System.IO;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>
/// Lanceurs et plateformes de jeux (v0.8.2, bug réel du 23/12 : Steam
/// ajouté comme un jeu IGDB). Un lanceur n'est jamais un jeu, même si
/// IGDB connaît un jeu du même nom : il est exclu avant toute requête
/// IGDB, et retiré de la bibliothèque s'il y était entré.
///
/// C'est la seule liste d'exclusion par nom : les outils ordinaires
/// (7-Zip, Android Studio, 3uTools…) ne sont jamais exclus par liste,
/// uniquement parce qu'IGDB ne trouve aucun jeu correspondant (skip
/// silencieux). Une liste d'outils risquerait de masquer un vrai jeu.
/// </summary>
public static class PlatformLauncherRules
{
    private static readonly HashSet<string> LauncherNames = new(StringComparer.Ordinal)
    {
        "steam",
        "epic games launcher",
        "epic games",
        "gog galaxy",
        "ea app",
        "origin",
        "ubisoft connect",
        "uplay",
        "battle net",
        "battlenet",
        "riot client",
        "rockstar games launcher",
        "amazon games",
        "xbox",
        "microsoft store",
        "itch",
        "itch io"
    };

    private static readonly HashSet<string> LauncherExecutables = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam.exe",
        "epicgameslauncher.exe",
        "galaxyclient.exe",
        "eadesktop.exe",
        "origin.exe",
        "upc.exe",
        "uplay.exe",
        "battle.net.exe",
        "riotclientservices.exe",
        "riotclientux.exe",
        "launcher.exe", // Rockstar Games Launcher (dossier Rockstar vérifié ci-dessous)
        "amazon games.exe",
        "itch.exe"
    };

    /// <summary>Vrai si l'application est un lanceur/plateforme, pas un jeu.</summary>
    public static bool IsPlatformLauncher(string? name, string? executablePath)
    {
        string normalized = GameRecognitionService.NormalizeName(name ?? string.Empty);
        if (LauncherNames.Contains(normalized))
            return true;

        string exe = string.IsNullOrWhiteSpace(executablePath)
            ? string.Empty
            : executablePath.Trim().Trim('"').Split('\\', '/').LastOrDefault()
              ?? string.Empty;
        if (exe.Length == 0 || !LauncherExecutables.Contains(exe))
            return false;

        // « launcher.exe » est trop générique : il ne désigne le lanceur
        // Rockstar que dans un dossier Rockstar Games.
        if (exe.Equals("launcher.exe", StringComparison.OrdinalIgnoreCase))
            return (executablePath ?? string.Empty)
                .Contains("rockstar", StringComparison.OrdinalIgnoreCase);

        return true;
    }

    public static bool IsPlatformLauncher(GameEntry application) =>
        IsPlatformLauncher(application.Name, application.ExecutablePath);
}
