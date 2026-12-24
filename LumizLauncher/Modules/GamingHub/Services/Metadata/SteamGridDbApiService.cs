using System.Net.Http;
using System.IO;
using System.Net.Http.Headers;
using System.Text.Json;
using LumizLauncher.Core.Services;

namespace LumizLauncher.Modules.GamingHub.Services.Metadata;

public sealed record SteamGridDbOptions(string? ApiKey)
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
    public SteamGridDbOptions Cleaned() =>
        new(CredentialCleaner.Clean(ApiKey));
}

public sealed record SteamGridArtwork(string Url, string? ThumbUrl);

/// <summary>Cause exacte d'un échec SteamGridDB (v0.9.8).</summary>
public enum SteamGridFailureKind
{
    None,
    MissingKey,
    InvalidFormat,
    /// <summary>Clé refusée (HTTP 401/403).</summary>
    InvalidKey,
    Network,
    RateLimited,
    ServerError,
    BadRequest
}

public sealed class SteamGridUnavailableException : Exception
{
    public SteamGridFailureKind Kind { get; }
    public int? HttpStatus { get; }
    public SteamGridUnavailableException(
        SteamGridFailureKind kind, string message,
        Exception? inner = null, int? httpStatus = null)
        : base(message, inner)
    {
        Kind = kind;
        HttpStatus = httpStatus;
    }
}

/// <summary>
/// Jaquettes SteamGridDB. Clé via configuration intégrée Paramètres
/// (DPAPI) avec repli anciens user secrets (v0.9.8), relue à chaque
/// usage (aucun redémarrage). Sans clé ou en échec : placeholder
/// propre, jamais bloquant, jamais de popup. Causes distinguées
/// (absente/invalide/réseau/429/5xx) dans LastFailure et le test.
/// Réponses mises en cache dans la base locale, images en local ;
/// cache négatif invalidé après changement/test de clé réussi.
/// </summary>
public sealed class SteamGridDbApiService
{
    private const string BaseUrl = "https://www.steamgriddb.com/api/v2";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromDays(30);

    private readonly Func<SteamGridDbOptions> _optionsProvider;
    private readonly HttpClient _http;
    private readonly IMetadataCache _cache;
    private readonly string _imageDirectory;

    /// <summary>Dernier échec classifié (null si dernier appel OK).</summary>
    public SteamGridUnavailableException? LastFailure { get; private set; }

    public SteamGridDbApiService(
        SteamGridDbOptions options, string imageDirectory,
        HttpClient? http = null, IMetadataCache? cache = null)
        : this(() => options, imageDirectory, http, cache) { }

    public SteamGridDbApiService(
        Func<SteamGridDbOptions> optionsProvider, string imageDirectory,
        HttpClient? http = null, IMetadataCache? cache = null)
    {
        _optionsProvider = optionsProvider;
        _imageDirectory = imageDirectory;
        _http = http ?? new HttpClient();
        _cache = cache ?? new NullMetadataCache();
    }

    private SteamGridDbOptions Options => _optionsProvider().Cleaned();

    public bool IsConfigured => Options.IsConfigured;

    public const string MissingKeyMessage =
        "Clé SteamGridDB absente : crée une clé sur steamgriddb.com " +
        "(profil, API), puis saisis-la dans Paramètres → Général → " +
        "Clés API (IGDB / SteamGridDB) et clique « Tester " +
        "SteamGridDB ». Sans clé, les jaquettes IGDB restent " +
        "utilisées et un placeholder propre s'affiche sinon.";

    public static string HelpMessage(SteamGridFailureKind kind) => kind switch
    {
        SteamGridFailureKind.MissingKey => MissingKeyMessage,
        SteamGridFailureKind.InvalidFormat =>
            "Format de clé SteamGridDB invalide : recolle la clé " +
            "entière, sans texte autour, dans Paramètres → Clés API.",
        SteamGridFailureKind.InvalidKey =>
            "Clé SteamGridDB refusée (HTTP 401/403) : clé invalide, " +
            "révoquée ou copie incomplète. Régénère-la sur " +
            "steamgriddb.com (profil, API), ressaisis-la dans " +
            "Paramètres → Clés API, puis « Tester SteamGridDB ». " +
            "Les jaquettes manquantes seront retentées au scan.",
        SteamGridFailureKind.Network =>
            "Pas de connexion vers SteamGridDB (steamgriddb.com) : " +
            "vérifie internet/VPN/pare-feu, puis refais un scan. " +
            "Placeholder en attendant, rien n'est bloqué.",
        SteamGridFailureKind.RateLimited =>
            "Limite SteamGridDB atteinte (HTTP 429) : attends " +
            "quelques minutes, les jaquettes manquantes seront " +
            "retentées au prochain scan.",
        SteamGridFailureKind.ServerError =>
            "Erreur serveur SteamGridDB (HTTP 5xx) : réessaie plus " +
            "tard, placeholder en attendant.",
        SteamGridFailureKind.BadRequest =>
            "SteamGridDB a répondu HTTP 400 (paramètres) : ce n'est " +
            "pas forcément la clé. Placeholder, rien n'est bloqué.",
        _ => string.Empty
    };

    internal static SteamGridFailureKind ClassifyStatus(int statusCode) =>
        statusCode switch
        {
            401 or 403 => SteamGridFailureKind.InvalidKey,
            429 => SteamGridFailureKind.RateLimited,
            400 => SteamGridFailureKind.BadRequest,
            _ => SteamGridFailureKind.ServerError
        };

    /// <summary>
    /// Test exact (bouton « Tester SteamGridDB ») : format puis
    /// recherche minimale authentifiée. Succès = cache négatif
    /// invalidé, jaquettes manquantes retentées au prochain scan.
    /// </summary>
    public async Task<ApiTestResult> TestConnectionAsync(
        CancellationToken cancellationToken = default)
    {
        SteamGridDbOptions options = Options;
        if (!options.IsConfigured)
            return new ApiTestResult(false, MissingKeyMessage);
        string? format = CredentialCleaner.FormatProblem(
            "Clé SteamGridDB", options.ApiKey);
        if (format is not null)
            return new ApiTestResult(false,
                format + " Aucun appel réseau fait.");
        try
        {
            await GetAsync(
                $"{BaseUrl}/search/autocomplete/Minecraft",
                cancellationToken).ConfigureAwait(false);
            LastFailure = null;
            _cache.ClearNegative("steamgriddb");
            return new ApiTestResult(true,
                "SteamGridDB OK : clé acceptée. Les jaquettes " +
                "manquantes seront retentées au prochain scan " +
                "(placeholder en attendant, jamais bloquant).", 200);
        }
        catch (SteamGridUnavailableException ex)
        {
            LastFailure = ex;
            return new ApiTestResult(false,
                ex.Message + "\n\n" + HelpMessage(ex.Kind), ex.HttpStatus);
        }
    }

    public async Task<SteamGridArtwork?> FindCoverAsync(
        string gameName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(gameName)) return null;
        SteamGridDbOptions options = Options;
        if (!options.IsConfigured)
        {
            LastFailure = new SteamGridUnavailableException(
                SteamGridFailureKind.MissingKey, MissingKeyMessage);
            return null;
        }
        string? format = CredentialCleaner.FormatProblem(
            "Clé SteamGridDB", options.ApiKey);
        if (format is not null)
        {
            LastFailure = new SteamGridUnavailableException(
                SteamGridFailureKind.InvalidFormat, format);
            return null;
        }
        string key = "cover:" + IgdbApiService.NormalizeKey(gameName);
        string? cached = _cache.Get("steamgriddb", key);
        if (cached is not null) return ParseCachedCover(cached);

        // Un échec (clé/réseau/429/5xx) lève une cause classifiée et
        // n'écrit AUCUN cache négatif : retry au prochain scan.
        // Seule une réponse OK sans résultat est cachée en négatif,
        // invalidable après changement/test de clé réussi.
        string searchPayload = await GetAsync(
            $"{BaseUrl}/search/autocomplete/{Uri.EscapeDataString(gameName)}",
            cancellationToken).ConfigureAwait(false);
        long? gameId = ParseFirstGameId(searchPayload);
        if (gameId is null)
        {
            _cache.Set("steamgriddb", key, "{}", CacheTtl);
            LastFailure = null;
            return null;
        }
        string gridsPayload = await GetAsync(
            $"{BaseUrl}/grids/game/{gameId.Value}?dimensions=600x900&types=static",
            cancellationToken).ConfigureAwait(false);
        SteamGridArtwork? artwork = ParseFirstGrid(gridsPayload);
        _cache.Set("steamgriddb", key,
            artwork is null ? "{}" : JsonSerializer.Serialize(artwork), CacheTtl);
        LastFailure = null;
        return artwork;
    }

    /// <summary>
    /// Télécharge la jaquette dans le cache local et renvoie son
    /// chemin, ou null. Ne lève jamais (hors annulation) : un échec
    /// de jaquette donne le placeholder, pas une popup (v0.8.5).
    /// La cause classifiée reste lisible dans LastFailure.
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
            if (!response.IsSuccessStatusCode)
            {
                LastFailure = new SteamGridUnavailableException(
                    ClassifyStatus((int)response.StatusCode),
                    $"Téléchargement de jaquette SteamGridDB refusé " +
                    $"(HTTP {(int)response.StatusCode}).",
                    httpStatus: (int)response.StatusCode);
                return null;
            }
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
        catch (SteamGridUnavailableException ex)
        {
            LastFailure = ex;
            return null;
        }
        catch (HttpRequestException ex)
        {
            LastFailure = new SteamGridUnavailableException(
                SteamGridFailureKind.Network,
                $"Pas de connexion vers SteamGridDB : {ex.Message}", ex);
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task<string> GetAsync(string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", Options.ApiKey);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
            when (!cancellationToken.IsCancellationRequested)
        {
            throw new SteamGridUnavailableException(
                SteamGridFailureKind.Network,
                "Délai dépassé en contactant SteamGridDB.");
        }
        catch (HttpRequestException ex)
        {
            throw new SteamGridUnavailableException(
                SteamGridFailureKind.Network,
                $"Pas de connexion vers SteamGridDB : {ex.Message}", ex);
        }
        using (response)
        {
            string payload = await response.Content
                .ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var kind = ClassifyStatus((int)response.StatusCode);
                string? detail = IgdbApiService.SanitizeServerMessage(
                    payload, Options.ApiKey);
                throw new SteamGridUnavailableException(kind,
                    $"SteamGridDB a répondu HTTP {(int)response.StatusCode}" +
                    (detail is null ? "." : $" : {detail}"),
                    httpStatus: (int)response.StatusCode);
            }
            return payload;
        }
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
