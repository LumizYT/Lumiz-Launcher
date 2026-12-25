using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>Compteurs honnêtes d'un scan, affichés tels quels.</summary>
public sealed record GameScanCounters(
    int Inspected,
    int Added,
    int Skipped,
    int Uncertain,
    int Unavailable,
    int LaunchersRemoved = 0,
    int FalsePositivesRemoved = 0,
    IReadOnlyDictionary<string, int>? InspectedBySource = null,
    IgdbFailureKind UnavailableKind = IgdbFailureKind.None)
{
    /// <summary>
    /// Aide exacte si IGDB était injoignable (v0.9.7) : clés absentes,
    /// auth refusée, réseau, limite ou serveur — jamais un vague
    /// « injoignable » sans cause. Vide si tout a répondu.
    /// </summary>
    public string UnavailableHelp => Unavailable > 0
        ? Metadata.IgdbApiService.HelpMessage(UnavailableKind)
        : string.Empty;

    /// <summary>« Registre 59 · Steam 12 · Epic Games 3 » pour l'écran.</summary>
    public string SourcesSummary =>
        InspectedBySource is null || InspectedBySource.Count == 0
            ? string.Empty
            : string.Join(" · ", InspectedBySource
                .OrderByDescending(pair => pair.Value)
                .Select(pair => $"{pair.Key} {pair.Value}"));
}

/// <summary>
/// Application des résultats de reconnaissance IGDB (v0.8.2), partagée
/// entre le scan manuel et la surveillance d'arrière-plan pour que les
/// deux suivent exactement la règle de Liam :
/// - correspondance IGDB certaine : ajout automatique ;
/// - IGDB ne trouve rien (ou lanceur/plateforme) : skip silencieux,
///   enregistré pour ne jamais reposer la question ;
/// - doute réel seulement : « À vérifier » + notification une seule fois ;
/// - IGDB injoignable : rien n'est enregistré, ce n'est pas une réponse,
///   le prochain scan retentera (jamais une question pour un outil).
/// Les réponses oui/non/ignorer déjà données ne sont jamais écrasées,
/// et un jeu déjà en bibliothèque n'est jamais retiré par un scan
/// (sauf un lanceur entré par erreur avant la v0.8.2, ex. Steam).
/// </summary>
public static class GameScanService
{
    public const double AutoAddConfidenceThreshold = 0.95;

    /// <summary>
    /// Retire de la bibliothèque les lanceurs/plateformes entrés par
    /// erreur (Steam ajouté comme jeu le 23/12) et les ignore
    /// définitivement. Retourne le nombre retiré.
    /// </summary>
    public static int RemoveLaunchersFromLibrary(GameLibraryService library)
    {
        ArgumentNullException.ThrowIfNull(library);
        int removed = 0;
        foreach (var game in library.Data.Games.ToList())
        {
            if (game.IsManuallyAdded)
                continue; // choix explicite de Liam : jamais retiré
            // Lanceur/plateforme, ou l'application elle-même entrée
            // par erreur avant la v0.9.9 : retirée sans question.
            if (!PlatformLauncherRules.IsPlatformLauncher(game) &&
                !SelfApplicationRules.IsSelfApplication(game))
                continue;
            if (library.RemoveGame(game.Id))
                removed++;
            if (!string.IsNullOrWhiteSpace(game.ExecutablePath))
                library.IgnoreApplication(game.ExecutablePath, game.Name);
        }
        return removed;
    }

    /// <summary>
    /// Nettoyage unique v0.8.3 des faux positifs entrés en bibliothèque
    /// sur le seul nom identique (Photos application Windows, Windhawk
    /// outil barre des tâches, retour réel du 23/12) : retirés sans
    /// question et ignorés définitivement, seulement si les signaux
    /// non-jeu sont établis et que Liam n'y a jamais joué (un jeu
    /// confirmé/utilisé par lui n'est jamais touché). Retourne le
    /// nombre retiré.
    /// </summary>
    public static int RemoveEstablishedFalsePositives(GameLibraryService library)
    {
        ArgumentNullException.ThrowIfNull(library);
        int removed = 0;
        foreach (var game in library.Data.Games.ToList())
        {
            if (game.IsManuallyAdded)
                continue; // ajouté manuellement par Liam : intouchable
            if (game.LastPlayed is not null || game.PlayTime > TimeSpan.Zero)
                continue; // joué/confirmé par Liam : intouchable
            if (!NonGameSignalRules.IsEstablishedNonGame(game))
                continue;
            if (library.RemoveGame(game.Id))
                removed++;
            if (!string.IsNullOrWhiteSpace(game.ExecutablePath))
                library.IgnoreApplication(game.ExecutablePath, game.Name);
        }
        return removed;
    }

    /// <summary>Applications inspectées par source de découverte.</summary>
    public static IReadOnlyDictionary<string, int> CountBySource(
        IEnumerable<GameEntry> applications) =>
        applications
            .GroupBy(a => string.IsNullOrWhiteSpace(a.DiscoverySource)
                ? "Registre" : a.DiscoverySource!)
            .ToDictionary(g => g.Key, g => g.Count());

    /// <summary>
    /// Répare les jeux déjà en bibliothèque dont le chemin stocké pointe
    /// vers une icône/image (bug « Lancer » Stumble Guys, v0.8.1) :
    /// le chemin devient l'exe réel du dossier d'installation, la
    /// décision confirmée suit le nouveau chemin et l'ancien chemin
    /// icône est ignoré pour ne jamais revenir en « À vérifier ».
    /// Retourne le nombre d'entrées réparées.
    /// </summary>
    public static int RepairLaunchPaths(
        GameLibraryService library,
        Func<string, bool>? fileExists = null,
        Func<string, IEnumerable<string>>? listExecutables = null)
    {
        ArgumentNullException.ThrowIfNull(library);
        int repaired = 0;
        foreach (var game in library.Data.Games.ToList())
        {
            if (GameLaunchRules.IsLaunchablePath(game.ExecutablePath))
                continue;
            string oldPath = game.ExecutablePath;
            string resolved = GameLaunchRules.ResolveLaunchPath(
                game, fileExists, listExecutables);
            if (resolved.Length == 0 ||
                string.Equals(resolved, oldPath, StringComparison.OrdinalIgnoreCase))
                continue;
            game.ExecutablePath = resolved;
            game.ExecutableName = System.IO.Path.GetFileName(resolved);
            if (string.IsNullOrWhiteSpace(game.InstallPath))
                game.InstallPath = System.IO.Path.GetDirectoryName(resolved) ?? string.Empty;
            library.AddOrUpdateGame(game); // persiste + décision confirmée sur l'exe
            if (!string.IsNullOrWhiteSpace(oldPath))
                library.IgnoreApplication(oldPath, game.Name);
            repaired++;
        }
        return repaired;
    }

    /// <summary>
    /// Candidats d'un scan : applications découvertes inconnues (ou
    /// toutes en réindexation complète, sauf non/ignorer), plus — lors
    /// de la reclassification unique v0.8.2 — les anciens « À vérifier »
    /// reportés par les versions précédentes, même si la découverte ne
    /// les retrouve plus au même chemin. Ils sont reclassés selon IGDB :
    /// skip si rien, ajout si certain, gardés seulement si doute réel.
    /// </summary>
    public static List<GameEntry> BuildCandidates(
        IReadOnlyList<GameEntry> applications,
        GameLibraryService library,
        bool fullReindex = false,
        bool reclassifyDeferred = false)
    {
        var candidates = GameScanPlanner.SelectCandidates(
            applications, library, fullReindex, includeDeferred: reclassifyDeferred);
        if (!reclassifyDeferred)
            return candidates;

        var known = new HashSet<string>(
            candidates.Select(c => LumizDatabase.NormalizePath(c.ExecutablePath)));
        foreach (var review in library.DeferredReviews)
        {
            if (!known.Add(LumizDatabase.NormalizePath(review.ExecutablePath)))
                continue;
            var deferred = new GameEntry
            {
                Name = review.DisplayLabel,
                ExecutablePath = review.ExecutablePath,
                InstallPath = System.IO.Path.GetDirectoryName(review.ExecutablePath)
                    ?? string.Empty,
                ExecutableName = System.IO.Path.GetFileName(review.ExecutablePath),
                IsInstalled = true
            };
            // Ancien « À vérifier » devenu doublon d'un jeu connu :
            // écarté durablement, plus jamais reposé (v1.1).
            if (library.SuppressDuplicateCandidate(deferred))
                continue;
            if (candidates.Any(c => DuplicateGameRules.AreDuplicates(c, deferred)))
                continue;
            candidates.Add(deferred);
        }
        return candidates;
    }

    /// <summary>
    /// Applique les résultats. <paramref name="notifyReview"/> est appelé
    /// uniquement pour un nouveau doute jamais signalé ;
    /// <paramref name="notifyAdded"/> pour chaque jeu ajouté.
    /// </summary>
    public static GameScanCounters ApplyResults(
        GameLibraryService library,
        IReadOnlyList<(GameEntry Application, GameRecognitionResult Recognition)> results,
        int inspected,
        Action<GameEntry, GameRecognitionResult>? notifyReview = null,
        Action<GameEntry>? notifyAdded = null,
        int launchersRemoved = 0,
        Func<string, bool>? fileExists = null,
        Func<string, IEnumerable<string>>? listExecutables = null,
        int falsePositivesRemoved = 0,
        IReadOnlyDictionary<string, int>? inspectedBySource = null)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(results);
        int added = 0, skipped = 0, uncertain = 0, unavailable = 0;
        var unavailableKind = IgdbFailureKind.None;

        foreach (var (application, recognition) in results)
        {
            string path = application.ExecutablePath;
            if (string.IsNullOrWhiteSpace(path))
                continue;
            // Une réponse déjà donnée (oui/non/ignorer) n'est jamais écrasée.
            var existing = library.GetDecision(path);
            if (existing is GameDecisionKind.Rejected or GameDecisionKind.Ignored)
            {
                skipped++;
                continue;
            }
            bool inLibrary = library.Data.Games.Any(g =>
                string.Equals(
                    LumizDatabase.NormalizePath(g.ExecutablePath),
                    LumizDatabase.NormalizePath(path),
                    StringComparison.Ordinal));

            // Deuxième copie d'un jeu déjà vu (v1.1) : jamais de
            // « À vérifier » ni de notification pour un doublon,
            // même si IGDB doute ou est injoignable sur cette copie.
            bool confirmedGame = recognition.Decision == GameRecognitionDecision.Game &&
                recognition.Confidence >= AutoAddConfidenceThreshold &&
                recognition.MatchedGame is not null;
            if (!inLibrary && !confirmedGame &&
                library.SuppressDuplicateCandidate(
                    recognition.MatchedGame ?? application))
            {
                skipped++;
                continue;
            }

            switch (recognition.Decision)
            {
                case GameRecognitionDecision.NotGame:
                    // Skip silencieux : IGDB n'a rien trouvé (ou lanceur).
                    // Un jeu déjà en bibliothèque n'est jamais retiré ici.
                    if (!inLibrary)
                        library.IgnoreApplication(path, application.Name);
                    skipped++;
                    break;

                case GameRecognitionDecision.Game
                    when recognition.Confidence >= AutoAddConfidenceThreshold &&
                         recognition.MatchedGame is { } confirmed:
                    // Jamais une icône comme chemin de lancement : un
                    // ancien « À vérifier » keyé sur un .ico est réparé
                    // vers l'exe réel, et l'ancien chemin est ignoré.
                    if (!GameLaunchRules.IsLaunchablePath(confirmed.ExecutablePath))
                    {
                        string resolved = GameLaunchRules.ResolveLaunchPath(
                            confirmed, fileExists, listExecutables);
                        if (resolved.Length > 0)
                        {
                            confirmed.ExecutablePath = resolved;
                            confirmed.ExecutableName =
                                System.IO.Path.GetFileName(resolved);
                            if (!string.Equals(resolved, path,
                                    StringComparison.OrdinalIgnoreCase))
                                library.IgnoreApplication(path, application.Name);
                        }
                    }
                    if (library.AddOrUpdateGame(confirmed))
                    {
                        added++;
                        notifyAdded?.Invoke(confirmed);
                    }
                    else
                    {
                        // Doublon confirmé fusionné dans la plaquette
                        // gardée : compté ignoré, jamais ajouté, pour
                        // des compteurs honnêtes qui bouclent.
                        skipped++;
                    }
                    break;

                case GameRecognitionDecision.Unavailable:
                    // IGDB injoignable : aucune décision enregistrée,
                    // aucune question, candidat conservé. Le prochain
                    // scan retentera (v0.9.7 : cause exacte gardée
                    // pour le bilan, clés/auth/réseau distingués).
                    unavailable++;
                    if (unavailableKind == IgdbFailureKind.None)
                        unavailableKind = recognition.UnavailableKind;
                    break;

                default: // NeedsReview, ou Game pas assez certain : doute réel.
                    if (inLibrary)
                    {
                        skipped++;
                        break;
                    }
                    bool wasDeferred = existing == GameDecisionKind.Deferred;
                    library.DeferApplication(path, application.Name);
                    uncertain++;
                    if (!wasDeferred)
                        notifyReview?.Invoke(application, recognition);
                    break;
            }
        }
        return new GameScanCounters(
            inspected, added, skipped, uncertain, unavailable, launchersRemoved,
            falsePositivesRemoved, inspectedBySource, unavailableKind);
    }
}
