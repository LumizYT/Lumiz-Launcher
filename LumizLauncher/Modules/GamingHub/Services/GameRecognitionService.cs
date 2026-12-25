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
    private readonly CoverCacheService? _covers;

    public GameRecognitionService(
        IgdbApiService igdb,
        SteamGridDbApiService? steamGridDb = null,
        CoverCacheService? covers = null)
    {
        _igdb = igdb;
        _steamGridDb = steamGridDb;
        _covers = covers;
    }

    /// <summary>
    /// Répare les jaquettes manquantes des jeux déjà en bibliothèque
    /// (Genshin Impact carte noire en v0.8.2) : IGDB d'abord, repli
    /// SteamGridDB, placeholder propre si aucune source. Retourne le
    /// nombre de jaquettes récupérées.
    /// </summary>
    public async Task<int> RepairMissingCoversAsync(
        GameLibraryService library,
        CancellationToken cancellationToken = default,
        int maxRepairs = int.MaxValue)
    {
        if (_covers is null)
            return 0;
        int repaired = 0;
        int attempted = 0;
        foreach (var game in library.Data.Games.ToList())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.IsNullOrWhiteSpace(game.CoverImagePath) &&
                System.IO.File.Exists(game.CoverImagePath))
                continue;
            if (attempted >= maxRepairs) break;
            attempted++;
            string? path = await _covers.EnsureCoverAsync(game, cancellationToken)
                .ConfigureAwait(false);
            if (path is null)
                continue;
            game.CoverImagePath = path;
            library.UpdateGame(game);
            repaired++;
        }
        return repaired;
    }

    /// <summary>
    /// Enrichissement d'un ajout manuel (v0.8.4) : cherche le nom
    /// dans IGDB et fusionne jaquette/métadonnées dans le candidat
    /// de Liam, sans jamais changer son chemin lançable ni son nom
    /// choisi. Aucun résultat ou IGDB injoignable : candidat inchangé,
    /// l'ajout manuel reste possible (placeholder propre).
    /// </summary>
    public async Task<GameEntry> EnrichManualCandidateAsync(
        GameEntry candidate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (!_igdb.IsConfigured)
            return candidate;
        IReadOnlyList<GameEntry> candidates;
        try
        {
            candidates = await _igdb
                .SearchGamesAsync(CleanSearchName(candidate.Name), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (IgdbUnavailableException)
        {
            return candidate;
        }
        var best = candidates
            .Where(c => !string.IsNullOrWhiteSpace(c.Name))
            .OrderByDescending(c => NameSimilarity(
                CleanSearchName(candidate.Name), c.Name))
            .FirstOrDefault();
        if (best is null ||
            NameSimilarity(CleanSearchName(candidate.Name), best.Name) <
                DoubtSimilarityThreshold)
            return candidate;

        string chosenName = candidate.Name;
        var merged = MergeApplicationData(best, candidate);
        merged.Name = chosenName;
        merged.IsManuallyAdded = true;
        if (_covers is not null)
        {
            string? coverPath = await _covers
                .EnsureCoverAsync(merged, cancellationToken)
                .ConfigureAwait(false);
            if (coverPath is not null) merged.CoverImagePath = coverPath;
        }
        return merged;
    }

    /// <summary>Similarité minimale pour qu'un doute soit réel (en dessous : IGDB n'a rien trouvé, skip).</summary>
    internal const double DoubtSimilarityThreshold = 0.70;

    public async Task<IReadOnlyList<(GameEntry Application, GameRecognitionResult Recognition)>>
        RecognizeApplicationsAsync(
            IReadOnlyList<GameEntry> applications,
            CancellationToken cancellationToken = default,
            IProgress<string>? progress = null)
    {
        // Clés absentes ou IGDB injoignable (v0.9.7) : plus d'exception
        // globale ni 173 appels voués au même échec. Le premier échec
        // fixe la cause exacte ; les candidats restants sont marqués
        // Unavailable sans nouvel appel, conservés sans décision,
        // retentés au prochain scan. Lanceurs/outils restent skippés
        // sans IGDB comme avant.
        IgdbUnavailableException? igdbFailure = _igdb.IsConfigured
            ? null
            : new IgdbUnavailableException(
                IgdbFailureKind.MissingKeys, IgdbApiService.MissingKeysMessage);

        var results = new List<(GameEntry, GameRecognitionResult)>();
        int inspected = 0;
        foreach (var application in applications)
        {
            cancellationToken.ThrowIfCancellationRequested();
            inspected++;
            progress?.Report(
                $"Analyse IGDB {inspected}/{applications.Count} : {application.Name}");

            // L'application elle-même (v0.9.9) : jamais un jeu,
            // aucune requête IGDB, skip silencieux.
            if (SelfApplicationRules.IsSelfApplication(application))
            {
                results.Add((application, new GameRecognitionResult
                {
                    Decision = GameRecognitionDecision.NotGame,
                    Confidence = 0.99,
                    Reason = "C'est cette application elle-même : pas un jeu, ignorée sans question."
                }));
                continue;
            }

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

            // Signal « pas un jeu » établi (v0.8.3 : Photos application
            // Windows, Windhawk outil barre des tâches ajoutés sur le
            // seul nom identique) : skip silencieux, aucune requête.
            if (NonGameSignalRules.IsEstablishedNonGame(application))
            {
                results.Add((application, new GameRecognitionResult
                {
                    Decision = GameRecognitionDecision.NotGame,
                    Confidence = 0.99,
                    Reason = "Application système ou outil établi : pas un jeu, ignoré sans question."
                }));
                continue;
            }

            string? store = DetectStore(application);
            string searchName = CleanSearchName(application.Name);
            if (igdbFailure is not null)
            {
                results.Add((application, UnavailableResult(application, igdbFailure)));
                continue;
            }
            IReadOnlyList<GameEntry> candidates;
            try
            {
                candidates = await _igdb.SearchGamesAsync(searchName, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (IgdbUnavailableException ex)
            {
                // IGDB injoignable n'est pas une réponse : rien n'est
                // enregistré, aucune question, prochain scan retentera.
                // Court-circuit : même cause pour la suite du scan,
                // aucun nouvel appel réseau voué au même échec.
                igdbFailure = ex;
                results.Add((application, UnavailableResult(application, ex)));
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
            // IGDB ne trouve rien de ressemblant : skip silencieux,
            // sauf bibliothèque de boutique établie (Steam/Epic/GOG/
            // Riot/EA/Ubisoft/Battle.net/Rockstar/Amazon/itch/HoYoPlay/
            // Xbox) : y être installé suffit, le jeu peut être absent
            // du catalogue IGDB. Microsoft Store et dossiers exclus.
            if (best is null || best.NameSimilarity < DoubtSimilarityThreshold)
            {
                if (NonGameSignalRules.IsEstablishedStoreSource(
                        application.DiscoverySource))
                {
                    var storeGame = MergeApplicationData(
                        new GameEntry { Name = application.Name }, application);
                    storeGame.Platform = application.DiscoverySource;
                    results.Add((application, new GameRecognitionResult
                    {
                        Decision = GameRecognitionDecision.Game,
                        Confidence = 0.96,
                        Reason = $"Bibliothèque {application.DiscoverySource} établie : " +
                                 "ajouté même sans correspondance IGDB.",
                        MatchedGame = storeGame
                    }));
                }
                else
                {
                    results.Add((application, new GameRecognitionResult
                    {
                        Decision = GameRecognitionDecision.NotGame,
                        Confidence = 0.9,
                        Reason = "Aucun jeu correspondant dans IGDB : ignoré sans question."
                    }));
                }
                continue;
            }

            double publisherSimilarity = PublisherSimilarity(
                application.InstalledPublisher, best.Game.Publisher);
            bool publisherCompatible = publisherSimilarity > 0;
            bool publisherContradictory =
                MeaningfulTokens(application.InstalledPublisher ?? string.Empty).Count > 0 &&
                MeaningfulTokens(best.Game.Publisher ?? string.Empty).Count > 0 &&
                !publisherCompatible;

            // Signaux convergents (v0.8.3) : le nom identique seul ne
            // suffit plus quand l'éditeur est inconnu — c'est exactement
            // ce qui a ajouté Photos et Windhawk en v0.8.2. Certain =
            // nom identique + au moins un signal : éditeur compatible,
            // bibliothèque boutique / dossier de jeux, ou jeu IGDB
            // existant sur PC au nom distinctif. Éditeur contradictoire
            // = jamais certain.
            bool trustedSource = store is not null ||
                NonGameSignalRules.IsTrustedGameSource(application.DiscoverySource);
            bool gameFolder = NonGameSignalRules.HasGameFolderSignal(application);
            bool pcPlatform = best.Game.IgdbPlatforms.Any(p =>
                p.Contains("PC", StringComparison.OrdinalIgnoreCase) ||
                p.Contains("Windows", StringComparison.OrdinalIgnoreCase));
            bool platformsKnown = best.Game.IgdbPlatforms.Count > 0;
            bool distinctiveName = IsDistinctiveName(searchName);
            bool convergingSignal = publisherCompatible || trustedSource ||
                gameFolder || (pcPlatform && distinctiveName);
            // Éditeur contradictoire : jamais certain depuis le
            // registre seul, mais une bibliothèque de boutique/Store
            // établie tranche (éditeur Store « Microsoft Studios »
            // vs développeur IGDB « Mojang » pour Minecraft Bedrock).
            bool confirmed = best.IsExactMatch &&
                (!publisherContradictory || trustedSource) && convergingSignal;

            // Homonyme IGDB sans version PC connue (jeu navigateur/mobile
            // du même nom qu'un outil Windows) et aucun signal contraire :
            // ce n'est pas cette application, skip sans question.
            if (best.IsExactMatch && platformsKnown && !pcPlatform &&
                !publisherCompatible && !trustedSource && !gameFolder)
            {
                results.Add((application, new GameRecognitionResult
                {
                    Decision = GameRecognitionDecision.NotGame,
                    Confidence = 0.9,
                    Reason = "Jeu IGDB homonyme sans version PC : pas cette application, ignoré sans question."
                }));
                continue;
            }

            var matched = MergeApplicationData(best.Game, application);
            if (store is not null)
                matched.Platform = store;
            else if (trustedSource && application.DiscoverySource is not null)
                matched.Platform = application.DiscoverySource;

            if (confirmed && _covers is not null)
            {
                // Jaquette IGDB d'abord, repli SteamGridDB, retry intégré.
                string? coverPath = await _covers
                    .EnsureCoverAsync(matched, cancellationToken)
                    .ConfigureAwait(false);
                if (coverPath is not null) matched.CoverImagePath = coverPath;
            }
            else if (confirmed && _steamGridDb is { IsConfigured: true } &&
                     string.IsNullOrWhiteSpace(matched.CoverImageUrl))
            {
                try
                {
                    string? coverPath = await _steamGridDb
                        .DownloadCoverAsync(matched.Name, cancellationToken)
                        .ConfigureAwait(false);
                    if (coverPath is not null) matched.CoverImagePath = coverPath;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Placeholder propre à l'écran, jamais de popup
                    // pour une jaquette (v0.8.5, what-the-golf?).
                }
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
                    ? trustedSource
                        ? $"Nom identique dans IGDB et bibliothèque {application.DiscoverySource ?? store} détectée."
                        : publisherCompatible
                            ? "Nom identique dans IGDB et éditeur compatible."
                            : "Nom identique dans IGDB, jeu PC au nom distinctif."
                    : best.IsExactMatch
                        ? publisherContradictory
                            ? "Nom identique dans IGDB, mais éditeur différent. Confirmation nécessaire."
                            : "Nom identique dans IGDB, mais aucun signal convergent (éditeur inconnu, pas de bibliothèque). Confirmation nécessaire."
                        : $"Correspondance approximative avec {best.Game.Name} ({best.NameSimilarity:P0}). Confirmation nécessaire.",
                MatchedGame = matched
            }));
        }
        return results;
    }

    private static GameRecognitionResult UnavailableResult(
        GameEntry application, IgdbUnavailableException failure) => new()
    {
        Decision = GameRecognitionDecision.Unavailable,
        Confidence = 0,
        UnavailableKind = failure.Kind,
        Reason = $"IGDB injoignable pour « {application.Name} » " +
                 $"({failure.Kind}) : {failure.Message}"
    };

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
        // « Minecraft Launcher » / « Roblox Player » : le suffixe
        // d'accès n'est pas le titre IGDB (« Minecraft », « Roblox »).
        // Sans lui, la similarité restait sous le seuil de doute et
        // ces jeux étaient skippés silencieusement (bug du 23/12).
        cleaned = ExtendedDiscoveryRules.CleanCandidateName(cleaned);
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
        if (path.Contains("\\hoyoplay\\")) return "HoYoPlay";
        if (path.Contains("\\xboxgames\\")) return "Xbox";
        if (path.Contains("\\riot games\\")) return "Riot";
        if (path.Contains("\\ea games\\") || path.Contains("\\origin games\\")) return "EA";
        if (path.Contains("\\ubisoft game launcher\\games\\")) return "Ubisoft";
        if (path.Contains("\\amazon games\\")) return "Amazon Games";
        if (path.Contains("\\itch\\apps\\")) return "itch.io";
        if (path.Contains("\\windowsapps\\")) return "Microsoft Store";
        return null;
    }

    /// <summary>
    /// Nom distinctif : plusieurs mots, ou un mot long non générique.
    /// « Photos » ou « Paint » ne le sont pas ; « Aniimo », « Stumble
    /// Guys », « Petit Planet » le sont.
    /// </summary>
    internal static bool IsDistinctiveName(string name)
    {
        string normalized = NormalizeName(name);
        if (normalized.Length == 0)
            return false;
        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length >= 2)
            return true;
        return tokens[0].Length >= 5 &&
               tokens[0] is not ("photos" or "photo" or "paint" or "store"
                   or "music" or "video" or "games" or "game" or "player");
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
        metadata.DiscoverySource = application.DiscoverySource;
        metadata.IsManuallyAdded = application.IsManuallyAdded;
        metadata.IsPinned = application.IsPinned;
        // v1.1 : l'id boutique et l'id IGDB vivent dans deux champs
        // distincts. Avant, l'appid Steam écrasait l'id IGDB (ou
        // l'inverse selon la source), ce qui empêchait de reconnaître
        // le même jeu découvert par deux sources comme un doublon.
        metadata.PlatformGameId = application.PlatformGameId;
        if (!string.IsNullOrWhiteSpace(application.Platform))
            metadata.Platform = application.Platform;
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
