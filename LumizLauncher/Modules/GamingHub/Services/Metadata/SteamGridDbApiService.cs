using System.Net.Http;
using System.IO;
using System.Net.Http.Headers;
using System.Text.Json;

namespace LumizLauncher.Modules.GamingHub.Services.Metadata;

public sealed record SteamGridDbOptions(string? ApiKey)
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
}

public sealed record SteamGridArtwork(string Url, string? ThumbUrl);

/// <summary>
/// Jaquettes SteamGridDB. Clé via user secrets (SteamGridDb:ApiKey).
/// Sans clé, repli propre : aucune jaquette, aucune erreur bloquante.
/// Réponses mises en cache dans lumiz.db, images téléchargées en local.
/// </summary>
public sealed class SteamGridDbApiService
{
    private const string BaseUrl = "https://www.steamgriddb.com/api/v2";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromDays(30);

    private readonly SteamGridDbOptions _options;
    private readonly HttpClient _http;
    private readonly IMetadataCache _cache;
    private readonly string _imageDirectory;

    public SteamGridDbApiService(
        SteamGridDbOptions options, string imageDirectory,
        HttpClient? http = null, IMetadataCache? cache = null)
    {
        _options = options;
        _imageDirectory = imageDirectory;
        _http = http ?? new HttpClient();
        _cache = cache ?? new NullMetadataCache();
    }

    public bool IsConfigured => _options.IsConfigured;

    public const string MissingKeyMessage =
        "Clé SteamGridDB absente : crée une clé sur steamgriddb.com (profil, API), puis " +
        "enregistre SteamGridDb:ApiKey dans les user secrets. Sans clé, les jaquettes " +
        "IGDB restent utilisées.";

    public async Task<SteamGridArtwork?> FindCoverAsync(
        string gameName, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(gameName)) return null;
        string key = "cover:" + IgdbApiService.NormalizeKey(gameName);
        string? cached = _cache.Get("steamgriddb", key);
        if (cached is not null) return ParseCachedCover(cached);

        string searchPayload = await GetAsync(
            $"{BaseUrl}/search/autocomplete/{Uri.EscapeDataString(gameName)}",
            cancellationToken).ConfigureAwait(false);
        long? gameId = ParseFirstGameId(searchPayload);
        if (gameId is null)
        {
            _cache.Set("steamgriddb", key, "{}", CacheTtl);
            return null;
        }
        string gridsPayload = await GetAsync(
            $"{BaseUrl}/grids/game/{gameId.Value}?dimensions=600x900&types=static",
            cancellationToken).ConfigureAwait(false);
        SteamGridArtwork? artwork = ParseFirstGrid(gridsPayload);
        _cache.Set("steamgriddb", key,
            artwork is null ? "{}" : JsonSerializer.Serialize(artwork), CacheTtl);
        return artwork;
    }

    /// <summary>
    /// Télécharge la jaquette dans le cache local et renvoie son
    /// chemin, ou null. Ne lève jamais (hors annulation) : un échec
    /// de jaquette donne le placeholder, pas une popup (v0.8.5,
    /// what-the-golf? : le « ? » du titre rendait le chemin invalide
    /// sous Windows et l'IOException remontait jusqu'au scan).
    /// </summary>
    public async Task<string?> DownloadCoverAsync(
        string gameName, CancellationToken cancellationToken = default)
    {
        try
        {
            SteamGridArtwork? artwork = await FindCoverAsync(gameName, cancellationToken)
                .ConfigureAwait(false);
            if (artwork is null) return null;
            string extension = Path.GetExtension(new Uri(artwork.Url).AbsolutePath);
            Directory.CreateDirectory(_imageDirectory);
            string path = Path.Combine(_imageDirectory,
                SafeCacheFileName.ForTitle(gameName,
                    string.IsNullOrWhiteSpace(extension) ? ".png" : extension));
            if (File.Exists(path)) return path;
            using var response = await _http.GetAsync(artwork.Url, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            if (bytes.Length == 0) return null;
            string temp = SafeCacheFileName.TempPathFor(path);
            try
            {
                await File.WriteAllBytesAsync(temp, bytes, cancellationToken).ConfigureAwait(false);
                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            return path;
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

    private async Task<string> GetAsync(string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"SteamGridDB a répondu {(int)response.StatusCode}. Vérifie SteamGridDb:ApiKey dans les user secrets.");
        return payload;
    }

    internal static long? ParseFirstGameId(string payload)
    {
        using var doc = JsonDocument.Parse(payload);
        if (!doc.RootElement.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in data.EnumerateArray())
            if (item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number)
                return id.GetInt64();
        return null;
    }

    internal static SteamGridArtwork? ParseFirstGrid(string payload)
    {
        using var doc = JsonDocument.Parse(payload);
        if (!doc.RootElement.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in data.EnumerateArray())
        {
            string? url = item.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String
                ? u.GetString() : null;
            if (string.IsNullOrWhiteSpace(url)) continue;
            string? thumb = item.TryGetProperty("thumb", out var t) && t.ValueKind == JsonValueKind.String
                ? t.GetString() : null;
            return new SteamGridArtwork(url, thumb);
        }
        return null;
    }

    private static SteamGridArtwork? ParseCachedCover(string payload)
    {
        try { return JsonSerializer.Deserialize<SteamGridArtwork>(payload); }
        catch (JsonException) { return null; }
    }
}
