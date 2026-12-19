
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
        RefreshGamesAndReviews();
    }

    /// <summary>Reflète la base (source de vérité) dans l'interface, sans réindexer.</summary>
    private void RefreshGamesAndReviews()
    {
        Games.Clear();
        foreach (var game in _libraryService.Data.Games)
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
            RefreshGamesAndReviews();
            CreateScanButton();
        }
        catch (Exception ex)
        {
            LibraryStatusText.Text = "Impossible de charger la bibliothèque.";

            MessageBox.Show(
                ex.Message,
                "Lumiz Gaming Hub",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void CreateScanButton()
    {
        if (_scanButton != null)
            return;

        if (LibraryStatusText.Parent is not StackPanel panel)
            return;

        Button MakeButton(string content, string toolTip) => new()
        {
            Content = content,
            ToolTip = toolTip,
            Margin = new Thickness(0, 12, 8, 0),
            Padding = new Thickness(14, 8, 14, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(Color.FromRgb(35, 48, 65)),
            Foreground = new SolidColorBrush(Color.FromRgb(231, 220, 201)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(217, 185, 120)),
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
            "Relance une reconnaissance complète de toutes les applications. Tes réponses « non » et « ignorer » restent respectées.");
        _reindexButton.Click += ReindexButton_Click;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(_scanButton);
        buttons.Children.Add(_reindexButton);
        panel.Children.Add(buttons);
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

    private void LaunchGame_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GameEntry game })
            return;

        if (string.IsNullOrWhiteSpace(game.ExecutablePath) || !File.Exists(game.ExecutablePath))
        {
            MessageBox.Show(
                $"Le fichier de lancement de « {game.Name} » est introuvable.\n\nChemin enregistré : {game.ExecutablePath}",
                "Lumiz Gaming Hub",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        try
        {
            var process = Process.Start(new ProcessStartInfo(game.ExecutablePath)
            {
                UseShellExecute = true,
                WorkingDirectory = !string.IsNullOrWhiteSpace(game.InstallPath) && Directory.Exists(game.InstallPath)
                    ? game.InstallPath
                    : Path.GetDirectoryName(game.ExecutablePath) ?? Environment.CurrentDirectory
            });

            game.LastPlayed = DateTime.Now;
            _libraryService.UpdateGame(game);

            if (process is not null)
                _ = TrackPlayTimeAsync(process, game, DateTime.Now);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, $"Impossible de lancer {game.Name}",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task TrackPlayTimeAsync(Process process, GameEntry game, DateTime startedAt)
    {
        using (process)
        {
            try
            {
                await process.WaitForExitAsync();
                var elapsed = DateTime.Now - startedAt;
                if (elapsed > TimeSpan.Zero)
                {
                    game.PlayTime += elapsed;
                    _libraryService.UpdateGame(game);
                }
            }
            catch (InvalidOperationException)
            {
                // Certains lanceurs externes ne fournissent pas de processus suivi.
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Le jeu peut être lancé via un processus intermédiaire non suivable.
            }
            catch (Exception)
            {
                // Le suivi du temps ne doit jamais interrompre le fonctionnement du launcher.
            }
        }
    }

    private void RemoveGame_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GameEntry game })
            return;

        var answer = MessageBox.Show(
            $"Retirer « {game.Name} » de ta bibliothèque ? Le jeu ne sera pas désinstallé.",
            "Lumiz Gaming Hub",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes)
            return;

        if (_libraryService.RemoveGame(game.Id))
        {
            Games.Remove(game);
            // Retrait volontaire : la surveillance d'arrière-plan ne doit
            // pas ré-ajouter ce jeu au prochain tick.
            if (!string.IsNullOrWhiteSpace(game.ExecutablePath))
                _libraryService.IgnoreApplication(game.ExecutablePath, game.Name);
        }
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e) =>
        await RunScanAsync(fullReindex: false);

    private async void ReindexButton_Click(object sender, RoutedEventArgs e)
    {
        if (_scanInProgress)
            return;
        var answer = MessageBox.Show(
            "Réindexer complètement ?\n\n" +
            "Toutes les applications installées seront ré-analysées, y compris " +
            "les jeux déjà dans ta bibliothèque (leurs informations seront " +
            "rafraîchies, ton temps de jeu est conservé).\n\n" +
            "Tes réponses déjà données restent respectées : les applications " +
            "refusées (« non ») ou ignorées ne seront pas reproposées.",
            "Réindexation complète",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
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
        if (_scanButton != null) _scanButton.IsEnabled = false;
        if (_reindexButton != null) _reindexButton.IsEnabled = false;

        try
        {
            LibraryStatusText.Text = "Recherche des applications installées...";

            var applications =
                await _discoveryService.DiscoverApplicationsAsync();

            // Disparitions et retours des jeux connus, sans question.
            GameScanPlanner.ApplyInstalledChanges(applications, _libraryService);

            var candidates = GameScanPlanner.SelectCandidates(
                applications, _libraryService, fullReindex);

            if (candidates.Count == 0)
            {
                RefreshGamesAndReviews();
                MessageBox.Show(
                    "Toutes les applications détectées sont déjà traitées ou présentes dans ta bibliothèque. Rien à réindexer.",
                    "Lumiz Intelligence",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                ((App)Application.Current).OnGameScanCompleted();
                return;
            }

            LibraryStatusText.Text =
                $"{candidates.Count} application(s) à analyser...";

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

            int added = 0;
            int ignored = 0;
            int uncertain = 0;

            foreach (var result in results)
            {
                var application = result.Application;
                var recognition = result.Recognition;
                string path = application.ExecutablePath;
                bool alreadyInLibrary = _libraryService.Data.Games.Any(game =>
                    string.Equals(
                        LumizDatabase.NormalizePath(game.ExecutablePath),
                        LumizDatabase.NormalizePath(path),
                        StringComparison.Ordinal));

                if (recognition.Decision == GameRecognitionDecision.NotGame)
                {
                    // Un jeu déjà en bibliothèque n'est jamais retiré ni
                    // ignoré automatiquement par une réindexation.
                    if (!alreadyInLibrary)
                    {
                        _libraryService.IgnoreApplication(path, application.Name);
                        ignored++;
                    }
                    continue;
                }

                // Les correspondances très fiables sont ajoutées (ou
                // rafraîchies en réindexation) sans interrompre le scan.
                if (recognition.Decision == GameRecognitionDecision.Game &&
                    recognition.Confidence >= 0.95 &&
                    recognition.MatchedGame is { } confirmedGame)
                {
                    if (_libraryService.AddOrUpdateGame(confirmedGame))
                        added++;
                    continue;
                }

                if (alreadyInLibrary)
                    continue;

                // Les cas ambigus sont reportés (jamais re-notifiés) et
                // répondables dans « À vérifier », jamais une fenêtre bloquante.
                bool wasDeferred = _libraryService.IsDeferred(path);
                _libraryService.DeferApplication(path, application.Name);
                uncertain++;

                if (!wasDeferred)
                    NotificationCenter.Publish(
                        LumizDatabase.Shared,
                        $"Vérification nécessaire : {application.Name}",
                        recognition.Reason,
                        dedupeKey: "game-review:" + path.ToLowerInvariant());
            }

            RefreshGamesAndReviews();
            ((App)Application.Current).OnGameScanCompleted();

            MessageBox.Show(
                $"Analyse terminée !\n\n" +
                $"Jeux ajoutés : {added}\n" +
                $"Applications ignorées : {ignored}\n" +
                $"Correspondances à vérifier : {uncertain}",
                "Lumiz Intelligence",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            LibraryStatusText.Text = "Une erreur est survenue pendant le scan.";

            MessageBox.Show(
                ex.Message,
                "Lumiz Intelligence",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _scanInProgress = false;
            if (_scanButton != null) _scanButton.IsEnabled = true;
            if (_reindexButton != null) _reindexButton.IsEnabled = true;
        }
    }
}
