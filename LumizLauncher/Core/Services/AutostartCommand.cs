namespace LumizLauncher.Core.Services;

/// <summary>
/// Logique pure du démarrage avec Windows (testable hors Windows) :
/// clé Run de l'utilisateur courant, lancement réduit dans le tray
/// grâce à l'argument --background déjà géré par App.
/// Aucun droit administrateur requis (HKCU uniquement).
/// </summary>
public static class AutostartCommand
{
    /// <summary>Clé de registre, relative à HKEY_CURRENT_USER.</summary>
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Nom de la valeur dans la clé Run.</summary>
    public const string ValueName =
#if PUBLIC_LAUNCHER
        "Launcher";
#else
        "Lumiz Launcher";
#endif

    /// <summary>Argument qui démarre l'app réduite dans la zone de notification.</summary>
    public const string BackgroundArgument = "--background";

    /// <summary>Commande complète à écrire dans la clé Run, chemin toujours entre guillemets.</summary>
    public static string BuildRunCommand(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            throw new ArgumentException("Le chemin de l'exécutable ne peut pas être vide.",
                nameof(executablePath));
        return $"\"{executablePath.Trim().Trim('\"')}\" {BackgroundArgument}";
    }

    public static bool IsBackgroundLaunch(IEnumerable<string> args) =>
        args.Any(arg => string.Equals(arg, BackgroundArgument, StringComparison.OrdinalIgnoreCase));
}
