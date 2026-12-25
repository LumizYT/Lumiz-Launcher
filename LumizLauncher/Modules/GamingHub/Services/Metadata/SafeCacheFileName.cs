using System.Security.Cryptography;
using System.Text;

namespace LumizLauncher.Modules.GamingHub.Services.Metadata;

/// <summary>
/// Nom de fichier cache sûr dérivé d'un titre de jeu (v0.8.5, retour
/// réel du 23/12 23 h 36 : popup « La syntaxe du nom de fichier… est
/// incorrecte » sur Covers\what-the-golf?.jpg.tmp). Cause : le nom
/// cache venait de NormalizeKey (minuscules seulement), le « ? » de
/// « what the golf? » passait tel quel dans le chemin, interdit sous
/// Windows. Assainissement partagé par toutes les jaquettes (IGDB et
/// SteamGridDB, seuls noms dérivés d'un titre dans l'app ; les
/// sauvegardes sont datées, aucun export ne porte un nom de jeu) :
/// caractères interdits Windows &lt; &gt; : " / \ | ? * et contrôles
/// remplacés, points/espaces de fin retirés, noms réservés
/// CON/PRN/AUX/NUL/COM1-9/LPT1-9 neutralisés, longueur bornée.
/// Quand l'assainissement modifie le titre (ponctuation retirée,
/// réservé, tronqué), un suffixe hash du titre d'origine distingue
/// les collisions (« Golf? » et « Golf! » ne partagent pas un
/// fichier) ; un titre propre garde son nom historique
/// (« genshin-impact.jpg »), aucun re-téléchargement forcé.
/// </summary>
internal static class SafeCacheFileName
{
    private const int MaxBaseLength = 80;
    private static readonly HashSet<string> Reserved = new(
        StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5",
        "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5",
        "LPT6", "LPT7", "LPT8", "LPT9",
    };
    private static readonly HashSet<string> ImageExtensions = new(
        StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp",
    };

    /// <summary>Nom de fichier sûr (base assainie + extension image validée).</summary>
    public static string ForTitle(string? title, string? extension)
    {
        string ext = ImageExtensions.Contains(extension ?? string.Empty)
            ? extension!.ToLowerInvariant()
            : ".jpg";
        return BaseForTitle(title) + ext;
    }

    /// <summary>Base sûre sans extension, jamais vide, jamais réservée.</summary>
    public static string BaseForTitle(string? title)
    {
        string original = (title ?? string.Empty).Trim();
        // Slug historique : minuscules, espaces en tirets.
        string naive = string.Join('-', original.ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

        var builder = new StringBuilder(naive.Length);
        foreach (char c in naive)
            builder.Append(IsForbidden(c) ? '-' : c);
        string safe = CollapseDashes(builder.ToString())
            .Trim('-', '.', ' ');
        if (safe.Length == 0)
            safe = "jaquette";

        bool altered = !string.Equals(safe, naive, StringComparison.Ordinal);
        // Windows réserve aussi « CON.txt » : le segment avant le
        // premier point décide.
        if (Reserved.Contains(safe.Split('.')[0]))
            altered = true;
        if (safe.Length > MaxBaseLength)
        {
            safe = safe[..MaxBaseLength].TrimEnd('-', '.', ' ');
            if (safe.Length == 0)
                safe = "jaquette";
            altered = true;
        }
        // Suffixe hash seulement si le titre a été modifié : distingue
        // les collisions d'assainissement sans renommer les caches sains.
        return altered ? safe + "-" + HashSuffix(original) : safe;
    }

    /// <summary>
    /// Chemin temporaire atomique dans le même dossier que la cible
    /// (nom sûr hérité de la cible, unique pour les scans parallèles).
    /// </summary>
    public static string TempPathFor(string path) =>
        path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";

    private static bool IsForbidden(char c) =>
        c < 32 || c is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*';

    private static string CollapseDashes(string value)
    {
        var builder = new StringBuilder(value.Length);
        bool lastDash = false;
        foreach (char c in value)
        {
            if (c == '-')
            {
                if (lastDash) continue;
                lastDash = true;
            }
            else
            {
                lastDash = false;
            }
            builder.Append(c);
        }
        return builder.ToString();
    }

    private static string HashSuffix(string original)
    {
        byte[] hash = SHA256.HashData(
            Encoding.UTF8.GetBytes(original.ToLowerInvariant()));
        return Convert.ToHexString(hash)[..8].ToLowerInvariant();
    }
}
