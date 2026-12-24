using System.Net.Http;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services.Metadata;

public sealed record IgdbOptions(string? ClientId, string? ClientSecret)
{
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}

/// <summary>
/// IGDB injoignable avec cause exacte (v0.9.7) : clés absentes,
/// authentification refusée, réseau, limite ou serveur. Ce n'est
/// jamais une réponse sur le jeu : le candidat est conservé sans
/// décision et retenté au prochain scan.
/// </summary>
public sealed class IgdbUnavailableException : Exception
{
    public IgdbFailureKind Kind { get; }

    public IgdbUnavailableException(
        IgdbFailureKind kind, string message, Exception? inner = null)
        : base(message, inner) => Kind = kind;
}

/// <summary>
/// Client IGDB (Twitch OAuth client credentials). Les identifiants viennent
/// des user secrets (Igdb:ClientId / Igdb:ClientSecret), jamais du code.
/// Résultats mis en cache dans lumiz.db pour limiter les appels réseau.
/// </summary>
public sealed class IgdbApiService
{
    private const string TokenUrl = "https://id.twitch.tv/oauth2/token";
    private const string GamesUrl = "https://api.igdb.com/v4/games";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromDays(30);

    private readonly IgdbOptions _options;
    private readonly HttpClient _http;
    private readonly IMetadataCache _cache;
    private string? _accessToken;
    private DateTimeOffset _tokenExpiresAt = DateTimeOffset.MinValue;
    private readonly SemaphoreSlim _tokenGate = new(1, 1);

    // Limite IGDB : 4 requêtes/seconde. Toutes les requêtes réseau
    // (jeton Twitch compris) passent par cette porte, espacées d'au
    // moins 260 ms ; les réponses en cache ne comptent pas. Un scan
    // complet de toutes les applications reste donc sous la limite
    // sans jamais recevoir de 429 pour notre propre rythme.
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
    {
        _options = options;
        _http = http ?? new HttpClient();
        _cache = cache ?? new NullMetadataCache();
    }

    public bool IsConfigured => _options.IsConfigured;

    public static string MissingKeysMessage =>
        "Clés IGDB absentes : aucun jeu ne peut être reconnu. " +
        "Crée une application confidentielle sur dev.twitch.tv/console/apps, " +
        "puis, dans PowerShell, enregistre les deux clés (valeurs réelles " +
        "uniquement dans ton terminal, jamais dans un chat ni dans le code) :\n" +
        $"dotnet user-secrets set \"Igdb:ClientId\" \"TON_CLIENT_ID\" --id {LumizLauncher.Core.Services.AppIdentity.UserSecretsId}\n" +
        $"dotnet user-secrets set \"Igdb:ClientSecret\" \"TON_CLIENT_SECRET\" --id {LumizLauncher.Core.Services.AppIdentity.UserSecretsId}\n" +
        "Ferme ensuite complètement l'application (zone de notification " +
        "comprise), relance-la et refais un scan : les candidats sont " +
        "conservés, rien n'a été décidé sans IGDB.";

    /// <summary>Aide exacte selon la cause, affichée dans le bilan du scan.</summary>
    public static string HelpMessage(IgdbFailureKind kind) => kind switch
    {
        IgdbFailureKind.MissingKeys => MissingKeysMessage,
        IgdbFailureKind.AuthenticationRejected =>
            "Authentification Twitch/IGDB refusée : les clés enregistrées " +
            "sont invalides, expirées ou ne correspondent pas à la même " +
            "application Twitch. Vérifie l'application sur " +
            "dev.twitch.tv/console/apps (type confidentiel), régénère le " +
            "secret si besoin, puis réenregistre les deux clés :\n" +
            $"dotnet user-secrets set \"Igdb:ClientId\" \"TON_CLIENT_ID\" --id {LumizLauncher.Core.Services.AppIdentity.UserSecretsId}\n" +
            $"dotnet user-secrets set \"Igdb:ClientSecret\" \"TON_CLIENT_SECRET\" --id {LumizLauncher.Core.Services.AppIdentity.UserSecretsId}\n" +
            "Relance ensuite l'application et refais un scan : les " +
            "candidats sont conservés, rien n'a été décidé sans IGDB.",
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

    internal static IgdbFailureKind ClassifyStatus(int statusCode) =>
        statusCode switch
        {
            400 or 401 or 403 => IgdbFailureKind.AuthenticationRejected,
            429 => IgdbFailureKind.RateLimited,
            _ => IgdbFailureKind.ServerError
        };

    public async Task<IReadOnlyList<GameEntry>> SearchGamesAsync(
        string name, CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        // Clé re-versionnée en v0.8.4 : le cache négatif v0.8.3 est
        // invalidé une fois, les nouvelles sources et les noms corrigés
        // sont re-cherchés ; ensuite positif et négatif restent en cache.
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
        // Cache positif ET négatif : un « aucun résultat » (« [] ») est
        // conservé aussi, l'outil correspondant n'est jamais re-interrogé.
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
        if (!IsConfigured)
            throw new IgdbUnavailableException(
                IgdbFailureKind.MissingKeys, MissingKeysMessage);
    }

    /// <summary>
    /// Envoi réseau classifié : échec de connexion/timeout = Network
    /// (jamais confondu avec une auth refusée), annulation de
    /// l'utilisateur propagée telle quelle.
    /// </summary>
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
                $"Délai dépassé en contactant {service}.");
        }
        catch (HttpRequestException ex)
        {
            throw new IgdbUnavailableException(
                IgdbFailureKind.Network,
                $"Pas de connexion vers {service} : {ex.Message}", ex);
        }
    }

    private async Task<string> PostGamesAsync(string body, CancellationToken cancellationToken)
    {
        string token = await GetAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        await ThrottleAsync(cancellationToken).ConfigureAwait(false);
        using var request = new HttpRequestMessage(HttpMethod.Post, GamesUrl);
        request.Headers.Add("Client-ID", _options.ClientId);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new StringContent(body, Encoding.UTF8, "text/plain");
        using var response = await SendClassifiedAsync(
            () => _http.SendAsync(request, cancellationToken),
            "IGDB (api.igdb.com)", cancellationToken).ConfigureAwait(false);
        string payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var kind = ClassifyStatus((int)response.StatusCode);
            if (kind == IgdbFailureKind.AuthenticationRejected)
                _accessToken = null; // jeton refusé : ne pas le réutiliser
            throw new IgdbUnavailableException(kind,
                $"IGDB a répondu HTTP {(int)response.StatusCode}.");
        }
        return payload;
    }

    private async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        if (_accessToken is not null && DateTimeOffset.UtcNow < _tokenExpiresAt.AddMinutes(-1))
            return _accessToken;
        await _tokenGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_accessToken is not null && DateTimeOffset.UtcNow < _tokenExpiresAt.AddMinutes(-1))
                return _accessToken;
            await ThrottleAsync(cancellationToken).ConfigureAwait(false);
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = _options.ClientId!,
                ["client_secret"] = _options.ClientSecret!,
                ["grant_type"] = "client_credentials"
            });
            using var response = await SendClassifiedAsync(
                () => _http.PostAsync(TokenUrl, content, cancellationToken),
                "Twitch (id.twitch.tv)", cancellationToken).ConfigureAwait(false);
            string payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new IgdbUnavailableException(
                    ClassifyStatus((int)response.StatusCode),
                    $"Authentification Twitch/IGDB refusée (HTTP {(int)response.StatusCode}).");
            using var doc = JsonDocument.Parse(payload);
            _accessToken = doc.RootElement.GetProperty("access_token").GetString()
                ?? throw new InvalidOperationException("Réponse Twitch sans jeton d'accès.");
            long expires = doc.RootElement.TryGetProperty("expires_in", out var e) ? e.GetInt64() : 3600;
            _tokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expires);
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
