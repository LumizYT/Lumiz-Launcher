
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using LumizLauncher.Modules.GamingHub.Services.LaunchBox;

namespace LumizLauncher.Modules.GamingHub.Views;

public partial class GamingHubView : UserControl
{
    public ObservableCollection<GameEntry> Games { get; } = new();

    private readonly ApplicationDiscoveryService _discoveryService = new();
    private readonly GameLibraryService _libraryService = new();

    private Button? _scanButton;
    private bool _initialized;
    private bool _scanInProgress;

    public GamingHubView()
    {
        InitializeComponent();

        Loaded += GamingHubView_Loaded;
    }

    private void GamingHubView_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
            return;

        _initialized = true;

        try
        {
            // Chargement de la bibliothèque sauvegardée.
            _libraryService.Load();

            Games.Clear();

            foreach (var game in _libraryService.Data.Games)
                Games.Add(game);

            LibraryStatusText.Text = Games.Count == 0
                ? "Ta bibliothèque est prête à être remplie."
                : $"{Games.Count} jeu(x) dans ta bibliothèque.";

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

        _scanButton = new Button
        {
            Content = "DÉTECTER MES JEUX",
            Margin = new Thickness(0, 12, 0, 0),
            Padding = new Thickness(14, 8, 14, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(Color.FromRgb(35, 48, 65)),
            Foreground = new SolidColorBrush(Color.FromRgb(231, 220, 201)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            BorderThickness = new Thickness(1),
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Cursor = System.Windows.Input.Cursors.Hand
        };

        _scanButton.Click += ScanButton_Click;

        panel.Children.Add(_scanButton);
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        if (_scanInProgress)
            return;

        _scanInProgress = true;

        if (_scanButton != null)
            _scanButton.IsEnabled = false;

        try
        {
            LibraryStatusText.Text = "Recherche des applications installées...";

            var applications =
                await _discoveryService.DiscoverApplicationsAsync();

            // On exclut les applications déjà ajoutées,
            // ignorées ou reportées.
            var candidates = applications
                .Where(app =>
                    !string.IsNullOrWhiteSpace(app.ExecutablePath))
                .Where(app =>
                    !_libraryService.IsIgnored(app.ExecutablePath))
                .Where(app =>
                    !_libraryService.IsDeferred(app.ExecutablePath))
                .Where(app =>
                    !_libraryService.Data.Games.Any(game =>
                        string.Equals(
                            game.ExecutablePath,
                            app.ExecutablePath,
                            StringComparison.OrdinalIgnoreCase)))
                .ToList();

            if (candidates.Count == 0)
            {
                LibraryStatusText.Text =
                    "Aucune nouvelle application à analyser.";

                MessageBox.Show(
                    "Toutes les applications détectées sont déjà traitées ou présentes dans ta bibliothèque.",
                    "Lumiz Intelligence",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            LibraryStatusText.Text =
                $"{candidates.Count} application(s) à analyser...";

            var databaseService = new LaunchBoxDatabaseService();

var catalogService = new LaunchBoxGameCatalogService();

var recognitionService =
    new GameRecognitionService(databaseService, catalogService);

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
            int deferred = 0;

            foreach (var result in results)
            {
                var application = result.Application;
                var recognition = result.Recognition;

                string path = application.ExecutablePath;

                // Une application identifiée comme n'étant pas un jeu
                // ne nécessite pas de confirmation.
                if (recognition.Decision == GameRecognitionDecision.NotGame)
                {
                    _libraryService.IgnoreApplication(path);
                    ignored++;
                    continue;
                }

                var gameToShow = recognition.MatchedGame ?? application;

                var confirmation = new GameConfirmationWindow(
                    gameToShow,
                    recognition)
                {
                    Owner = Window.GetWindow(this)
                };

                confirmation.ShowDialog();

                switch (confirmation.UserDecision)
                {
                    case GameUserDecision.Add:
                    {
                        var game = recognition.MatchedGame ?? application;

                        if (_libraryService.AddGame(game))
                        {
                            Games.Add(game);
                            added++;
                        }

                        break;
                    }

                    case GameUserDecision.Ignore:
                        _libraryService.IgnoreApplication(path);
                        ignored++;
                        break;

                    case GameUserDecision.Later:
                        _libraryService.DeferApplication(path);
                        deferred++;
                        break;
                }
            }

            LibraryStatusText.Text =
                $"{Games.Count} jeu(x) dans ta bibliothèque.";

            MessageBox.Show(
                $"Analyse terminée !\n\n" +
                $"Jeux ajoutés : {added}\n" +
                $"Applications ignorées : {ignored}\n" +
                $"Applications reportées : {deferred}",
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

            if (_scanButton != null)
                _scanButton.IsEnabled = true;
        }
    }
}
