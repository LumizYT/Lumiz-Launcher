using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LumizLauncher.Core.Services;

/// <summary>
/// Vue admin des bugs signalés (v0.9.1, saveur Liam UNIQUEMENT :
/// ce fichier est exclu de la compilation publique par le csproj,
/// comme BugReportService est exclu du binaire Liam).
///
/// Lecture des rapports envoyés par la saveur publique (texte +
/// version, aucune info perso) via un endpoint admin authentifié
/// par token Bearer. Le token vient des user secrets
/// (BugAdmin:Token), l'endpoint des user secrets
/// (BugAdmin:Endpoint) ou du fichier local bug-admin.json
/// (endpoint seulement, jamais le token). Aucun secret dans le
/// code ni dans GitHub.
///
/// Garde-fou réseau : l'endpoint admin n'est accepté que sur
/// boucle locale ou Tailscale (IP 100.64.0.0/10, hôte .ts.net) —
/// jamais une adresse publique, pour l'instant. Le serveur
/// n'expose l'admin qu'en mode « admin » séparé, absent des
/// modes publics download/bugreport. Voir
/// docs/bug-report-contract.md.
/// </summary>
public sealed record BugAdminReport(
    [property: JsonPropertyName("reportId")] string ReportId,
    [property: JsonPropertyName("appVersion")] string AppVersion,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("submittedAtUtc")] string SubmittedAtUtc,
    [property: JsonPropertyName("receivedAtUtc")] string ReceivedAtUtc,
    [property: JsonPropertyName("status")] string Status);

public enum BugAdminOutcome
{
    Ok,
    NotConfigured,
    Unauthorized,
    Offline
}

public sealed record BugAdminResult(
    BugAdminOutcome Outcome,
    IReadOnlyList<BugAdminReport> Reports,
    string UserMessage);

public sealed class BugAdminService
{
    public const string ConfigFileName = "bug-admin.json";
    public const string StatusNew = "new";
    public const string StatusRead = "read";
    public const string StatusResolved = "resolved";

    private readonly string _dataDirectory;
    private readonly string? _endpoint;
    private readonly string? _token;
    private readonly HttpClient _http;

    public BugAdminService(
        string dataDirectory,
        string? endpoint,
        string? token,
        HttpMessageHandler? handler = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        _dataDirectory = dataDirectory;
        _endpoint = TryValidateAdminEndpoint(endpoint, out string? valid)
            ? valid : null;
        _token = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
        _http = handler is null
            ? new HttpClient { Timeout = TimeSpan.FromSeconds(10) }
            : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
    }

    public bool IsConfigured => _endpoint is not null && _token is not null;

    /// <summary>
    /// Endpoint effectif : user secrets d'abord, sinon fichier
    /// local bug-admin.json ({"endpoint":"http://localhost:…/launcher/admin/bug-reports"}).
    /// Le token ne vient JAMAIS du fichier local ni du code.
    /// </summary>
    public static string? ResolveEndpoint(
        string dataDirectory, string? configuredEndpoint)
    {
        if (TryValidateAdminEndpoint(configuredEndpoint, out string? fromSecrets))
            return fromSecrets;
        try
        {
            string path = Path.Combine(dataDirectory, ConfigFileName);
            if (File.Exists(path))
            {
                using var doc = JsonDocument.Parse(
                    File.ReadAllText(path, Encoding.UTF8));
                if (doc.RootElement.TryGetProperty("endpoint", out var value)
                    && value.ValueKind == JsonValueKind.String
                    && TryValidateAdminEndpoint(value.GetString(), out string? fromFile))
                    return fromFile;
            }
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        return null;
    }

    /// <summary>
    /// Admin = boucle locale ou Tailscale seulement, pour
    /// l'instant. HTTPS accepté sur ces hôtes, HTTP aussi
    /// (boucle locale / tailnet chiffré). Toute adresse publique
    /// ou LAN classique est refusée : l'admin ne doit jamais
    /// partir vers Internet par erreur de configuration.
    /// </summary>
    public static bool TryValidateAdminEndpoint(
        string? candidate, out string? endpoint)
    {
        endpoint = null;
        if (string.IsNullOrWhiteSpace(candidate)) return false;
        if (!Uri.TryCreate(candidate.Trim(), UriKind.Absolute, out Uri? uri))
            return false;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp
            && uri.Scheme != Uri.UriSchemeHttps)
            return false;
        bool allowed = uri.IsLoopback
            || uri.Host.EndsWith(".ts.net", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(uri.Host, out IPAddress? ip)
                && IsTailscaleAddress(ip));
        if (!allowed) return false;
        endpoint = uri.ToString().TrimEnd('/');
        return true;
    }

    private static bool IsTailscaleAddress(IPAddress ip)
    {
        byte[] b = ip.GetAddressBytes();
        // Tailscale CGNAT 100.64.0.0/10.
        return ip.AddressFamily == AddressFamily.InterNetwork
            && b.Length == 4 && b[0] == 100 && b[1] >= 64 && b[1] <= 127;
    }

    public async Task<BugAdminResult> FetchReportsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            return new BugAdminResult(BugAdminOutcome.NotConfigured, [],
                "Vue admin non connectée : configure BugAdmin:Endpoint " +
                "et BugAdmin:Token dans les user secrets (endpoint " +
                "boucle locale ou Tailscale seulement). Aucun rapport " +
                "n'est inventé en attendant.");
        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get, _endpoint + "?limit=100");
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", _token);
            request.Headers.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));
            using HttpResponseMessage response = await _http
                .SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized
                or HttpStatusCode.Forbidden)
                return new BugAdminResult(BugAdminOutcome.Unauthorized, [],
                    "Token admin refusé par le serveur. Vérifie " +
                    "BugAdmin:Token dans les user secrets.");
            if (!response.IsSuccessStatusCode)
                return new BugAdminResult(BugAdminOutcome.Offline, [],
                    $"Serveur admin injoignable (HTTP {(int)response.StatusCode}). " +
                    "Le serveur public n'est peut-être pas encore exposé.");
            string json = await response.Content
                .ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return new BugAdminResult(BugAdminOutcome.Ok,
                ParseReports(json), "");
        }
        catch (Exception ex) when (
            ex is HttpRequestException or TaskCanceledException
                or JsonException)
        {
            return new BugAdminResult(BugAdminOutcome.Offline, [],
                "Serveur admin injoignable pour le moment (hors ligne, " +
                "tunnel/Tailscale arrêté, ou serveur pas encore exposé).");
        }
    }

    /// <summary>
    /// Marquer lu / résolu : jamais de suppression définitive,
    /// le rapport reste côté serveur avec son nouveau statut.
    /// </summary>
    public async Task<bool> SetStatusAsync(
        string reportId, string status,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured
            || status is not (StatusRead or StatusResolved)
            || !Guid.TryParse(reportId, out Guid id))
            return false;
        try
        {
            using var content = new StringContent(
                JsonSerializer.Serialize(new { status }),
                Encoding.UTF8, "application/json");
            using var request = new HttpRequestMessage(
                HttpMethod.Patch, $"{_endpoint}/{id:D}")
            {
                Content = content
            };
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", _token);
            using HttpResponseMessage response = await _http
                .SendAsync(request, cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (
            ex is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// Parse la réponse serveur en ne gardant que les champs
    /// utiles : tout champ supplémentaire (hash source, etc.)
    /// est ignoré, jamais affiché.
    /// </summary>
    public static IReadOnlyList<BugAdminReport> ParseReports(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("reports", out var array)
            || array.ValueKind != JsonValueKind.Array)
            return [];
        var reports = new List<BugAdminReport>();
        foreach (JsonElement item in array.EnumerateArray())
        {
            string Get(string name) =>
                item.TryGetProperty(name, out var v)
                && v.ValueKind == JsonValueKind.String
                    ? v.GetString() ?? "" : "";
            string reportId = Get("reportId");
            string message = Get("message");
            if (reportId.Length == 0 || message.Length == 0) continue;
            string status = Get("status");
            reports.Add(new BugAdminReport(
                reportId, Get("appVersion"), message,
                Get("submittedAtUtc"), Get("receivedAtUtc"),
                status is StatusRead or StatusResolved ? status : StatusNew));
        }
        return reports;
    }
}
