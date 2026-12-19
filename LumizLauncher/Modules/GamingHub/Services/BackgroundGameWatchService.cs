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
    int Ignored)
{
    public static BackgroundWatchResult Skip(string reason) =>
        new(true, reason, 0, 0, 0, 0);
}

/// <summary>
/// Surveillance sobre des nouveaux jeux, une fois le premier enregistrement
/// terminé : vérification toutes les 30 minutes et au retour de veille,
/// aucun polling agressif, CPU quasi nul entre deux vérifications
/// (un simple PeriodicTimer, aucun thread actif).
///
/// Comportement par candidat nouveau (ni en bibliothèque, ni ignoré, ni reporté) :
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

    private readonly LumizDatabase _database;
    private readonly IGameDiscovery _discovery;
    private readonly IGameRecognizer _recognizer;
    private readonly IBackgroundNotificationSink _sink;
    private readonly TimeSpan _interval;
    private readonly TimeSpan _initialDelay;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private CancellationTokenSource? _stopSource;
    private Task? _loop;
    private DateTime _lastCheckUtc = DateTime.MinValue;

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
        _interval = interval ?? DefaultInterval;
        _initialDelay = initialDelay ?? DefaultInitialDelay;
        if (_interval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(interval), "Intervalle de surveillance invalide.");
    }

    /// <summary>Démarre la boucle périodique (idempotent). Ne bloque pas l'appelant.</summary>
    public void Start()
    {
        if (_loop is not null) return;
        _stopSource = new CancellationTokenSource();
        _loop = Task.Run(() => RunLoopAsync(_stopSource.Token));
#if WINDOWS
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
#endif
    }

    public void Stop()
    {
#if WINDOWS
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
#endif
        _stopSource?.Cancel();
        _stopSource?.Dispose();
        _stopSource = null;
        _loop = null;
    }

    public void Dispose()
    {
        Stop();
        _gate.Dispose();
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

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(_initialDelay, cancellationToken).ConfigureAwait(false);
            using var timer = new PeriodicTimer(_interval);
            do
            {
                await CheckOnceAsync(cancellationToken).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false));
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
                    "reconnus automatiquement. Enregistre Igdb:ClientId et Igdb:ClientSecret " +
                    "dans les user secrets, puis relance un scan manuel.",
                    dedupeKey: "background:igdb-unconfigured",
                    showToast: true);
                return BackgroundWatchResult.Skip("Clés IGDB absentes.");
            }

            var library = new GameLibraryService(_database);
            library.Load();

            var applications = await _discovery.DiscoverAsync(cancellationToken)
                .ConfigureAwait(false);

            var candidates = applications
                .Where(app => !string.IsNullOrWhiteSpace(app.ExecutablePath))
                .Where(app => !library.IsIgnored(app.ExecutablePath))
                .Where(app => !library.IsDeferred(app.ExecutablePath))
                .Where(app => !library.Data.Games.Any(game =>
                    string.Equals(game.ExecutablePath, app.ExecutablePath,
                        StringComparison.OrdinalIgnoreCase)))
                .GroupBy(app => app.ExecutablePath, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToList();

            if (candidates.Count == 0)
                return new BackgroundWatchResult(false, null, 0, 0, 0, 0);

            var results = await _recognizer.RecognizeAsync(candidates, cancellationToken)
                .ConfigureAwait(false);

            int added = 0, uncertain = 0, ignored = 0;
            foreach (var (application, recognition) in results)
            {
                string path = application.ExecutablePath;

                if (recognition.Decision == GameRecognitionDecision.NotGame)
                {
                    library.IgnoreApplication(path);
                    ignored++;
                    continue;
                }

                if (recognition.Decision == GameRecognitionDecision.Game &&
                    recognition.Confidence >= AutoAddConfidenceThreshold &&
                    recognition.MatchedGame is { } confirmedGame)
                {
                    if (library.AddGame(confirmedGame))
                    {
                        added++;
                        _sink.Notify(
                            $"Nouveau jeu ajouté : {confirmedGame.Name}",
                            "Détecté et ajouté automatiquement à ta bibliothèque.",
                            dedupeKey: "game-added:" + path.ToLowerInvariant(),
                            showToast: false);
                    }
                    continue;
                }

                // Doute : reporté pour ne jamais re-signaler, notification
                // persistée (zone notifications) + toast Windows.
                library.DeferApplication(path);
                uncertain++;
                _sink.Notify(
                    $"Vérification nécessaire : {application.Name}",
                    recognition.Reason +
                    " Ouvre le Gaming Hub pour confirmer ou ignorer cette application.",
                    dedupeKey: "game-review:" + path.ToLowerInvariant(),
                    showToast: true);
            }

            return new BackgroundWatchResult(
                false, null, candidates.Count, added, uncertain, ignored);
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
