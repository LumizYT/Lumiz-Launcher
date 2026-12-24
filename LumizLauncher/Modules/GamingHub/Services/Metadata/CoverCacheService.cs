using System.IO;
using System.Net.Http;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services.Metadata;

/// <summary>
/// Jaquettes locales (v0.8.3, retour réel du 23/12 : Genshin Impact
/// carte noire). Cause : seule la jaquette SteamGridDB téléchargée
/// était affichée, l'URL IGDB stockée n'était jamais ni téléchargée
/// ni liée à l'écran. Ordre désormais : couverture IGDB
/// (t_cover_big) téléchargée en cache local, repli SteamGridDB si
/// IGDB n'a pas de couverture ou si le téléchargement échoue, un
/// retry sur échec temporaire. Sans jaquette, l'écran affiche un
/// placeholder propre (dégradé + initiale), jamais une carte noire.
/// </summary>
public sealed class CoverCacheService
{
    private readonly string _imageDirectory;
    private readonly HttpClient _http;
    private readonly SteamGridDbApiService? _steamGridDb;

    public CoverCacheService(
        string imageDirectory,
        SteamGridDbApiService? steamGridDb = null,
        HttpClient? http = null)
    {
        _imageDirectory = imageDirectory;
        _steamGridDb = steamGridDb;
        _http = http ?? new HttpClient();
    }

    /// <summary>
    /// Assure une jaquette locale pour un jeu confirmé. Retourne le
    /// chemin local, ou null si aucune source n'a de jaquette (le
    /// placeholder prend le relais, ce n'est pas une erreur).
    /// </summary>
    public async Task<string?> EnsureCoverAsync(
        GameEntry game, CancellationToken cancellationToken = default)
    {
        // Un échec de jaquette n'est jamais une erreur bloquante
        // (v0.8.5 : la popup what-the-golf? venait d'ici) : placeholder
        // propre à l'écran, retry silencieux au prochain scan.
        try
        {
            if (!string.IsNullOrWhiteSpace(game.CoverImagePath) &&
                File.Exists(game.CoverImagePath))
                return game.CoverImagePath;

            // 1. Couverture IGDB d'abord.
            if (!string.IsNullOrWhiteSpace(game.CoverImageUrl))
            {
                string? path = await DownloadWithRetryAsync(
                    game.Name, NormalizeIgdbCoverUrl(game.CoverImageUrl),
                    cancellationToken).ConfigureAwait(false);
                if (path is not null)
                    return path;
            }

            // 2. Repli SteamGridDB.
            if (_steamGridDb is { IsConfigured: true })
            {
                return await _steamGridDb
                    .DownloadCoverAsync(game.Name, cancellationToken)
                    .ConfigureAwait(false);
            }
            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>URL IGDB en t_cover_big, https, jamais t_thumb.</summary>
    internal static string NormalizeIgdbCoverUrl(string url)
    {
        string normalized = url.Trim();
        if (normalized.StartsWith("//", StringComparison.Ordinal))
            normalized = "https:" + normalized;
        return normalized.Replace("t_thumb", "t_cover_big", StringComparison.Ordinal);
    }

    private async Task<string?> DownloadWithRetryAsync(
        string gameName, string url, CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                string extension = Path.GetExtension(new Uri(url).AbsolutePath);
                Directory.CreateDirectory(_imageDirectory);
                // Nom sûr v0.8.5 : « what the golf? » ne met plus de
                // « ? » interdit dans le chemin cache.
                string path = Path.Combine(_imageDirectory,
                    SafeCacheFileName.ForTitle(gameName, extension));
                if (File.Exists(path))
                    return path;
                using var response = await _http.GetAsync(url, cancellationToken)
                    .ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    if (attempt == 0)
                    {
                        await Task.Delay(250, cancellationToken).ConfigureAwait(false);
                        continue;
                    }
                    return null;
                }
                byte[] bytes = await response.Content
                    .ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                if (bytes.Length == 0)
                    return null;
                string temp = SafeCacheFileName.TempPathFor(path);
                try
                {
                    await File.WriteAllBytesAsync(temp, bytes, cancellationToken)
                        .ConfigureAwait(false);
                    File.Move(temp, path, overwrite: true);
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                return path;
            }
            catch (HttpRequestException) when (attempt == 0)
            {
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                return null; // placeholder, jamais de popup jaquette
            }
        }
        return null;
    }
}
