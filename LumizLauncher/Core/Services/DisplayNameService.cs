using System.IO;
using System.Text;

namespace LumizLauncher.Core.Services;

/// <summary>
/// Nom d'affichage personnalisable (saveur publique uniquement,
/// v0.9.0). Commande documentée, depuis un terminal, app fermée ou
/// ouverte (l'effet est visible au prochain démarrage) :
///
///   Launcher.exe --set-display-name "Mon Nom"
///   Launcher.exe --reset-display-name
///   Launcher.exe --get-display-name
///
/// Le nom est persisté dans display-name.txt, dans le dossier de
/// données de la saveur publique (%LocalAppData%\Launcher). Il sert
/// au titre de fenêtre, à la marque latérale et au placeholder
/// « Rechercher dans [Nom] ». La saveur Liam n'est pas concernée :
/// son identité reste Laboratoire Lumiz / Lumiz Launcher et la
/// commande y est refusée (code CLI exclu à la compilation).
/// Logique pure, sans WPF, testable hors Windows.
/// </summary>
public static class DisplayNameService
{
    public const string SetArgument = "--set-display-name";
    public const string ResetArgument = "--reset-display-name";
    public const string GetArgument = "--get-display-name";
    public const string FileName = "display-name.txt";
    public const int MaxLength = 40;

    public static string FilePath(string dataDirectory) =>
        Path.Combine(dataDirectory, FileName);

    /// <summary>
    /// Valide et normalise un nom proposé : espaces de bord retirés,
    /// espaces internes réduits, 1 à 40 caractères, aucun caractère
    /// de contrôle ni caractère de chemin/balisage. Retourne le nom
    /// propre, ou null si invalide (avec la raison en français).
    /// </summary>
    public static string? TryNormalize(string? candidate, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            error = "Le nom ne peut pas être vide.";
            return null;
        }
        string normalized = string.Join(" ",
            candidate.Split((char[]?)null,
                StringSplitOptions.RemoveEmptyEntries));
        if (normalized.Length > MaxLength)
        {
            error = $"Le nom est trop long ({MaxLength} caractères maximum).";
            return null;
        }
        foreach (char c in normalized)
        {
            if (char.IsControl(c) || c is '<' or '>' or '"' or '/' or '\\'
                or '|' or '?' or '*' or ':')
            {
                error = "Le nom contient un caractère interdit " +
                    "(< > \" / \\ | ? * : ou caractère de contrôle).";
                return null;
            }
        }
        if (!normalized.Any(char.IsLetterOrDigit))
        {
            error = "Le nom doit contenir au moins une lettre ou un chiffre.";
            return null;
        }
        return normalized;
    }

    /// <summary>Nom effectif : personnalisé valide, sinon défaut de la saveur.</summary>
    public static string Load(string dataDirectory)
    {
        try
        {
            string path = FilePath(dataDirectory);
            if (File.Exists(path))
            {
                string? name = TryNormalize(
                    File.ReadAllText(path, Encoding.UTF8), out _);
                if (name is not null) return name;
            }
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException)
        {
            // Nom illisible : défaut propre, jamais de crash au démarrage.
        }
        return AppIdentity.DefaultDisplayName;
    }

    /// <summary>Écrit le nom (atomique : temporaire puis remplacement).</summary>
    public static string Save(string dataDirectory, string candidate)
    {
        string? name = TryNormalize(candidate, out string? error);
        if (name is null)
            throw new ArgumentException(error, nameof(candidate));
        Directory.CreateDirectory(dataDirectory);
        string path = FilePath(dataDirectory);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, name + "\n", Encoding.UTF8);
        File.Move(temp, path, overwrite: true);
        return name;
    }

    /// <summary>Retour au nom par défaut de la saveur.</summary>
    public static void Reset(string dataDirectory)
    {
        string path = FilePath(dataDirectory);
        if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>Placeholder de recherche globale pour un nom donné.</summary>
    public static string SearchPlaceholderFor(string displayName) =>
#if PUBLIC_LAUNCHER
        $"Rechercher dans {displayName}";
#else
        // Saveur Liam inchangée (placeholder historique).
        "Explorer le Laboratoire...";
#endif

    public enum CliAction { None, Set, Reset, Get, Invalid }

    public sealed record CliCommand(CliAction Action, string? Name, string? Error);

    /// <summary>Analyse des arguments de la commande nom d'affichage.</summary>
    public static CliCommand Parse(IEnumerable<string> args)
    {
        string[] list = args.ToArray();
        for (int i = 0; i < list.Length; i++)
        {
            if (string.Equals(list[i], SetArgument,
                    StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= list.Length)
                    return new CliCommand(CliAction.Invalid, null,
                        $"Usage : Launcher.exe {SetArgument} \"Mon Nom\"");
                string? name = TryNormalize(list[i + 1], out string? error);
                return name is null
                    ? new CliCommand(CliAction.Invalid, null, error)
                    : new CliCommand(CliAction.Set, name, null);
            }
            if (string.Equals(list[i], ResetArgument,
                    StringComparison.OrdinalIgnoreCase))
                return new CliCommand(CliAction.Reset, null, null);
            if (string.Equals(list[i], GetArgument,
                    StringComparison.OrdinalIgnoreCase))
                return new CliCommand(CliAction.Get, null, null);
        }
        return new CliCommand(CliAction.None, null, null);
    }
}
