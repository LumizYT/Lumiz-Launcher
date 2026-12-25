using System.Net.Http;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using LumizLauncher.Core.Services;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services.Metadata;

public sealed record IgdbOptions(string? ClientId, string? ClientSecret)
{
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    /// <summary>Valeurs nettoyées (guillemets/espaces collés retirés, v0.9.8).</summary>
    public IgdbOptions Cleaned() => new(
        CredentialCleaner.Clean(ClientId),
        CredentialCleaner.Clean(ClientSecret));
}

/// <summary>Résultat d'un test de connexion IGDB/SteamGridDB (v0.9.8).</summary>
public sealed record ApiTestResult(
    bool Success, string Message, int? HttpStatus = null);

/// <summary>
/// IGDB injoignable avec cause exacte (v0.9.7, précisée v0.9.8) :
/// clés absentes, format invalide, jeton Twitch refusé, API IGDB
/// refusée, HTTP 400 paramètres, réseau, limite ou serveur. Ce n'est
/// jamais une réponse sur le jeu : le candidat est conservé sans
/// décision et retenté au prochain scan. Le message serveur est
/// assaini : aucune valeur de clé n'y figure jamais.
/// </summary>
public sealed class IgdbUnavailableException : Exception
{
    public IgdbFailureKind Kind { get; }
    public int? HttpStatus { get; }
    /// <summary>Étape en échec : « Twitch (jeton) » ou « IGDB (API) ».</summary>
    public string? Stage { get; }

    public IgdbUnavailableException(
        IgdbFailureKind kind, string message, Exception? inner = null,
        int? httpStatus = null, string? stage = null)
        : base(message, inner)
    {
        Kind = kind;
        HttpStatus = httpStatus;
        Stage = stage;
    }
}

/// <summary>
/// Client IGDB (Twitch OAuth client credentials). Les identifiants
/// viennent de la configuration intégrée Paramètres (DPAPI) avec
/// repli anciens user secrets (v0.9.8), jamais du code. Le
/// fournisseur d'options est relu à chaque usage : une sauvegarde
/// Paramètres est appliquée sans redémarrage, jeton invalidé si les
/// clés changent. Résultats en cache dans la base locale.
/// </summary>
public sealed class IgdbApiService
{
    private const string TokenUrl = "https://id.twitch.tv/oauth2/token";
    private const string GamesUrl = "https://api.igdb.com/v4/games";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromDays(30);

    private readonly Func<IgdbOptions> _optionsProvider;
    private readonly HttpClient _http;
    private readonly IMetadataCache _cache;
    private string? _accessToken;
    private string? _tokenFingerprint;
    private DateTimeOffset _tokenExpiresAt = DateTimeOffset.MinValue;
    private readonly SemaphoreSlim _tokenGate = new(1, 1);

    // Limite IGDB : 4 requêtes/seconde. Toutes les requêtes réseau
    // (jeton Twitch compris) passent par cette porte, espacées d'au
    // moins 260 ms ; les réponses en cache ne comptent pas.
    internal static readonly TimeSpan MinRequestInterval = TimeSpan.FromMilliseconds(260);
    private readonly SemaphoreSlim _rateGate = new(1, 1);
    private DateTimeOffset _lastRequestAt = DateTimeOffset.MinValue;

    private async Task ThrottleAsync(CancellationToken cancellationToken)
    {
        await _rateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var wait = _lastRequestAt + MinRequestInterval - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
            _lastRequestAt = DateTimeOffset.UtcNow;
        }
        finally { _rateGate.Release(); }
    }

    public IgdbApiService(IgdbOptions options, HttpClient? http = null, IMetadataCache? cache = null)
        : this(() => options, http, cache) { }

    public IgdbApiService(
        Func<IgdbOptions> optionsProvider,
        HttpClient? http = null, IMetadataCache? cache = null)
    {
        _optionsProvider = optionsProvider;
        _http = http ?? new HttpClient();
        _cache = cache ?? new NullMetadataCache();
    }

    private IgdbOptions Options => _optionsProvider().Cleaned();

    public bool IsConfigured => Options.IsConfigured;

    public static string MissingKeysMessage =>
        "Clés IGDB absentes : aucun jeu ne peut être reconnu. " +
        "Crée une application confidentielle sur dev.twitch.tv/console/apps, " +
        "puis saisis le Client ID et le Client Secret dans " +
        "Paramètres → Général → Clés API (IGDB / SteamGridDB), " +
        "clique « Enregistrer les clés » puis « Tester IGDB ». " +
        "Les clés restent sur cet ordinateur, chiffrées pour ton " +
        "compte Windows : ne les colle jamais dans un chat. " +
        "Refais ensuite un scan : les candidats sont conservés, " +
        "rien n'a été décidé sans IGDB.";

    /// <summary>Aide exacte selon la cause, affichée dans le bilan du scan.</summary>
    public static string HelpMessage(IgdbFailureKind kind) => kind switch
    {
        IgdbFailureKind.MissingKeys => MissingKeysMessage,
        IgdbFailureKind.InvalidFormat =>
            "Format de clé IGDB invalide : une valeur saisie ne ressemble " +
            "pas à une clé Twitch (trop courte, ou caractères inattendus). " +
            "Recolle le Client ID et le Client Secret entiers, sans texte " +
            "autour, dans Paramètres → Général → Clés API, puis " +
            "« Tester IGDB ». Les candidats sont conservés.",
        IgdbFailureKind.TwitchTokenRejected or
        IgdbFailureKind.AuthenticationRejected =>
            "Authentification Twitch refusée (jeton id.twitch.tv) : le " +
            "Client ID et/ou le Client Secret ne correspondent pas à une " +
            "application Twitch confidentielle valide (secret régénéré, " +
            "valeurs de deux applications différentes, ou copie " +
            "incomplète). Vérifie l'application sur " +
            "dev.twitch.tv/console/apps, régénère le secret si besoin, " +
            "puis ressaisis les deux valeurs dans Paramètres → Général " +
            "→ Clés API et clique « Tester IGDB ». Aucun redémarrage " +
            "nécessaire ; refais ensuite un scan, les candidats sont " +
            "conservés, rien n'a été décidé sans IGDB.",
        IgdbFailureKind.IgdbApiRejected =>
            "Jeton Twitch obtenu, mais l'API IGDB (api.igdb.com) a refusé " +
            "la requête : le Client ID envoyé à IGDB ne correspond pas " +
            "au jeton, ou l'application Twitch n'a pas accès à IGDB. " +
            "Ressaisis les deux valeurs de la même application dans " +
            "Paramètres → Général → Clés API, puis « Tester IGDB ». " +
            "Les candidats sont conservés.",
        IgdbFailureKind.BadRequest =>
            "IGDB a répondu HTTP 400 (paramètres de requête refusés) : " +
            "ce n'est pas un refus d'authentification, les clés peuvent " +
            "être bonnes. Refais un scan ; si cela persiste, signale-le " +
            "avec le message exact du test IGDB (Paramètres → Clés API). " +
            "Les candidats sont conservés.",
        IgdbFailureKind.Network =>
            "Pas de connexion vers Twitch/IGDB (id.twitch.tv / api.igdb.com) : " +
            "vérifie ta connexion internet, un éventuel VPN/pare-feu/antivirus " +
            "qui bloquerait l'application, puis refais un scan. Les " +
            "candidats sont conservés, rien n'a été décidé sans IGDB.",
        IgdbFailureKind.RateLimited =>
            "Limite de requêtes IGDB atteinte (HTTP 429) : attends quelques " +
            "minutes puis refais un scan. Les candidats sont conservés, " +
            "rien n'a été décidé sans IGDB.",
        IgdbFailureKind.ServerError =>
            "Erreur côté serveur Twitch/IGDB : réessaie plus tard avec un " +
            "nouveau scan. Les candidats sont conservés, rien n'a été " +
            "décidé sans IGDB.",
        _ => string.Empty
    };

    /// <summary>
    /// Classification HTTP v0.9.8 : un 400 du jeton Twitch = clés
    /// refusées ; un 400 de l'API IGDB = paramètres, jamais confondu
    /// avec une authentification refusée.
    /// </summary>
    internal static IgdbFailureKind ClassifyStatus(
        int statusCode, bool tokenEndpoint) => statusCode switch
        {
            429 => IgdbFailureKind.RateLimited,
            401 or 403 => tokenEndpoint
                ? IgdbFailureKind.TwitchTokenRejected
                : IgdbFailureKind.IgdbApiRejected,
            400 => tokenEndpoint
                ? IgdbFailureKind.TwitchTokenRejected
                : IgdbFailureKind.BadRequest,
            _ => IgdbFailureKind.ServerError
        };

    // Compatibilité v0.9.7 (étape jeton par défaut).
    internal static IgdbFailureKind ClassifyStatus(int statusCode) =>
        ClassifyStatus(statusCode, tokenEndpoint: true);

    /// <summary>
    /// Message d'erreur serveur assaini : champ message/error du JSON
    /// Twitch/IGDB, tronqué, valeurs de clés retirées si présentes.
    /// </summary>
    internal static string? SanitizeServerMessage(
        string payload, params string?[] secrets)
    {
        string? message = null;
        try
        {
            using var doc = JsonDocument.Parse(payload);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (string field in new[]
                         { "message", "error_description", "error", "title" })
                {
                    if (doc.RootElement.TryGetProperty(field, out var value) &&
                        value.ValueKind == JsonValueKind.String &&
                        !string.IsNullOrWhiteSpace(value.GetString()))
                    {
                        message = value.GetString();
                        break;
                    }
                }
            }
        }
        catch (JsonException) { /* réponse non JSON : aucun détail repris */ }
        if (string.IsNullOrWhiteSpace(message)) return null;
        foreach (string? secret in secrets)
            if (!string.IsNullOrWhiteSpace(secret))
                message = message.Replace(secret, "•••",
                    StringComparison.Ordinal);
        message = string.Join(' ', message.Split(
            (char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return message.Length <= 200 ? message : message[..200] + "…";
    }

    /// <summary>
    /// Test exact (bouton « Tester IGDB ») : format, jeton Twitch,
    /// puis requête IGDB minimale. Cause précise par étape, HTTP et
    /// message serveur assaini, aucun secret affiché. Un succès
    /// invalide le cache négatif IGDB pour retenter les candidats.
    /// </summary>
    public async Task<ApiTestResult> TestConnectionAsync(
        CancellationToken cancellationToken = default)
    {
        IgdbOptions options = Options;
        if (!options.IsConfigured)
            return new ApiTestResult(false, MissingKeysMessage);
        string? format =
            CredentialCleaner.FormatProblem("Client ID IGDB", options.ClientId) ??
            CredentialCleaner.FormatProblem("Client Secret IGDB", options.ClientSecret);
        if (format is not null)
            return new ApiTestResult(false, format + " Aucun appel réseau fait.");
        try
        {
            _accessToken = null; // tester les clés actuelles, pas un vieux jeton
            _tokenFingerprint = null;
            await PostGamesAsync("fields name; limit 1;", cancellationToken)
                .ConfigureAwait(false);
            _cache.ClearNegative("igdb");
            return new ApiTestResult(true,
                "IGDB OK : jeton Twitch accepté et API IGDB répond. " +
                "Refais un scan dans le Gaming Hub : les candidats " +
                "conservés seront retentés.", 200);
        }
        catch (IgdbUnavailableException ex)
        {
            return new ApiTestResult(false,
                ex.Message + "\n\n" + HelpMessage(ex.Kind), ex.HttpStatus);
        }
    }

    public async Task<IReadOnlyList<GameEntry>> SearchGamesAsync(
        string name, CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        string key = "search:v084:" + NormalizeKey(name);
        string? cached = _cache.Get("igdb", key);
        if (cached is not null) return ParseGames(cached);

        string escaped = name.Replace("\\", "\\\\").Replace("\"", "\\\"");
        string body =
            "fields name,summary,first_release_date,rating,rating_count,genres.name," +
            "involved_companies.company.name,involved_companies.developer," +
            "involved_companies.publisher,cover.url,websites.url,platforms.name,category; " +
            $"search \"{escaped}\"; limit 10;";
        string payload = await PostGamesAsync(body, cancellationToken).ConfigureAwait(false);
        _cache.Set("igdb", key, payload, CacheTtl);
        return ParseGames(payload);
    }

    public async Task<GameEntry?> GetGameAsync(long igdbId, CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        string key = "game:" + igdbId.ToString(CultureInfo.InvariantCulture);
        string? cached = _cache.Get("igdb", key);
        if (cached is not null) return ParseGames(cached).FirstOrDefault();

        string body =
            "fields name,summary,first_release_date,rating,rating_count,genres.name," +
            "involved_companies.company.name,involved_companies.developer," +
            "involved_companies.publisher,cover.url,websites.url,platforms.name,category; " +
            $"where id = {igdbId.ToString(CultureInfo.InvariantCulture)}; limit 1;";
        string payload = await PostGamesAsync(body, cancellationToken).ConfigureAwait(false);
        _cache.Set("igdb", key, payload, CacheTtl);
        return ParseGames(payload).FirstOrDefault();
    }

    private void EnsureConfigured()
    {
        IgdbOptions options = Options;
        if (!options.IsConfigured)
            throw new IgdbUnavailableException(
                IgdbFailureKind.MissingKeys, MissingKeysMessage);
        string? format =
            CredentialCleaner.FormatProblem("Client ID IGDB", options.ClientId) ??
            CredentialCleaner.FormatProblem("Client Secret IGDB", options.ClientSecret);
        if (format is not null)
            throw new IgdbUnavailableException(
                IgdbFailureKind.InvalidFormat,
                format + " Corrige la saisie dans Paramètres → Clés API.");
    }

    private async Task<HttpResponseMessage> SendClassifiedAsync(
        Func<Task<HttpResponseMessage>> send,
        string service,
        CancellationToken cancellationToken)
    {
        try
        {
            return await send().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IgdbUnavailableException(
                IgdbFailureKind.Network,
                $"Délai dépassé en contactant {service}.",
                stage: service);
        }
        catch (HttpRequestException ex)
        {
            throw new IgdbUnavailableException(
                IgdbFailureKind.Network,
                $"Pas de connexion vers {service} : {ex.Message}", ex,
                stage: service);
        }
    }

    private async Task<string> PostGamesAsync(string body, CancellationToken cancellationToken)
    {
        IgdbOptions options = Options;
        string token = await GetAccessTokenAsync(options, cancellationToken)
            .ConfigureAwait(false);
        await ThrottleAsync(cancellationToken).ConfigureAwait(false);
        using var request = new HttpRequestMessage(HttpMethod.Post, GamesUrl);
        request.Headers.Add("Client-ID", options.ClientId);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new StringContent(body, Encoding.UTF8, "text/plain");
        using var response = await SendClassifiedAsync(
            () => _http.SendAsync(request, cancellationToken),
            "IGDB (API)", cancellationToken).ConfigureAwait(false);
        string payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var kind = ClassifyStatus((int)response.StatusCode, tokenEndpoint: false);
            if (kind == IgdbFailureKind.IgdbApiRejected)
                _accessToken = null;
            string? detail = SanitizeServerMessage(
                payload, options.ClientId, options.ClientSecret, token);
            throw new IgdbUnavailableException(kind,
                $"IGDB (API) a répondu HTTP {(int)response.StatusCode}" +
                (detail is null ? "." : $" : {detail}"),
                httpStatus: (int)response.StatusCode, stage: "IGDB (API)");
        }
        return payload;
    }

    private async Task<string> GetAccessTokenAsync(
        IgdbOptions options, CancellationToken cancellationToken)
    {
        string fingerprint = options.ClientId + "\n" + options.ClientSecret;
        if (_accessToken is not null && _tokenFingerprint == fingerprint &&
            DateTimeOffset.UtcNow < _tokenExpiresAt.AddMinutes(-1))
            return _accessToken;
        await _tokenGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_accessToken is not null && _tokenFingerprint == fingerprint &&
                DateTimeOffset.UtcNow < _tokenExpiresAt.AddMinutes(-1))
                return _accessToken;
            await ThrottleAsync(cancellationToken).ConfigureAwait(false);
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = options.ClientId!,
                ["client_secret"] = options.ClientSecret!,
                ["grant_type"] = "client_credentials"
            });
            using var response = await SendClassifiedAsync(
                () => _http.PostAsync(TokenUrl, content, cancellationToken),
                "Twitch (jeton)", cancellationToken).ConfigureAwait(false);
            string payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                string? detail = SanitizeServerMessage(
                    payload, options.ClientId, options.ClientSecret);
                throw new IgdbUnavailableException(
                    ClassifyStatus((int)response.StatusCode, tokenEndpoint: true),
                    $"Twitch (jeton) a refusé l'authentification " +
                    $"(HTTP {(int)response.StatusCode})" +
                    (detail is null ? "." : $" : {detail}"),
                    httpStatus: (int)response.StatusCode,
                    stage: "Twitch (jeton)");
            }
            using var doc = JsonDocument.Parse(payload);
            _accessToken = doc.RootElement.GetProperty("access_token").GetString()
                ?? throw new InvalidOperationException("Réponse Twitch sans jeton d'accès.");
            long expires = doc.RootElement.TryGetProperty("expires_in", out var e) ? e.GetInt64() : 3600;
            _tokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expires);
            _tokenFingerprint = fingerprint;
            return _accessToken;
        }
        finally { _tokenGate.Release(); }
    }

    internal static IReadOnlyList<GameEntry> ParseGames(string payload)
    {
        using var doc = JsonDocument.Parse(payload);
        var games = new List<GameEntry>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return games;
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            string? developer = null, publisher = null;
            if (item.TryGetProperty("involved_companies", out var companies) &&
                companies.ValueKind == JsonValueKind.Array)
            {
                foreach (var company in companies.EnumerateArray())
                {
                    string? companyName = company.TryGetProperty("company", out var c)
                        ? GetString(c, "name") : null;
                    if (companyName is null) continue;
                    if (developer is null && GetBool(company, "developer")) developer = companyName;
                    if (publisher is null && GetBool(company, "publisher")) publisher = companyName;
                }
            }
            DateTime? release = null;
            if (item.TryGetProperty("first_release_date", out var date) &&
                date.ValueKind == JsonValueKind.Number)
                release = DateTimeOffset.FromUnixTimeSeconds(date.GetInt64()).UtcDateTime;
            string? cover = item.TryGetProperty("cover", out var coverEl) ? GetString(coverEl, "url") : null;
            if (cover is not null)
            {
                if (cover.StartsWith("//", StringComparison.Ordinal)) cover = "https:" + cover;
                cover = cover.Replace("t_thumb", "t_cover_big", StringComparison.Ordinal);
            }
            games.Add(new GameEntry
            {
                Name = GetString(item, "name") ?? string.Empty,
                Description = GetString(item, "summary"),
                Developer = developer,
                Publisher = publisher ?? developer,
                Genres = GetNames(item, "genres"),
                ReleaseDate = release,
                ReleaseYear = release?.Year,
                CommunityRating = GetDouble(item, "rating") is { } r ? r / 20.0 : null,
                CommunityRatingCount = GetInt(item, "rating_count"),
                CoverImageUrl = cover,
                // Signaux convergents v0.8.3 : un jeu IGDB sans version PC
                // (Windhawk navigateur 2010) ne doit pas faire ajouter un
                // outil Windows homonyme sur le seul nom identique.
                IgdbPlatforms = GetNames(item, "platforms"),
                IgdbCategory = GetInt(item, "category"),
                WebsiteUrl = FirstWebsite(item),
                Platform = "IGDB",
                PlatformGameId = item.TryGetProperty("id", out var id)
                    ? id.GetRawText().Trim('"') : null,
                VerificationSource = "IGDB",
                MetadataLastUpdated = DateTime.UtcNow
            });
        }
        return games;
    }

    private static string? FirstWebsite(JsonElement item)
    {
        if (!item.TryGetProperty("websites", out var sites) || sites.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var site in sites.EnumerateArray())
        {
            string? url = GetString(site, "url");
            if (!string.IsNullOrWhiteSpace(url)) return url;
        }
        return null;
    }

    private static List<string> GetNames(JsonElement item, string property)
    {
        var names = new List<string>();
        if (item.TryGetProperty(property, out var array) && array.ValueKind == JsonValueKind.Array)
            foreach (var entry in array.EnumerateArray())
                if (GetString(entry, "name") is { } name) names.Add(name);
        return names;
    }

    private static string? GetString(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static bool GetBool(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    private static double? GetDouble(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble() : null;

    private static int? GetInt(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32() : null;

    internal static string NormalizeKey(string value) =>
        string.Join(' ', value.Trim().ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
}
