using System.Net.Http;
using System.Globalization;
using System.Text;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services.Metadata;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>
/// Reconnaissance des applications installées (règle de Liam, v0.8.2,
/// premier test IGDB réel le 23/12 : 65 « À vérifier » dont 7-Zip,
/// Android Studio, 3uTools, et Steam ajouté comme jeu) :
/// chaque application installée est cherchée dans IGDB par son nom ;
/// correspondance certaine = ajout automatique ; IGDB ne trouve rien
/// = skip silencieux, aucune question ; doute réel seulement =
/// « À vérifier » ; lanceurs/plateformes (Steam, Epic…) exclus avant
/// toute requête ; IGDB injoignable = aucune décision, on retentera.
/// Les décisions sont stockées dans lumiz.db (game_decisions) et les
/// réponses IGDB, positives comme négatives, en cache (metadata_cache).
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

    /// <summary>Similarité minimale pour qu'un doute soit réel (en dessous : IGDB n'a rien trouvé, skip).</summary>
    internal const double DoubtSimilarityThreshold = 0.70;

    public async Task<IReadOnlyList<(GameEntry Application, GameRecognitionResult Recognition)>>
        RecognizeApplicationsAsync(
            IReadOnlyList<GameEntry> applications,
            CancellationToken cancellationToken = default,
            IProgress<string>? progress = null)
    {
        if (!_igdb.IsConfigured)
            throw new InvalidOperationException(IgdbApiService.MissingKeysMessage);

        var results = new List<(GameEntry, GameRecognitionResult)>();
        int inspected = 0;
        foreach (var application in applications)
        {
            cancellationToken.ThrowIfCancellationRequested();
            inspected++;
            progress?.Report(
                $"Analyse IGDB {inspected}/{applications.Count} : {application.Name}");

            // Lanceur/plateforme : jamais un jeu, aucune requête IGDB.
            if (PlatformLauncherRules.IsPlatformLauncher(application))
            {
                results.Add((application, new GameRecognitionResult
                {
                    Decision = GameRecognitionDecision.NotGame,
                    Confidence = 0.99,
                    Reason = "Lanceur/plateforme de jeux : pas un jeu, ignoré sans question."
                }));
                continue;
            }

            string? store = DetectStore(application);
            string searchName = CleanSearchName(application.Name);
            IReadOnlyList<GameEntry> candidates;
            try
            {
                candidates = await _igdb.SearchGamesAsync(searchName, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                // IGDB injoignable n'est pas une réponse : rien n'est
                // enregistré, aucune question, prochain scan retentera.
                results.Add((application, new GameRecognitionResult
                {
                    Decision = GameRecognitionDecision.Unavailable,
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
                    NameSimilarity = NameSimilarity(searchName, c.Name),
                    IsExactMatch = NormalizeName(searchName) == NormalizeName(c.Name)
                })
                .OrderByDescending(m => m.NameSimilarity)
                .ThenByDescending(m => PublisherSimilarity(application.InstalledPublisher, m.Game.Publisher))
                .ToList();

            var best = ranked.FirstOrDefault();
            // IGDB ne trouve rien de ressemblant : skip silencieux.
            // C'est le cas des outils (7-Zip, Android Studio, 3uTools…) :
            // aucune question ne doit être posée pour eux.
            if (best is null || best.NameSimilarity < DoubtSimilarityThreshold)
            {
                results.Add((application, new GameRecognitionResult
                {
                    Decision = GameRecognitionDecision.NotGame,
                    Confidence = 0.9,
                    Reason = "Aucun jeu correspondant dans IGDB : ignoré sans question."
                }));
                continue;
            }

            double publisherSimilarity = PublisherSimilarity(
                application.InstalledPublisher, best.Game.Publisher);
            bool publisherCompatible = publisherSimilarity > 0;
            bool publisherUnknown =
                MeaningfulTokens(application.InstalledPublisher ?? string.Empty).Count == 0 ||
                MeaningfulTokens(best.Game.Publisher ?? string.Empty).Count == 0;
            // Certain : nom identique et rien ne contredit (éditeur
            // compatible ou inconnu, ou installation boutique détectée).
            // Doute réel : nom identique mais éditeurs connus et
            // différents, ou nom seulement approchant.
            bool confirmed = best.IsExactMatch &&
                (publisherCompatible || publisherUnknown || store is not null);
            var matched = MergeApplicationData(best.Game, application);
            if (store is not null && string.IsNullOrWhiteSpace(matched.Platform))
                matched.Platform = store;

            if (confirmed && _steamGridDb is { IsConfigured: true })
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
                        : "Nom identique dans IGDB, éditeur compatible ou inconnu."
                    : best.IsExactMatch
                        ? "Nom identique dans IGDB, mais éditeur différent. Confirmation nécessaire."
                        : $"Correspondance approximative avec {best.Game.Name} ({best.NameSimilarity:P0}). Confirmation nécessaire.",
                MatchedGame = matched
            }));
        }
        return results;
    }

    /// <summary>
    /// Nom cherché dans IGDB : le DisplayName registre porte souvent une
    /// version ou une architecture (« 7-Zip 26.06 (x64) », « Jeu 1.2.3 »)
    /// qui empêche la correspondance exacte. On retire ces suffixes,
    /// jamais un mot du titre.
    /// </summary>
    internal static string CleanSearchName(string name)
    {
        string cleaned = System.Text.RegularExpressions.Regex.Replace(
            name.Trim(),
            @"\s*\((x64|x86|64-bit|32-bit|win64|win32)\)\s*$",
            string.Empty,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        cleaned = System.Text.RegularExpressions.Regex.Replace(
            cleaned,
            @"\s+v?\d+(\.\d+){1,3}\s*$",
            string.Empty,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return string.IsNullOrWhiteSpace(cleaned) ? name.Trim() : cleaned.Trim();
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
        double similarity = Math.Max(ratio, jaccard);
        // Titre complet contenu dans l'autre (« Jeu Mystere » dans
        // « Jeu Mystere Deluxe ») : doute réel, pas un skip. Exige au
        // moins deux mots pour ne pas douter sur un mot générique.
        if (Math.Min(tokensA.Count, tokensB.Count) >= 2 &&
            (tokensA.IsSubsetOf(tokensB) || tokensB.IsSubsetOf(tokensA)))
            similarity = Math.Max(similarity, 0.85);
        return similarity;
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
