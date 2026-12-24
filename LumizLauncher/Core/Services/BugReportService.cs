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
/// Rapport de bug de la saveur publique (v0.9.0). Contrat complet :
/// docs/bug-report-contract.md.
///
/// Vie privée, par construction : le payload ne contient QUE le
/// texte saisi par l'utilisateur, la version de l'app, la saveur,
/// un identifiant aléatoire du rapport (idempotence) et l'horodatage
/// d'envoi. Aucun nom d'utilisateur, nom de machine, chemin, log,
/// liste de jeux ou identifiant d'installation n'est lu ni envoyé.
///
/// Envoi HTTPS vers un endpoint configurable (jamais d'adresse
/// privée codée en dur) ; hors ligne ou endpoint non configuré, le
/// rapport est mis en file locale et réessayé au démarrage suivant.
/// Rate-limit côté client : 1 envoi par minute, 5 par jour maximum.
/// Logique pure (HttpMessageHandler injectable), testable hors Windows.
/// </summary>
public sealed record BugReportPayload(
    [property: JsonPropertyName("schemaVersion")] int SchemaVersion,
    [property: JsonPropertyName("reportId")] string ReportId,
    [property: JsonPropertyName("appVersion")] string AppVersion,
    [property: JsonPropertyName("flavor")] string Flavor,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("submittedAtUtc")] string SubmittedAtUtc);

public enum BugReportOutcome
{
    Sent,
    QueuedOffline,
    QueuedNotConfigured,
    RateLimited
}

public sealed record BugReportResult(
    BugReportOutcome Outcome, string ReportId, string UserMessage);

public sealed class BugReportService
{
    public const int CurrentSchemaVersion = 1;
    public const int MaxMessageLength = 4000;
    public const string QueueFolderName = "BugReports";
    public const string ConfigFileName = "bug-report.json";

    /// <summary>
    /// Placeholder neutre tant que le serveur public n'existe pas :
    /// domaine .invalid (RFC 2606), aucun envoi réel possible, les
    /// rapports restent en file locale. À remplacer au build par
    /// -p:LauncherBugReportEndpoint=https://… ou par le fichier de
    /// configuration bug-report.json dans le dossier de données.
    /// </summary>
    public const string DefaultEndpoint =
        "https://example.invalid/launcher/bug-reports";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    private readonly string _dataDirectory;
    private readonly string _appVersion;
    private readonly HttpClient _http;
    private readonly Func<DateTimeOffset> _clock;

    public BugReportService(
        string dataDirectory,
        string appVersion,
        HttpMessageHandler? handler = null,
        Func<DateTimeOffset>? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(appVersion);
        _dataDirectory = dataDirectory;
        _appVersion = appVersion;
        _http = handler is null
            ? new HttpClient { Timeout = TimeSpan.FromSeconds(10) }
            : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    private string QueueDirectory =>
        Path.Combine(_dataDirectory, QueueFolderName);

    private string RateLimitStatePath =>
        Path.Combine(QueueDirectory, "rate-limit.json");

    /// <summary>Valide le texte utilisateur (non vide, borné).</summary>
    public static string? TryNormalizeMessage(string? message, out string? error)
    {
        error = null;
        string text = (message ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            error = "Décris le bug en quelques mots avant d'envoyer.";
            return null;
        }
        if (text.Length > MaxMessageLength)
        {
            error = $"Message trop long ({MaxMessageLength} caractères maximum).";
            return null;
        }
        return text;
    }

    /// <summary>
    /// Construit le payload minimal. Ne lit rien d'autre que le texte
    /// fourni et la version : c'est le garde-fou vie privée du contrat.
    /// </summary>
    public BugReportPayload BuildPayload(string message)
    {
        string? text = TryNormalizeMessage(message, out string? error);
        if (text is null) throw new ArgumentException(error, nameof(message));
        return new BugReportPayload(
            CurrentSchemaVersion,
            Guid.NewGuid().ToString("D"),
            _appVersion,
            "public",
            text,
            _clock().ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"));
    }

    public static string SerializePayload(BugReportPayload payload) =>
        JsonSerializer.Serialize(payload, JsonOptions);

    /// <summary>
    /// Endpoint effectif : fichier de configuration local
    /// (bug-report.json : {"endpoint":"https://…"}) prioritaire,
    /// sinon valeur embarquée au build, sinon placeholder neutre.
    /// Un endpoint invalide est ignoré (placeholder), jamais suivi.
    /// </summary>
    public string ResolveEndpoint(string? embeddedEndpoint = null)
    {
        try
        {
            string configPath = Path.Combine(_dataDirectory, ConfigFileName);
            if (File.Exists(configPath))
            {
                using var doc = JsonDocument.Parse(
                    File.ReadAllText(configPath, Encoding.UTF8));
                if (doc.RootElement.TryGetProperty("endpoint", out var value)
                    && value.ValueKind == JsonValueKind.String
                    && TryValidateEndpoint(value.GetString(), out string? fromFile))
                    return fromFile!;
            }
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Configuration illisible : repli sur la valeur embarquée.
        }
        return TryValidateEndpoint(embeddedEndpoint, out string? embedded)
            ? embedded!
            : DefaultEndpoint;
    }

    /// <summary>
    /// HTTPS obligatoire, aucun identifiant dans l'URL, aucune
    /// adresse IP privée/loopback/link-local (le serveur public ne
    /// doit jamais pointer vers un réseau local). Seule exception :
    /// http://localhost pour le développement du serveur.
    /// </summary>
    public static bool TryValidateEndpoint(string? candidate, out string? endpoint)
    {
        endpoint = null;
        if (string.IsNullOrWhiteSpace(candidate)) return false;
        if (!Uri.TryCreate(candidate.Trim(), UriKind.Absolute, out Uri? uri))
            return false;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return false;
        bool localhostDev = uri.IsLoopback &&
            string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase);
        if (uri.Scheme == Uri.UriSchemeHttp && localhostDev)
        {
            endpoint = uri.ToString();
            return true;
        }
        if (uri.Scheme != Uri.UriSchemeHttps) return false;
        if (uri.IsLoopback) return false;
        if (IPAddress.TryParse(uri.Host, out IPAddress? ip) && IsPrivateOrLocal(ip))
            return false;
        if (uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(uri.Host, "example.invalid",
                    StringComparison.OrdinalIgnoreCase))
            return false;
        endpoint = uri.ToString();
        return true;
    }

    private static bool IsPrivateOrLocal(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        byte[] b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork && b.Length == 4)
        {
            return b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254)
                || b[0] == 0;
        }
        return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal
            || (b.Length == 16 && (b[0] & 0xFE) == 0xFC);
    }

    public static bool IsPlaceholderEndpoint(string endpoint) =>
        string.Equals(endpoint, DefaultEndpoint, StringComparison.OrdinalIgnoreCase);

    // ---- Rate-limit client persistant (1/min, 5/jour) ----

    private sealed record RateState(List<string> SentAtUtc);

    private List<DateTimeOffset> LoadSentHistory()
    {
        try
        {
            if (File.Exists(RateLimitStatePath))
            {
                var state = JsonSerializer.Deserialize<RateState>(
                    File.ReadAllText(RateLimitStatePath, Encoding.UTF8));
                if (state?.SentAtUtc is not null)
                    return state.SentAtUtc
                        .Select(s => DateTimeOffset.TryParse(s, out var v)
                            ? v : (DateTimeOffset?)null)
                        .Where(v => v is not null)
                        .Select(v => v!.Value)
                        .ToList();
            }
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        return [];
    }

    private void RecordSent(DateTimeOffset now)
    {
        Directory.CreateDirectory(QueueDirectory);
        var history = LoadSentHistory()
            .Where(t => now - t < TimeSpan.FromDays(2)).ToList();
        history.Add(now);
        File.WriteAllText(RateLimitStatePath,
            JsonSerializer.Serialize(new RateState(
                history.Select(t => t.ToString("o")).ToList())),
            Encoding.UTF8);
    }

    /// <summary>Null si l'envoi est autorisé, sinon raison en français.</summary>
    public string? RateLimitBlockReason()
    {
        DateTimeOffset now = _clock();
        var history = LoadSentHistory();
        if (history.Any(t => now - t < TimeSpan.FromMinutes(1)))
            return "Un rapport vient d'être envoyé : réessaie dans une minute.";
        if (history.Count(t => now - t < TimeSpan.FromDays(1)) >= 5)
            return "Limite de 5 rapports par jour atteinte : réessaie demain.";
        return null;
    }

    // ---- File locale ----

    private string QueuePathFor(string reportId) =>
        Path.Combine(QueueDirectory, reportId + ".json");

    public void Enqueue(BugReportPayload payload)
    {
        Directory.CreateDirectory(QueueDirectory);
        string path = QueuePathFor(payload.ReportId);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, SerializePayload(payload), Encoding.UTF8);
        File.Move(temp, path, overwrite: true);
    }

    public int QueuedCount =>
        Directory.Exists(QueueDirectory)
            ? Directory.GetFiles(QueueDirectory, "*.json")
                .Count(p => !p.EndsWith("rate-limit.json",
                    StringComparison.OrdinalIgnoreCase))
            : 0;

    /// <summary>
    /// Envoie un rapport : file locale d'abord (aucune perte si le
    /// processus meurt pendant l'envoi), puis tentative HTTPS
    /// immédiate si l'endpoint est configuré et le rate-limit le
    /// permet. Le fichier de file n'est retiré qu'après un 2xx.
    /// </summary>
    public async Task<BugReportResult> SubmitAsync(
        string message, string? embeddedEndpoint = null,
        CancellationToken cancellationToken = default)
    {
        BugReportPayload payload = BuildPayload(message);
        Enqueue(payload);

        string endpoint = ResolveEndpoint(embeddedEndpoint);
        if (IsPlaceholderEndpoint(endpoint))
            return new BugReportResult(
                BugReportOutcome.QueuedNotConfigured, payload.ReportId,
                "Rapport enregistré sur cet ordinateur. Le serveur de " +
                "rapports n'est pas encore configuré : il partira " +
                "automatiquement dès qu'il le sera.");
        if (RateLimitBlockReason() is string reason)
            return new BugReportResult(
                BugReportOutcome.RateLimited, payload.ReportId,
                reason + " Ton rapport est conservé et partira ensuite.");

        bool sent = await TrySendQueuedAsync(
            payload, endpoint, cancellationToken).ConfigureAwait(false);
        return sent
            ? new BugReportResult(BugReportOutcome.Sent, payload.ReportId,
                "Merci ! Ton rapport a été envoyé.")
            : new BugReportResult(BugReportOutcome.QueuedOffline,
                payload.ReportId,
                "Pas de connexion pour le moment : ton rapport est " +
                "conservé sur cet ordinateur et partira au prochain " +
                "démarrage avec une connexion.");
    }

    /// <summary>
    /// Réessaie la file (démarrage de l'app, saveur publique) dans le
    /// respect du rate-limit. Retourne le nombre de rapports envoyés.
    /// </summary>
    public async Task<int> FlushQueueAsync(
        string? embeddedEndpoint = null,
        CancellationToken cancellationToken = default)
    {
        string endpoint = ResolveEndpoint(embeddedEndpoint);
        if (IsPlaceholderEndpoint(endpoint) || !Directory.Exists(QueueDirectory))
            return 0;
        int sent = 0;
        foreach (string path in Directory
                     .GetFiles(QueueDirectory, "*.json")
                     .Where(p => !p.EndsWith("rate-limit.json",
                         StringComparison.OrdinalIgnoreCase))
                     .OrderBy(p => p, StringComparer.Ordinal))
        {
            if (RateLimitBlockReason() is not null) break;
            BugReportPayload? payload;
            try
            {
                payload = JsonSerializer.Deserialize<BugReportPayload>(
                    await File.ReadAllTextAsync(path, Encoding.UTF8,
                        cancellationToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (
                ex is IOException or JsonException or UnauthorizedAccessException)
            {
                continue; // fichier illisible : conservé, jamais bloquant
            }
            if (payload is null) continue;
            if (!await TrySendQueuedAsync(payload, endpoint, cancellationToken)
                    .ConfigureAwait(false))
                break; // hors ligne / serveur en erreur : on réessaiera
            sent++;
        }
        return sent;
    }

    private async Task<bool> TrySendQueuedAsync(
        BugReportPayload payload, string endpoint,
        CancellationToken cancellationToken)
    {
        try
        {
            using var content = new StringContent(
                SerializePayload(payload), Encoding.UTF8, "application/json");
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = content
            };
            request.Headers.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));
            // Idempotence côté serveur : même reportId = même rapport.
            request.Headers.TryAddWithoutValidation(
                "Idempotency-Key", payload.ReportId);
            using HttpResponseMessage response = await _http
                .SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return false;
            RecordSent(_clock());
            string queued = QueuePathFor(payload.ReportId);
            if (File.Exists(queued)) File.Delete(queued);
            return true;
        }
        catch (Exception ex) when (
            ex is HttpRequestException or TaskCanceledException
                or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
