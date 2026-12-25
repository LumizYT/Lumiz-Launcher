using System.IO;
using System.Net.Http;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services.Metadata;

/// <summary>
/// Jaquette ajoutée à la main (v0.9.9, demande de Liam : bouton à
/// côté de « Ajouter un jeu » pour les jeux sans jaquette).
/// Trois sources sûres : image locale choisie, URL https téléchargée,
/// ou recherche automatique IGDB/SteamGridDB (orchestrée par l'écran
/// via GameRecognitionService/CoverCacheService).
///
/// Sécurité : le contenu est validé par signature d'image (magic
/// bytes PNG/JPEG/WebP/GIF/BMP), jamais sur la seule extension ou le
/// seul Content-Type ; taille plafonnée ; URL https uniquement ;
/// fichier copié dans le dossier Covers sous nom sûr, jamais de
/// chemin arbitraire écrit. Un échec ne touche pas la jaquette
/// actuelle et n'est jamais une popup bloquante côté scan.
/// </summary>
public sealed class ManualCoverService
{
    public const long MaxCoverBytes = 15 * 1024 * 1024;

    private readonly string _coversDirectory;
    private readonly HttpClient _http;

    public ManualCoverService(string coversDirectory, HttpClient? http = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(coversDirectory);
        _coversDirectory = coversDirectory;
        _http = http ?? new HttpClient();
    }

    /// <summary>Jeux sans jaquette affichable (ni fichier local présent, ni URL).</summary>
    public static List<GameEntry> GamesWithoutCover(
        IEnumerable<GameEntry> games, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        return games
            .Where(g =>
                (string.IsNullOrWhiteSpace(g.CoverImagePath) ||
                 !fileExists(g.CoverImagePath)) &&
                string.IsNullOrWhiteSpace(g.CoverImageUrl))
            .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Extension d'image détectée par signature, ou null si ce n'est pas une image.</summary>
    public static string? DetectImageExtension(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 8 &&
            bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E &&
            bytes[3] == 0x47)
            return ".png";
        if (bytes.Length >= 3 &&
            bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return ".jpg";
        if (bytes.Length >= 12 &&
            bytes[..4].SequenceEqual("RIFF"u8) &&
            bytes.Slice(8, 4).SequenceEqual("WEBP"u8))
            return ".webp";
        if (bytes.Length >= 6 &&
            (bytes[..6].SequenceEqual("GIF87a"u8) ||
             bytes[..6].SequenceEqual("GIF89a"u8)))
            return ".gif";
        if (bytes.Length >= 2 && bytes[0] == (byte)'B' && bytes[1] == (byte)'M')
            return ".bmp";
        return null;
    }

    /// <summary>
    /// Copie une image locale choisie dans Covers et la pose comme
    /// jaquette du jeu. Retourne le chemin local, ou null si le
    /// fichier n'est pas une image valide/trop gros/introuvable.
    /// </summary>
    public string? SetCoverFromLocalFile(GameEntry game, string sourcePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                return null;
            var info = new FileInfo(sourcePath);
            if (info.Length == 0 || info.Length > MaxCoverBytes)
                return null;
            byte[] bytes = File.ReadAllBytes(sourcePath);
            return SaveCoverBytes(game, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Télécharge une jaquette depuis une URL https et la pose.
    /// Retourne le chemin local, ou null (URL non https, échec
    /// réseau, contenu non-image, trop gros) sans rien écraser.
    /// </summary>
    public async Task<string?> SetCoverFromUrlAsync(
        GameEntry game, string? url, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate((url ?? string.Empty).Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps)
            return null;
        try
        {
            using var response = await _http.GetAsync(
                uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;
            if (response.Content.Headers.ContentLength is > MaxCoverBytes)
                return null;
            byte[] bytes = await response.Content
                .ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            if (bytes.Length == 0 || bytes.Length > MaxCoverBytes)
                return null;
            return SaveCoverBytes(game, bytes);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException
                                       or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string? SaveCoverBytes(GameEntry game, byte[] bytes)
    {
        string? extension = DetectImageExtension(bytes);
        if (extension is null)
            return null;
        Directory.CreateDirectory(_coversDirectory);
        string path = Path.Combine(_coversDirectory,
            SafeCacheFileName.ForTitle(game.Name, extension));
        // Ne jamais écraser une jaquette différente déjà en cache
        // sous le même nom sûr : suffixe numéroté si contenu différent.
        for (int suffix = 2; File.Exists(path) &&
             !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes); suffix++)
        {
            string stem = Path.GetFileNameWithoutExtension(path);
            if (suffix > 2)
                stem = stem[..stem.LastIndexOf('-')];
            path = Path.Combine(_coversDirectory, $"{stem}-{suffix}{extension}");
        }
        if (!File.Exists(path))
        {
            string temp = SafeCacheFileName.TempPathFor(path);
            try
            {
                File.WriteAllBytes(temp, bytes);
                File.Move(temp, path, overwrite: false);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
        game.CoverImagePath = path;
        return path;
    }
}
