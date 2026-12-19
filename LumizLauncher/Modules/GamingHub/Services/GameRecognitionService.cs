using System.Net.Http;
using System.Globalization;
using System.Text;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services.Metadata;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>
/// Reconnaissance des applications installées : détection locale (registre,
/// chemins Steam/Epic/GOG) puis correspondance IGDB par similarité de nom
/// et d'éditeur. Les cas incertains demandent confirmation à l'utilisateur ;
/// les décisions sont stockées dans lumiz.db (game_decisions).
/// </summary>
public class GameRecognitionService : IGameRecognizer
{
    /// <summary>Vrai si les clés IGDB sont présentes (sinon aucune reconnaissance possible).</summary>
    public bool IsConfigured => _igdb.IsConfigured;

    Task<IReadOnlyList<(GameEntry Application, GameRecognitionResult Recognition)>>
        IGameRecognizer.RecognizeAsync(
            IReadOnlyList<GameEntry> applications,
            CancellationToken cancellationToken) =>
        RecognizeApplicationsAsync(applications, cancellationToken);

    private readonly IgdbApiService _igdb;
    private readonly SteamGridDbApiService? _steamGridDb;

    public GameRecognitionService(IgdbApiService igdb, SteamGridDbApiService? steamGridDb = null)
    {
        _igdb = igdb;
        _steamGridDb = steamGridDb;
    }

    public async Task<IReadOnlyList<(GameEntry Application, GameRecognitionResult Recognition)>>
        RecognizeApplicationsAsync(
            IReadOnlyList<GameEntry> applications,
            CancellationToken cancellationToken = default)
    {
        if (!_igdb.IsConfigured)
            throw new InvalidOperationException(IgdbApiService.MissingKeysMessage);

        var results = new List<(GameEntry, GameRecognitionResult)>();
        foreach (var application in applications)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? store = DetectStore(application);
            IReadOnlyList<GameEntry> candidates;
            try
            {
                candidates = await _igdb.SearchGamesAsync(application.Name, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                results.Add((application, new GameRecognitionResult
                {
                    Decision = GameRecognitionDecision.NeedsReview,
                    Confidence = 0,
                    Reason = $"IGDB injoignable pour « {application.Name} » : {ex.Message}"
                }));
                continue;
            }

            var ranked = candidates
                .Where(c => !string.IsNullOrWhiteSpace(c.Name))
                .Select(c => new GameMetadataMatch
                {
                    ApplicationId = application.Id,
                    Game = c,
                    NameSimilarity = NameSimilarity(application.Name, c.Name),
                    IsExactMatch = NormalizeName(application.Name) == NormalizeName(c.Name)
                })
                .OrderByDescending(m => m.NameSimilarity)
                .ThenByDescending(m => PublisherSimilarity(application.InstalledPublisher, m.Game.Publisher))
                .ToList();

            var best = ranked.FirstOrDefault();
            if (best is null || best.NameSimilarity < 0.45)
            {
                results.Add((application, new GameRecognitionResult
                {
                    Decision = GameRecognitionDecision.NeedsReview,
                    Confidence = 0,
                    Reason = "Aucune correspondance suffisamment fiable trouvée dans IGDB."
                }));
                continue;
            }

            double publisherSimilarity = PublisherSimilarity(
                application.InstalledPublisher, best.Game.Publisher);
            bool publisherCompatible = publisherSimilarity > 0;
            bool confirmed = best.IsExactMatch && (publisherCompatible || store is not null);
            var matched = MergeApplicationData(best.Game, application);
            if (store is not null && string.IsNullOrWhiteSpace(matched.Platform))
                matched.Platform = store;

            if (_steamGridDb is { IsConfigured: true })
            {
                try
                {
                    string? coverPath = await _steamGridDb
                        .DownloadCoverAsync(matched.Name, cancellationToken)
                        .ConfigureAwait(false);
                    if (coverPath is not null) matched.CoverImagePath = coverPath;
                }
                catch (HttpRequestException) { /* jaquette IGDB conservée en repli */ }
            }

            results.Add((application, new GameRecognitionResult
            {
                Decision = confirmed
                    ? GameRecognitionDecision.Game
                    : GameRecognitionDecision.NeedsReview,
                Confidence = best.IsExactMatch
                    ? confirmed ? 0.98 : 0.75
                    : best.NameSimilarity * 0.75,
                Reason = confirmed
                    ? store is not null
                        ? $"Nom identique dans IGDB et installation {store} détectée."
                        : "Nom identique et éditeur compatible avec IGDB."
                    : best.IsExactMatch
                        ? "Nom identique, mais éditeur insuffisant ou différent. Confirmation nécessaire."
                        : $"Correspondance approximative avec {best.Game.Name} ({best.NameSimilarity:P0}). Confirmation nécessaire.",
                MatchedGame = matched
            }));
        }
        return results;
    }

    /// <summary>Boutique déduite du chemin d'installation, ou null.</summary>
    internal static string? DetectStore(GameEntry application)
    {
        string path = (application.InstallPath + " " + application.ExecutablePath)
            .Replace('/', '\\').ToLowerInvariant();
        if (path.Contains("\\steamapps\\") || path.Contains("\\steam\\")) return "Steam";
        if (path.Contains("\\epic games\\") || path.Contains("\\epicgames\\")) return "Epic Games";
        if (path.Contains("\\gog games\\") || path.Contains("\\gog galaxy\\")) return "GOG";
        return null;
    }

    private static GameEntry MergeApplicationData(GameEntry metadata, GameEntry application)
    {
        metadata.Id = application.Id;
        metadata.ExecutablePath = application.ExecutablePath;
        metadata.InstallPath = application.InstallPath;
        metadata.ExecutableName = application.ExecutableName;
        metadata.IsInstalled = application.IsInstalled;
        metadata.InstalledPublisher = application.InstalledPublisher;
        metadata.InstalledDisplayVersion = application.InstalledDisplayVersion;
        return metadata;
    }

    internal static double NameSimilarity(string first, string second)
    {
        string a = NormalizeName(first), b = NormalizeName(second);
        if (a.Length == 0 || b.Length == 0) return 0;
        if (a == b) return 1;
        int distance = Levenshtein(a, b);
        double ratio = 1.0 - (double)distance / Math.Max(a.Length, b.Length);
        var tokensA = a.Split(' ').ToHashSet();
        var tokensB = b.Split(' ').ToHashSet();
        double jaccard = (double)tokensA.Intersect(tokensB).Count() /
            Math.Max(1, tokensA.Union(tokensB).Count());
        return Math.Max(ratio, jaccard);
    }

    private static int Levenshtein(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) previous[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(
                    Math.Min(current[j - 1] + 1, previous[j] + 1),
                    previous[j - 1] + cost);
            }
            (previous, current) = (current, previous);
        }
        return previous[b.Length];
    }

    internal static double PublisherSimilarity(string? installedPublisher, string? databasePublisher)
    {
        var first = MeaningfulTokens(installedPublisher ?? string.Empty);
        var second = MeaningfulTokens(databasePublisher ?? string.Empty);
        if (first.Count == 0 || second.Count == 0) return 0;
        return (double)first.Intersect(second).Count() / Math.Max(first.Count, second.Count);
    }

    private static HashSet<string> MeaningfulTokens(string value)
    {
        var ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "pte", "ltd", "limited", "inc", "llc", "corporation", "corp",
            "company", "studio", "studios", "games", "game", "entertainment"
        };
        return NormalizeName(value)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 3 && !ignored.Contains(t))
            .ToHashSet();
    }

    internal static string NormalizeName(string name)
    {
        string normalized = name.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder();
        foreach (char character in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
                continue;
            builder.Append(char.IsLetterOrDigit(character)
                ? char.ToLowerInvariant(character) : ' ');
        }
        return string.Join(' ', builder.ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
