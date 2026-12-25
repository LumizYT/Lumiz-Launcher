using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>Découverte des applications installées (registre Windows en production).</summary>
public interface IGameDiscovery
{
    Task<IReadOnlyList<GameEntry>> DiscoverAsync(CancellationToken cancellationToken = default);
}

/// <summary>Reconnaissance des applications (IGDB + SteamGridDB en production).</summary>
public interface IGameRecognizer
{
    bool IsConfigured { get; }

    Task<IReadOnlyList<(GameEntry Application, GameRecognitionResult Recognition)>>
        RecognizeAsync(
            IReadOnlyList<GameEntry> applications,
            CancellationToken cancellationToken = default);
}

/// <summary>
/// Destination des alertes d'arrière-plan : notification persistée dans
/// lumiz.db (zone notifications en haut de l'app) et, si demandé, toast
/// Windows via le tray. Retourne false si l'alerte est un doublon écarté.
/// </summary>
public interface IBackgroundNotificationSink
{
    bool Notify(string title, string message, string dedupeKey, bool showToast);
}

/// <summary>Résultat d'une vérification d'arrière-plan, pour les tests et le diagnostic.</summary>
public sealed record BackgroundWatchResult(
    bool Skipped,
    string? SkipReason,
    int Candidates,
    int Added,
    int Uncertain,
    int Ignored,
    int Missing = 0,
    int Inspected = 0,
    int Unavailable = 0)
{
    public static BackgroundWatchResult Skip(string reason) =>
        new(true, reason, 0, 0, 0, 0);
}

/// <summary>
/// Planification incrémentale des scans (v0.5.0), partagée entre le scan
/// manuel et la surveillance d'arrière-plan :
/// - incrémental (défaut) : seuls les exécutables inconnus — ni en
///   bibliothèque, ni avec une décision oui/non/ignorer/reporter — sont
///   des candidats. Rien de connu n'est réindexé ni reposé.
/// - réindexation complète (bouton explicite uniquement) : toutes les
///   applications découvertes sont ré-analysées, sauf celles refusées
///   (non) ou ignorées, dont la réponse reste respectée.
/// </summary>
public static class GameScanPlanner
{
    public static List<GameEntry> SelectCandidates(
        IEnumerable<GameEntry> applications,
        GameLibraryService library,
        bool fullReindex = false,
        bool includeDeferred = false)
    {
        ArgumentNullException.ThrowIfNull(applications);
        ArgumentNullException.ThrowIfNull(library);
        var selected = applications
            .Where(app => !string.IsNullOrWhiteSpace(app.ExecutablePath))
            // L'application elle-même n'est jamais un candidat (v0.9.9).
            .Where(app => !SelfApplicationRules.IsSelfApplication(app))
            .Where(app =>
                // Jeu manquant du registre caché (plaquette disparue
                // par le bug v1.1, aucun retrait explicite) : candidat
                // de restauration même si son accès était confirmé ou
                // ignoré comme doublon, pour revenir exactement une
                // fois et être compté ajouté.
                library.PrepareMissingSeenGameCandidate(app) ||
                (fullReindex
                    ? !library.IsRejected(app.ExecutablePath) &&
                      !library.IsIgnored(app.ExecutablePath)
                    // Incrémental : inconnus seulement, plus — une seule fois,
                    // reclassification v0.8.2 — les anciens reportés, qui ne
                    // sont pas une réponse de l'utilisateur.
                    : !library.IsKnown(app.ExecutablePath) ||
                      (includeDeferred && library.IsDeferred(app.ExecutablePath))))
            .GroupBy(app => LumizDatabase.NormalizePath(app.ExecutablePath))
            .Select(group => group.First())
            .ToList();

        // Registre caché des titres vus (v1.1) : une deuxième copie
        // d'un jeu déjà en bibliothèque, déjà écartée ou retirée par
        // l'utilisateur est supprimée avant toute requête IGDB et
        // notée/ignorée durablement. L'accès exact déjà en
        // bibliothèque reste candidat en réindexation complète
        // pour mettre ses métadonnées à jour.
        var fresh = new List<GameEntry>();
        foreach (var app in selected)
        {
            bool exactLibraryPath = library.Data.Games.Any(g =>
                string.Equals(
                    LumizDatabase.NormalizePath(g.ExecutablePath),
                    LumizDatabase.NormalizePath(app.ExecutablePath),
                    StringComparison.Ordinal));
            if (!exactLibraryPath && library.SuppressDuplicateCandidate(app))
                continue;
            fresh.Add(app);
        }

        // Doublons entre candidats du même scan (toutes sources) :
        // un seul analysé, l'accès le plus fiable, métadonnées des
        // copies fusionnées dedans. Les autres accès seront écartés
        // au scan suivant via le registre, une fois le jeu confirmé.
        return DuplicateGameRules.GroupDuplicates(fresh)
            .Select(group =>
            {
                var ordered = group
                    .OrderByDescending(DuplicateGameRules.LaunchPreferenceScore)
                    .ToList();
                var kept = ordered[0];
                foreach (var duplicate in ordered.Skip(1))
                    DuplicateGameRules.MergeInto(kept, duplicate);
                return kept;
            })
            .ToList();
    }

    /// <summary>
    /// Jeux connus marqués installés dont l'exécutable n'apparaît plus
    /// dans la découverte : à marquer is_installed=0, sans suppression
    /// ni question. Découverte vide = aucune conclusion (anti-purge :
    /// une source momentanément indisponible ne vide rien).
    /// </summary>
    public static List<GameEntry> FindMissingGames(
        IReadOnlyCollection<GameEntry> applications, GameLibraryService library)
    {
        if (applications.Count == 0) return new List<GameEntry>();
        var discovered = new HashSet<string>(
            applications.Select(a => LumizDatabase.NormalizePath(a.ExecutablePath)));
        return library.Data.Games
            .Where(g => g.IsInstalled &&
                        !string.IsNullOrWhiteSpace(g.ExecutablePath) &&
                        !discovered.Contains(LumizDatabase.NormalizePath(g.ExecutablePath)))
            .ToList();
    }

    /// <summary>Jeux connus marqués disparus et réapparus dans la découverte.</summary>
    public static List<GameEntry> FindReturnedGames(
        IReadOnlyCollection<GameEntry> applications, GameLibraryService library)
    {
        var discovered = new HashSet<string>(
            applications.Select(a => LumizDatabase.NormalizePath(a.ExecutablePath)));
        return library.Data.Games
            .Where(g => !g.IsInstalled &&
                        discovered.Contains(LumizDatabase.NormalizePath(g.ExecutablePath)))
            .ToList();
    }

    /// <summary>
    /// Applique disparitions et retours en base. Retourne le nombre de
    /// jeux nouvellement marqués disparus.
    /// </summary>
    public static int ApplyInstalledChanges(
        IReadOnlyCollection<GameEntry> applications, GameLibraryService library)
    {
        int missing = 0;
        foreach (var game in FindMissingGames(applications, library))
            if (library.SetInstalled(game.ExecutablePath, installed: false))
                missing++;
        foreach (var game in FindReturnedGames(applications, library))
            library.SetInstalled(game.ExecutablePath, installed: true);
        return missing;
    }
}

/// <summary>
/// Surveillance sobre des nouveaux jeux, une fois le premier enregistrement
/// terminé : vérification toutes les 30 minutes et au retour de veille,
/// aucun polling agressif, CPU quasi nul entre deux vérifications
/// (un simple PeriodicTimer, aucun thread actif).
///
/// Incrémental uniquement : nouveautés et disparitions (is_installed=0,
/// sans suppression ni question). Comportement par candidat nouveau
/// (ni en bibliothèque, ni confirmé/refusé/ignoré/reporté) :
/// - reconnaissance certaine (Game, confiance ≥ 0,95) : ajout automatique,
///   notification persistée sans toast ;
/// - doute : application reportée (jamais re-signalée), notification
///   persistée anti-doublon + toast Windows ;
/// - pas un jeu : application ignorée définitivement, comme au scan manuel.
///
/// Avant le premier scan réussi, ou si la surveillance est désactivée dans
/// les réglages, aucune découverte ni reconnaissance n'est lancée.
/// Une erreur (IGDB injoignable, clés absentes…) ne plante jamais
/// l'arrière-plan : elle devient au plus une notification anti-doublon.
/// </summary>
public sealed class BackgroundGameWatchService : IDisposable
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(30);

    /// <summary>Délai avant la première vérification après le démarrage (laisser Windows respirer).</summary>
    public static readonly TimeSpan DefaultInitialDelay = TimeSpan.FromSeconds(90);

    /// <summary>Confiance minimale pour un ajout automatique, identique au scan manuel.</summary>
    public const double AutoAddConfidenceThreshold = 0.95;

    /// <summary>
    /// Sobriété arrière-plan (v1.0, comme Lumiz Search) : au plus
    /// 25 reconnaissances et 5 jaquettes par cycle, séquentielles.
    /// Le reste attend le cycle suivant, rien n'est perdu ni reposé.
    /// Entre cycles : simple minuteur, consommation quasi nulle.
    /// </summary>
    public const int MaxCandidatesPerBackgroundCycle = 25;
    public const int MaxCoverRepairsPerBackgroundCycle = 5;

    private readonly LumizDatabase _database;
    private readonly IGameDiscovery _discovery;
    private readonly IGameRecognizer _recognizer;
    private readonly IBackgroundNotificationSink _sink;
    private readonly TimeSpan? _intervalOverride;
    private readonly TimeSpan _initialDelay;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private CancellationTokenSource? _stopSource;
    private Task? _loop;
    private DateTime _lastCheckUtc = DateTime.MinValue;

    // Réveil immédiat de la boucle quand un réglage change (v0.7.1) :
    // sans lui, un intervalle raccourci ou une surveillance réactivée
    // n'aurait d'effet qu'à la fin de l'attente en cours (jusqu'à 2 h).
    private readonly SemaphoreSlim _settingsWake = new(0, 1);
    private volatile bool _checkRequested;

    public BackgroundGameWatchService(
        LumizDatabase database,
        IGameDiscovery discovery,
        IGameRecognizer recognizer,
        IBackgroundNotificationSink sink,
        TimeSpan? interval = null,
        TimeSpan? initialDelay = null)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _discovery = discovery ?? throw new ArgumentNullException(nameof(discovery));
        _recognizer = recognizer ?? throw new ArgumentNullException(nameof(recognizer));
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        _intervalOverride = interval;
        _initialDelay = initialDelay ?? DefaultInitialDelay;
        if (_intervalOverride is { } value && value <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(interval), "Intervalle de surveillance invalide.");
    }

    /// <summary>Démarre la boucle périodique (idempotent). Ne bloque pas l'appelant.</summary>
    public void Start()
    {
        if (_loop is not null) return;
        BackgroundPreferences.Changed += OnPreferencesChanged;
        _stopSource = new CancellationTokenSource();
        _loop = Task.Run(() => RunLoopAsync(_stopSource.Token));
#if WINDOWS
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
#endif
    }

    public void Stop()
    {
        BackgroundPreferences.Changed -= OnPreferencesChanged;
#if WINDOWS
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
#endif
        _stopSource?.Cancel();
        _stopSource?.Dispose();
        _stopSource = null;
        _loop = null;
    }

    /// <summary>
    /// Arrête la surveillance et attend la fin réelle de la boucle
    /// (v0.7.2, réinitialisation de l'app) : après cet appel, plus
    /// aucune vérification en cours ne peut écrire dans la base pendant
    /// que le dossier de données est renommé. Retourne false si la
    /// boucle n'a pas fini dans le délai (le renommage retentera).
    /// </summary>
    public bool StopAndWait(TimeSpan timeout)
    {
        var loop = _loop;
        Stop();
        if (loop is null) return true;
        try
        {
            return loop.Wait(timeout);
        }
        catch (AggregateException)
        {
            return loop.IsCompleted;
        }
    }

    public void Dispose()
    {
        Stop();
        _gate.Dispose();
        _settingsWake.Dispose();
    }

    /// <summary>
    /// Un réglage vient de changer : la boucle se réveille tout de suite.
    /// Surveillance (ré)activée ou premier scan terminé = vérification
    /// immédiate ; intervalle modifié = échéance recalculée depuis la
    /// dernière vérification ; surveillance désactivée = boucle garée
    /// sans vérification jusqu'à réactivation.
    /// </summary>
    private void OnPreferencesChanged(string key)
    {
        if (key == LumizSettingKeys.BackgroundWatchEnabled &&
            BackgroundPreferences.IsWatchEnabled(_database))
            _checkRequested = true;
        if (key == LumizSettingKeys.FirstGameScanCompletedAt)
            _checkRequested = true;
        WakeLoop();
    }

    /// <summary>Réveille la boucle pour recalculer son échéance (réglages, premier scan).</summary>
    public void NotifySettingsChanged(bool checkNow = false)
    {
        if (checkNow) _checkRequested = true;
        WakeLoop();
    }

    private void WakeLoop()
    {
        try { _settingsWake.Release(); }
        catch (SemaphoreFullException) { /* déjà réveillée, un seul réveil suffit */ }
        catch (ObjectDisposedException) { /* arrêt en cours */ }
    }

    /// <summary>
    /// Délai avant la prochaine vérification, recalculé depuis la
    /// dernière : raccourcir l'intervalle peut rendre l'échéance
    /// immédiate, l'allonger la repousse. Jamais négatif.
    /// </summary>
    public static TimeSpan ComputeNextDelay(
        DateTime lastCheckUtc, TimeSpan interval, DateTime nowUtc)
    {
        if (lastCheckUtc == DateTime.MinValue) return TimeSpan.Zero;
        var remaining = lastCheckUtc + interval - nowUtc;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

#if WINDOWS
    private void OnPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        // Retour de veille : une vérification, sauf si la précédente est
        // très récente (évite le double déclenchement veille + minuteur).
        if (e.Mode != Microsoft.Win32.PowerModes.Resume) return;
        if (DateTime.UtcNow - _lastCheckUtc < TimeSpan.FromMinutes(5)) return;
        _ = CheckOnceAsync();
    }
#endif

    private void MarkReclassificationDone() =>
        _database.SetSetting(
            LumizSettingKeys.IgdbReclassificationV082DoneAt,
            DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture));

    private void MarkCleanupV083Done() =>
        _database.SetSetting(
            LumizSettingKeys.FalsePositiveCleanupV083DoneAt,
            DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>
    /// Intervalle du prochain cycle : celui des Paramètres (relu en base
    /// à chaque cycle et à chaque changement de réglage, effet immédiat
    /// sans redémarrage), sauf intervalle explicite passé au
    /// constructeur (tests).
    /// </summary>
    public TimeSpan CurrentInterval => _intervalOverride ??
        TimeSpan.FromMinutes(BackgroundPreferences.GetWatchIntervalMinutes(_database));

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(_initialDelay, cancellationToken).ConfigureAwait(false);
            while (!cancellationToken.IsCancellationRequested)
            {
                await CheckOnceAsync(cancellationToken).ConfigureAwait(false);
                if (_lastCheckUtc == DateTime.MinValue ||
                    DateTime.UtcNow - _lastCheckUtc > CurrentInterval)
                    _lastCheckUtc = DateTime.UtcNow;
                _checkRequested = false;

                // Attente interruptible : un changement de réglage la
                // réveille et l'échéance est recalculée immédiatement
                // (v0.7.1), au lieu d'attendre la fin de l'ancien délai.
                while (!cancellationToken.IsCancellationRequested &&
                       !_checkRequested)
                {
                    if (!BackgroundPreferences.IsWatchEnabled(_database) &&
                        _intervalOverride is null)
                    {
                        // Surveillance désactivée : garée sans vérification
                        // jusqu'au prochain changement de réglage.
                        await _settingsWake.WaitAsync(cancellationToken)
                            .ConfigureAwait(false);
                        continue;
                    }
                    var delay = ComputeNextDelay(
                        _lastCheckUtc, CurrentInterval, DateTime.UtcNow);
                    if (delay <= TimeSpan.Zero) break;
                    var delayTask = Task.Delay(delay, cancellationToken);
                    var wakeTask = _settingsWake.WaitAsync(cancellationToken);
                    if (await Task.WhenAny(delayTask, wakeTask)
                            .ConfigureAwait(false) == delayTask)
                        break; // échéance normale atteinte
                    // Réveillée par un réglage : recalculer (boucle).
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Arrêt normal de l'application.
        }
    }

    /// <summary>
    /// Une vérification complète. Sûre à appeler à tout moment : elle se
    /// contente de ne rien faire avant le premier scan, si la surveillance
    /// est désactivée, ou si une vérification est déjà en cours.
    /// </summary>
    public async Task<BackgroundWatchResult> CheckOnceAsync(
        CancellationToken cancellationToken = default)
    {
        if (!BackgroundPreferences.HasCompletedFirstGameScan(_database))
            return BackgroundWatchResult.Skip("Premier scan des jeux pas encore terminé.");
        if (!BackgroundPreferences.IsWatchEnabled(_database))
            return BackgroundWatchResult.Skip("Surveillance désactivée dans les réglages.");

        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return BackgroundWatchResult.Skip("Vérification déjà en cours.");

        try
        {
            _lastCheckUtc = DateTime.UtcNow;
            _database.SetSetting(
                LumizSettingKeys.LastBackgroundWatchAt,
                _lastCheckUtc.ToString("o", System.Globalization.CultureInfo.InvariantCulture));

            if (!_recognizer.IsConfigured)
            {
                _sink.Notify(
                    "Surveillance des jeux en pause",
                    "Les clés IGDB sont absentes : les nouveaux jeux ne peuvent pas être " +
                    "reconnus automatiquement. Saisis le Client ID et le Client Secret " +
                    "dans Paramètres → Général → Clés API, teste IGDB, puis relance un scan manuel.",
                    dedupeKey: "background:igdb-unconfigured",
                    showToast: true);
                return BackgroundWatchResult.Skip("Clés IGDB absentes.");
            }

            var library = new GameLibraryService(_database);
            library.Load();

            // Un lanceur entré par erreur avant la v0.8.2 (Steam) sort
            // de la bibliothèque, sans question.
            GameScanService.RemoveLaunchersFromLibrary(library);
            // Doublons d'accès déjà présents (v0.9.9 : Minecraft
            // Store + Minecraft Launcher) fusionnés en un seul jeu.
            library.MergeDuplicateGames();
            // Nettoyage unique v0.8.3 des faux positifs nom-seul
            // (Photos, Windhawk), jeux joués/confirmés intouchables.
            bool cleanupV083 = string.IsNullOrWhiteSpace(
                _database.GetSetting(LumizSettingKeys.FalsePositiveCleanupV083DoneAt));
            if (cleanupV083)
                GameScanService.RemoveEstablishedFalsePositives(library);
            // Chemins icône hérités de la v0.8.1 réparés vers l'exe réel.
            GameScanService.RepairLaunchPaths(library);
            // Jaquettes manquantes (Genshin carte noire) réparées.
            if (_recognizer is GameRecognitionService recognition)
                await recognition.RepairMissingCoversAsync(library, cancellationToken, MaxCoverRepairsPerBackgroundCycle)
                    .ConfigureAwait(false);

            var applications = await _discovery.DiscoverAsync(cancellationToken)
                .ConfigureAwait(false);

            // Incrémental uniquement : nouveautés + disparitions/retours,
            // plus la reclassification unique v0.8.2 des anciens
            // « À vérifier ». Aucune réponse donnée n'est reposée.
            int missing = GameScanPlanner.ApplyInstalledChanges(applications, library);
            bool reclassify = string.IsNullOrWhiteSpace(
                _database.GetSetting(LumizSettingKeys.IgdbReclassificationV082DoneAt));
            var allCandidates = GameScanService.BuildCandidates(
                applications, library, reclassifyDeferred: reclassify);
            var candidates = allCandidates
                .Take(MaxCandidatesPerBackgroundCycle).ToList();

            if (candidates.Count == 0)
            {
                if (cleanupV083) MarkCleanupV083Done();
                if (reclassify) MarkReclassificationDone();
                return new BackgroundWatchResult(
                    false, null, 0, 0, 0, 0, missing, applications.Count, 0);
            }

            var results = await _recognizer.RecognizeAsync(candidates, cancellationToken)
                .ConfigureAwait(false);

            var counters = GameScanService.ApplyResults(
                library, results, applications.Count,
                notifyReview: (application, recognition) => _sink.Notify(
                    $"Vérification nécessaire : {application.Name}",
                    recognition.Reason +
                    " Ouvre le Gaming Hub pour confirmer ou ignorer cette application.",
                    dedupeKey: "game-review:" + application.ExecutablePath.ToLowerInvariant(),
                    showToast: true),
                notifyAdded: confirmedGame => _sink.Notify(
                    $"Nouveau jeu ajouté : {confirmedGame.Name}",
                    "Détecté et ajouté automatiquement à ta bibliothèque.",
                    dedupeKey: "game-added:" + confirmedGame.ExecutablePath.ToLowerInvariant(),
                    showToast: false));

            // IGDB injoignable (v0.9.7) : cause exacte notifiée une
            // fois par type, candidats conservés pour le prochain cycle.
            if (counters.Unavailable > 0)
                _sink.Notify(
                    "Reconnaissance des jeux en pause",
                    counters.UnavailableHelp,
                    dedupeKey: "background:igdb-" + counters.UnavailableKind,
                    showToast: true);

            // Reclassification terminée seulement si IGDB a répondu
            // pour tout le monde ; sinon on retentera au prochain cycle.
            if (cleanupV083 && counters.Unavailable == 0 && candidates.Count == allCandidates.Count)
                MarkCleanupV083Done();
            if (reclassify && counters.Unavailable == 0 && candidates.Count == allCandidates.Count)
                MarkReclassificationDone();

            return new BackgroundWatchResult(
                false, null, candidates.Count, counters.Added, counters.Uncertain,
                counters.Skipped, missing, counters.Inspected, counters.Unavailable);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // L'arrière-plan ne doit jamais planter l'app ni spammer :
            // une seule notification par type d'erreur.
            _sink.Notify(
                "Surveillance des jeux interrompue",
                $"La vérification automatique a échoué ({ex.GetType().Name}). " +
                "Elle réessaiera à la prochaine échéance.",
                dedupeKey: "background:error:" + ex.GetType().Name,
                showToast: false);
            return BackgroundWatchResult.Skip("Erreur : " + ex.GetType().Name);
        }
        finally
        {
            _gate.Release();
        }
    }
}
