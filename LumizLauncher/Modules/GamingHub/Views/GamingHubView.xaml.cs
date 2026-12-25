
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LumizLauncher.Core.Data;
using LumizLauncher.Core.Models;
using LumizLauncher.Core.Services;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using LumizLauncher.Modules.GamingHub.Services.Metadata;
using LumizLauncher.UI.Dialogs;

namespace LumizLauncher.Modules.GamingHub.Views;

public partial class GamingHubView : UserControl
{
    public ObservableCollection<GameEntry> Games { get; } = new();

    /// <summary>Applications reportées, répondables dans « À vérifier ».</summary>
    public ObservableCollection<GameDecisionRecord> ReviewItems { get; } = new();

    private readonly ApplicationDiscoveryService _discoveryService = new();
    private readonly GameLibraryService _libraryService = new();

    private Button? _scanButton;
    private Button? _reindexButton;
    private Button? _coverIndexButton;
    private WrapPanel? _actionButtons;
    private WrapPanel? _heroActionHost;
    private bool _initialized;
    private bool _scanInProgress;

    public GamingHubView()
    {
        InitializeComponent();

        Loaded += GamingHubView_Loaded;
        // Un jeu ajouté par la surveillance d'arrière-plan apparaît sans rouvrir la vue.
        NotificationCenter.Published += OnNotificationPublished;
        Unloaded += (_, _) => NotificationCenter.Published -= OnNotificationPublished;
    }

    private void OnNotificationPublished(LauncherNotification notification)
    {
        if (notification.DedupeKey is null ||
            !notification.DedupeKey.StartsWith("game-added:", StringComparison.Ordinal))
            return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnNotificationPublished(notification));
            return;
        }
        if (!_initialized) return;
        _libraryService.Load();
        _libraryService.MergeDuplicateGames();
        RefreshGamesAndReviews();
    }

    /// <summary>Reflète la base (source de vérité) dans l'interface, sans réindexer.</summary>
    private void RefreshGamesAndReviews()
    {
        Games.Clear();
        // Épinglés toujours en haut (v1.0).
        foreach (var game in _libraryService.GamesForDisplay())
            Games.Add(game);
        ReviewItems.Clear();
        foreach (var review in _libraryService.DeferredReviews)
            ReviewItems.Add(review);
        ReviewSection.Visibility = ReviewItems.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        LibraryStatusText.Text = Games.Count == 0
            ? "Ta bibliothèque est prête à être remplie."
            : $"{Games.Count} jeu(x) dans ta bibliothèque.";
        UpdateLibraryLayout();
    }

    private void GamingHubView_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
            return;

        _initialized = true;

        try
        {
            // Restauration depuis la base : aucune réindexation au lancement.
            _libraryService.Load();
            // Doublons déjà présents (v1.1, tous jeux/sources) :
            // fusionnés en une seule plaquette dès l'ouverture.
            _libraryService.MergeDuplicateGames();
            RefreshGamesAndReviews();
            CreateScanButton();
        }
        catch (Exception ex)
        {
            LibraryStatusText.Text = "Impossible de charger la bibliothèque.";

            AppDialog.ShowError(Window.GetWindow(this),
                AppIdentity.ModuleTitle("Gaming Hub"), ex.Message);
        }
    }

    /// <summary>
    /// v1.0 : grosse manette uniquement bibliothèque vide. Dès un
    /// jeu, elle disparaît et les actions passent tout en haut.
    /// </summary>
    private void UpdateLibraryLayout()
    {
        bool hasGames = Games.Count > 0;
        HeroPanel.Visibility = hasGames ? Visibility.Collapsed : Visibility.Visible;
        TopActionsPanel.Visibility = hasGames ? Visibility.Visible : Visibility.Collapsed;
        // « Indexer les jaquettes » n'a aucun sens sans jeu :
        // caché bibliothèque vide, visible dès le premier jeu.
        if (_coverIndexButton is not null)
            _coverIndexButton.Visibility = hasGames
                ? Visibility.Visible : Visibility.Collapsed;
        if (_actionButtons is null) return;
        _actionButtons.MaxWidth = hasGames ? double.PositiveInfinity : 430;
        if (_actionButtons.Parent is Panel oldParent)
            oldParent.Children.Remove(_actionButtons);
        if (hasGames)
            TopActionsPanel.Children.Add(_actionButtons);
        else
            _heroActionHost?.Children.Add(_actionButtons);
    }

    private void CreateScanButton()
    {
        if (_scanButton != null)
            return;

        _heroActionHost = HeroActionsPanel;

        Button MakeButton(string content, string toolTip) => new()
        {
            Content = new TextBlock
            {
                Text = content,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center
            },
            ToolTip = toolTip,
            Margin = new Thickness(0, 12, 8, 0),
            Padding = new Thickness(14, 8, 14, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(Color.FromRgb(27, 32, 54)),
            Foreground = new SolidColorBrush(Color.FromRgb(230, 234, 246)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(124, 108, 255)),
            BorderThickness = new Thickness(1),
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Cursor = System.Windows.Input.Cursors.Hand
        };

        // Scan incrémental : seules les nouveautés sont analysées, les jeux
        // et réponses déjà enregistrés ne sont jamais réindexés ni reposés.
        _scanButton = MakeButton(
            "RECHERCHER LES NOUVEAUTÉS",
            "Analyse uniquement les applications jamais vues. Tes jeux et tes réponses déjà enregistrés ne sont pas réindexés.");
        _scanButton.Click += ScanButton_Click;

        // Réindexation complète : seul moyen de relancer une reconnaissance
        // complète, après confirmation explicite.
        _reindexButton = MakeButton(
            "RÉINDEXER COMPLÈTEMENT",
            "Supprime la base des jeux indexés et les jaquettes (covers), puis réindexe depuis zéro. Jeux manuels, réponses « non »/« ignorer », réglages et secrets préservés.");
        _reindexButton.Click += ReindexButton_Click;

        _coverIndexButton = MakeButton(
            "INDEXER LES JAQUETTES",
            "Cherche uniquement les jaquettes manquantes des plaquettes de jeux (IGDB puis SteamGridDB), une par une.");
        _coverIndexButton.Click += async (_, _) => await IndexMissingCoversAsync();

        // WrapPanel (jamais StackPanel horizontal) : le troisième
        // bouton passe à la ligne suivante au lieu de dépasser
        // et d'être coupé dans la scène bibliothèque vide.
        _actionButtons = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        _actionButtons.Children.Add(_scanButton);
        _actionButtons.Children.Add(_reindexButton);
        _actionButtons.Children.Add(_coverIndexButton);
        UpdateLibraryLayout();
    }

    // ---------- « À vérifier » : réponses durables ----------

    private void ReviewYes_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GameDecisionRecord review })
            return;
        _libraryService.ConfirmApplication(review);
        RefreshGamesAndReviews();
    }

    private void ReviewNo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GameDecisionRecord review })
            return;
        _libraryService.RejectApplication(review.ExecutablePath, review.DisplayName);
        RefreshGamesAndReviews();
    }

    private void ReviewIgnore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GameDecisionRecord review })
            return;
        _libraryService.IgnoreApplication(review.ExecutablePath, review.DisplayName);
        RefreshGamesAndReviews();
    }

    private void TogglePin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GameEntry game })
            return;
        _libraryService.TogglePinned(game.Id);
        RefreshGamesAndReviews();
    }

    private void LaunchGame_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GameEntry game })
            return;

        // « Lancer » exécute toujours l'exe réel du jeu, jamais une
        // icône/image (bug Stumble Guys v0.8.1 : DisplayIcon stocké
        // comme chemin de lancement). Un chemin icône hérité est
        // réparé et persisté au passage.
        string launchPath = GameLaunchRules.ResolveLaunchPath(game);
        bool protocolLaunch = GameLaunchRules.IsProtocolLaunchPath(launchPath);
        if (!GameLaunchRules.IsLaunchablePath(launchPath) ||
            (!protocolLaunch && !File.Exists(launchPath)))
        {
            AppDialog.ShowWarning(Window.GetWindow(this),
                AppIdentity.ModuleTitle("Gaming Hub"),
                $"L'exécutable de « {game.Name} » est introuvable.\n\nChemin enregistré : {game.ExecutablePath}");
            return;
        }
        if (!string.Equals(launchPath, game.ExecutablePath,
                StringComparison.OrdinalIgnoreCase))
        {
            string oldPath = game.ExecutablePath;
            game.ExecutablePath = launchPath;
            game.ExecutableName = Path.GetFileName(launchPath);
            _libraryService.AddOrUpdateGame(game);
            if (!string.IsNullOrWhiteSpace(oldPath))
                _libraryService.IgnoreApplication(oldPath, game.Name);
        }

        try
        {
            // Application Store : explorer.exe ouvre shell:AppsFolder\AUMID.
            // Protocole (roblox-player:, minecraft:…) : le shell Windows
            // le transmet à l'application enregistrée.
            var startInfo = launchPath.StartsWith(
                    "shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase)
                ? new ProcessStartInfo("explorer.exe", launchPath)
                    { UseShellExecute = true }
                : new ProcessStartInfo(launchPath)
                {
                    UseShellExecute = true,
                    WorkingDirectory = !string.IsNullOrWhiteSpace(game.InstallPath) && Directory.Exists(game.InstallPath)
                        ? game.InstallPath
                        : protocolLaunch
                            ? Environment.CurrentDirectory
                            : Path.GetDirectoryName(launchPath) ?? Environment.CurrentDirectory
                };
            Process.Start(startInfo);
            // Temps de jeu supprimé (v1.0 modifiée) : aucun suivi,
            // aucune écriture après lancement.
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(Window.GetWindow(this),
                $"Impossible de lancer {game.Name}", ex.Message);
        }
    }

    /// <summary>
    /// Indexation des plaquettes (v1.0) : seulement les jaquettes
    /// manquantes, séquentiellement, progression visible, pause
    /// courte entre jeux. Aucun jeu déjà illustré n'est retouché.
    /// </summary>
    private async Task IndexMissingCoversAsync()
    {
        if (_scanInProgress) return;
        _libraryService.Load();
        var missing = _libraryService.Data.Games.Where(game =>
            (string.IsNullOrWhiteSpace(game.CoverImagePath) ||
             !File.Exists(game.CoverImagePath)) &&
            string.IsNullOrWhiteSpace(game.CoverImageUrl)).ToList();
        // URL présente mais fichier local absent : téléchargement local aussi.
        missing.AddRange(_libraryService.Data.Games.Where(game =>
            !missing.Contains(game) &&
            (string.IsNullOrWhiteSpace(game.CoverImagePath) ||
             !File.Exists(game.CoverImagePath))));
        if (missing.Count == 0)
        {
            AppDialog.ShowInformation(Window.GetWindow(this),
                "Indexer les jaquettes",
                "Toutes les plaquettes de jeux ont déjà une jaquette.");
            return;
        }
        _scanInProgress = true;
        SetActionButtonsEnabled(false);
        int found = 0;
        try
        {
            var recognition = GameMetadataServices.CreateRecognitionService();
            var covers = GameMetadataServices.CreateCoverCacheService();
            for (int i = 0; i < missing.Count; i++)
            {
                var game = missing[i];
                LibraryStatusText.Text =
                    $"Indexation des jaquettes {i + 1}/{missing.Count} : {game.Name}…";
                if (string.IsNullOrWhiteSpace(game.CoverImageUrl))
                {
                    var enriched = await recognition.EnrichManualCandidateAsync(game);
                    if (!string.IsNullOrWhiteSpace(enriched.CoverImageUrl))
                        game.CoverImageUrl = enriched.CoverImageUrl;
                }
                string? path = await covers.EnsureCoverAsync(game);
                if (path is not null)
                {
                    game.CoverImagePath = path;
                    _libraryService.UpdateGame(game);
                    found++;
                }
                if (i + 1 < missing.Count)
                    await Task.Delay(150);
            }
            RefreshGamesAndReviews();
            AppDialog.ShowInformation(Window.GetWindow(this),
                "Indexer les jaquettes",
                $"{found}/{missing.Count} jaquette(s) manquante(s) récupérée(s)." +
                (found < missing.Count
                    ? " Les autres restent en placeholder propre ; ajoute-les à la main depuis Paramètres si tu veux."
                    : string.Empty));
        }
        catch (Exception ex)
        {
            AppDialog.ShowError(Window.GetWindow(this),
                "Indexer les jaquettes", ex.Message);
        }
        finally
        {
            _scanInProgress = false;
            SetActionButtonsEnabled(true);
            RefreshGamesAndReviews();
        }
    }

    private void SetActionButtonsEnabled(bool enabled)
    {
        if (_scanButton != null) _scanButton.IsEnabled = enabled;
        if (_reindexButton != null) _reindexButton.IsEnabled = enabled;
        if (_coverIndexButton != null) _coverIndexButton.IsEnabled = enabled;
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e) =>
        await RunScanAsync(fullReindex: false);

    private async void ReindexButton_Click(object sender, RoutedEventArgs e)
    {
        if (_scanInProgress)
            return;
        bool answer = AppDialog.Confirm(Window.GetWindow(this),
            "Réindexation complète",
            "Réindexer complètement depuis zéro ?\n\n" +
            "La base des jeux indexés automatiquement et toutes les " +
            "jaquettes (covers) seront SUPPRIMÉES, puis toutes les " +
            "applications installées seront ré-analysées.\n\n" +
            "Préservés : tes jeux ajoutés manuellement (jaquette " +
            "retéléchargée), tes réponses « non » et « ignorer » " +
            "(jamais reproposées), tes réglages, projets, notes et " +
            "tes clés IGDB/SteamGridDB.",
            confirmLabel: "Tout effacer et réindexer",
            cancelLabel: "Annuler", danger: true);
        if (!answer)
            return;
        await RunScanAsync(fullReindex: true);
    }

    /// <summary>
    /// Scan incrémental (défaut) : seules les applications jamais vues sont
    /// analysées ; jeux et réponses enregistrés ne sont ni réindexés ni
    /// reposés. Réindexation complète uniquement sur demande explicite.
    /// </summary>
    private async Task RunScanAsync(bool fullReindex)
    {
        if (_scanInProgress)
            return;

        _scanInProgress = true;
SetActionButtonsEnabled(false);

        try
        {
            string purgeSummary = string.Empty;
            if (fullReindex)
            {
                // v0.9.5 : base des jeux indexés + covers supprimées
                // avant le scan, réindexation depuis zéro.
                LibraryStatusText.Text =
                    "Suppression de la base des jeux indexés et des jaquettes...";
                string covers = System.IO.Path.Combine(
                    LumizDatabase.DefaultRootDirectory, "GamingHub", "Covers");
                var purge = _libraryService.ClearIndexedGamesAndCovers(covers);
                RefreshGamesAndReviews();
                purgeSummary =
                    $"Base effacée : {purge.IndexedGamesRemoved} jeu(x) indexé(s) " +
                    $"et {purge.CoverFilesRemoved} jaquette(s) supprimés" +
                    (purge.CoverFilesLocked > 0
                        ? $", {purge.CoverFilesLocked} jaquette(s) verrouillée(s) conservée(s)"
                        : string.Empty) +
                    (purge.ManualGamesKept > 0
                        ? $", {purge.ManualGamesKept} jeu(x) manuel(s) préservé(s)"
                        : string.Empty) + ".\n\n";
            }

            LibraryStatusText.Text = "Recherche des applications installées...";

            // Un lanceur entré par erreur avant la v0.8.2 (Steam) sort
            // de la bibliothèque, sans question.
            int launchersRemoved =
                GameScanService.RemoveLaunchersFromLibrary(_libraryService);
            // Doublons d'accès déjà présents (v0.9.9 : Minecraft
            // Store + Minecraft Launcher) fusionnés en un seul jeu.
            _libraryService.MergeDuplicateGames();
            // Nettoyage unique v0.8.3 des faux positifs nom-seul
            // (Photos, Windhawk), jeux joués/confirmés intouchables.
            bool cleanupV083 = string.IsNullOrWhiteSpace(
                LumizDatabase.Shared.GetSetting(
                    LumizSettingKeys.FalsePositiveCleanupV083DoneAt));
            int falsePositivesRemoved = cleanupV083
                ? GameScanService.RemoveEstablishedFalsePositives(_libraryService)
                : 0;
            // Chemins icône hérités de la v0.8.1 réparés vers l'exe réel.
            GameScanService.RepairLaunchPaths(_libraryService);

            var applications =
                await _discoveryService.DiscoverApplicationsAsync();

            // Disparitions et retours des jeux connus, sans question.
            GameScanPlanner.ApplyInstalledChanges(applications, _libraryService);

            // Reclassification unique v0.8.2 des anciens « À vérifier »
            // (65 chez Liam) : skip si IGDB ne trouve rien, ajout si
            // certain, doute réel seulement gardé.
            bool reclassify = string.IsNullOrWhiteSpace(
                LumizDatabase.Shared.GetSetting(
                    LumizSettingKeys.IgdbReclassificationV082DoneAt));
            var candidates = GameScanService.BuildCandidates(
                applications, _libraryService, fullReindex,
                reclassifyDeferred: reclassify);

            if (candidates.Count == 0)
            {
                if (cleanupV083)
                    LumizDatabase.Shared.SetSetting(
                        LumizSettingKeys.FalsePositiveCleanupV083DoneAt,
                        DateTime.UtcNow.ToString("o",
                            System.Globalization.CultureInfo.InvariantCulture));
                if (reclassify)
                    LumizDatabase.Shared.SetSetting(
                        LumizSettingKeys.IgdbReclassificationV082DoneAt,
                        DateTime.UtcNow.ToString("o",
                            System.Globalization.CultureInfo.InvariantCulture));
                RefreshGamesAndReviews();
                AppDialog.ShowInformation(Window.GetWindow(this),
                    AppIdentity.IntelligenceName, purgeSummary + $"{applications.Count} application(s) inspectée(s) : toutes sont déjà traitées ou présentes dans ta bibliothèque. Rien à réindexer.");

                ((App)Application.Current).OnGameScanCompleted();
                return;
            }

            LibraryStatusText.Text =
                $"{applications.Count} application(s) inspectée(s), {candidates.Count} à analyser dans IGDB...";

            var recognitionService = GameMetadataServices.CreateRecognitionService();
            var batchService =
                new GameRecognitionBatchService(recognitionService);
            var progress = new Progress<string>(message =>
            {
                LibraryStatusText.Text = message;
            });

            var results =
                await batchService.RecognizeApplicationsAsync(
                    candidates,
                    progress);

            var counters = GameScanService.ApplyResults(
                _libraryService, results, applications.Count,
                notifyReview: (application, recognition) =>
                    NotificationCenter.Publish(
                        LumizDatabase.Shared,
                        $"Vérification nécessaire : {application.Name}",
                        recognition.Reason,
                        dedupeKey: "game-review:" + application.ExecutablePath.ToLowerInvariant()),
                launchersRemoved: launchersRemoved,
                falsePositivesRemoved: falsePositivesRemoved,
                inspectedBySource: GameScanService.CountBySource(applications));

            // Jaquettes manquantes des jeux déjà là (Genshin carte noire).
            await recognitionService.RepairMissingCoversAsync(_libraryService);

            if (cleanupV083 && counters.Unavailable == 0)
                LumizDatabase.Shared.SetSetting(
                    LumizSettingKeys.FalsePositiveCleanupV083DoneAt,
                    DateTime.UtcNow.ToString("o",
                        System.Globalization.CultureInfo.InvariantCulture));
            if (reclassify && counters.Unavailable == 0)
                LumizDatabase.Shared.SetSetting(
                    LumizSettingKeys.IgdbReclassificationV082DoneAt,
                    DateTime.UtcNow.ToString("o",
                        System.Globalization.CultureInfo.InvariantCulture));

            RefreshGamesAndReviews();
            ((App)Application.Current).OnGameScanCompleted();

            AppDialog.ShowInformation(Window.GetWindow(this),
                AppIdentity.IntelligenceName, purgeSummary + $"Analyse terminée !\n\n" +
                $"Applications inspectées : {counters.Inspected}\n" +
                (counters.SourcesSummary.Length > 0
                    ? $"Sources : {counters.SourcesSummary}\n"
                    : string.Empty) +
                $"Jeux ajoutés : {counters.Added}\n" +
                $"Ignorées sans question (aucun jeu IGDB, lanceurs, système/outils) : {counters.Skipped}\n" +
                $"Doutes réels à vérifier : {counters.Uncertain}" +
                (counters.Unavailable > 0
                    ? $"\nIGDB injoignable, candidats conservés à retenter " +
                      $"au prochain scan : {counters.Unavailable}\n\n" +
                      counters.UnavailableHelp
                    : string.Empty) +
                (counters.LaunchersRemoved > 0
                    ? $"\nLanceurs retirés de la bibliothèque : {counters.LaunchersRemoved}"
                    : string.Empty) +
                (counters.FalsePositivesRemoved > 0
                    ? $"\nFaux positifs retirés (Photos/Windhawk…) : {counters.FalsePositivesRemoved}"
                    : string.Empty));
        }
        catch (Exception ex)
        {
            LibraryStatusText.Text = "Une erreur est survenue pendant le scan.";

            AppDialog.ShowError(Window.GetWindow(this),
                AppIdentity.IntelligenceName, ex.Message);
        }
        finally
        {
            _scanInProgress = false;
SetActionButtonsEnabled(true);
        }
    }
}
