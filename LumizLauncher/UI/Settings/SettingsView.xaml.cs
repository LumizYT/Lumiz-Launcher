using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using LumizLauncher.Core.Data;
using LumizLauncher.Core.Services;
using LumizLauncher.Infrastructure.Windows;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using LumizLauncher.Modules.GamingHub.Services.Metadata;
using LumizLauncher.UI.Dialogs;

namespace LumizLauncher.UI.Settings;

public partial class SettingsView : UserControl
{
    private readonly TranslateTransform _settingsOffset = new();
    private static readonly Duration NavigationDuration =
        new(TimeSpan.FromMilliseconds(190));

    private string DataDirectory => LumizDatabase.DefaultRootDirectory;

    // Génération de navigation : seul le dernier clic applique sa
    // transition, les clics rapides ne s'empilent plus (v0.7.2).
    private int _navigationGeneration;

    public SettingsView()
    {
        InitializeComponent();
        SettingsContent.RenderTransform = _settingsOffset;
        UpdateCategoryHighlight("Général");
        ShowCategory("Général", "Démarrage, surveillance des nouveaux jeux et bibliothèque : de vrais réglages, appliqués immédiatement.");
    }

    /// <summary>
    /// Transition de catégorie sans traces (v0.7.2) : le contenu est
    /// remplacé immédiatement, seule la nouvelle page entre en fondu.
    /// L'ancien enchaînement fondu sortant → remplacement → fondu
    /// entrant laissait l'autre page visible en transparence pendant
    /// la transition, et les clics rapides empilaient les remplacements
    /// (clignotements, superpositions). À la fin, les horloges
    /// d'animation sont retirées : aucun transform ni opacité animée
    /// ne reste sur l'ancêtre des menus déroulants et cases à cocher,
    /// ce qui faisait clignoter leurs popups.
    /// </summary>
    private void NavigateCategory(UserControl newContent)
    {
        int generation = ++_navigationGeneration;

        // Annuler toute transition en cours avant d'en lancer une autre.
        SettingsContent.BeginAnimation(UIElement.OpacityProperty, null);
        _settingsOffset.BeginAnimation(TranslateTransform.YProperty, null);

        SettingsContent.Content = newContent;
        SettingsContent.Opacity = 0;
        _settingsOffset.Y = 10;

        var fadeIn = new DoubleAnimation(0, 1, NavigationDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var slideIn = new DoubleAnimation(10, 0, NavigationDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        fadeIn.Completed += (_, _) =>
        {
            if (generation != _navigationGeneration) return;
            // Retirer les horloges : retour à des valeurs locales
            // franches, plus aucun calque animé sous les popups.
            SettingsContent.BeginAnimation(UIElement.OpacityProperty, null);
            _settingsOffset.BeginAnimation(TranslateTransform.YProperty, null);
            SettingsContent.Opacity = 1;
            _settingsOffset.Y = 0;
        };

        SettingsContent.BeginAnimation(UIElement.OpacityProperty, fadeIn);
        _settingsOffset.BeginAnimation(TranslateTransform.YProperty, slideIn);
    }

    private TextBlock CreateText(string text, double size, Brush color, FontWeight weight)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = color,
            FontWeight = weight,
            TextWrapping = TextWrapping.Wrap
        };
    }

    private Border CreateCard(UIElement content)
    {
        return new Border
        {
            Background = (Brush)FindResource("LumizCard"),
            BorderBrush = (Brush)FindResource("LumizBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(18),
            Margin = new Thickness(0, 0, 0, 12),
            Child = content
        };
    }

    private void AddSection(StackPanel panel, string title, string description)
    {
        var stack = new StackPanel();
        stack.Children.Add(CreateText(title, 12,
            (Brush)FindResource("LumizText"), FontWeights.SemiBold));
        stack.Children.Add(CreateText(description, 10,
            (Brush)FindResource("LumizSecondaryText"), FontWeights.Normal));
        stack.Children[1].SetValue(FrameworkElement.MarginProperty, new Thickness(0, 6, 0, 0));
        panel.Children.Add(CreateCard(stack));
    }

    /// <summary>
    /// Interrupteur d'arrière-plan persisté dans lumiz.db (table settings).
    /// Coché/décoché écrit immédiatement la préférence et applique l'effet.
    /// </summary>
    private Border CreateBackgroundToggle(
        string title, string description, bool isChecked, Action<bool> onChanged)
    {
        var stack = new StackPanel();
        var checkBox = new CheckBox
        {
            Content = title,
            IsChecked = isChecked,
            Foreground = (Brush)FindResource("LumizText"),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold
        };
        checkBox.Checked += (_, _) => onChanged(true);
        checkBox.Unchecked += (_, _) => onChanged(false);
        stack.Children.Add(checkBox);
        var text = CreateText(description, 10,
            (Brush)FindResource("LumizSecondaryText"), FontWeights.Normal);
        text.Margin = new Thickness(24, 6, 0, 0);
        stack.Children.Add(text);
        return CreateCard(stack);
    }

    private void AddBackgroundSettings(StackPanel panel)
    {
        LumizDatabase database;
        try
        {
            database = LumizDatabase.Shared;
        }
        catch (Exception)
        {
            AddSection(panel, "Arrière-plan",
                "Réglages indisponibles : la base locale n'a pas pu être ouverte.");
            return;
        }
        bool firstScanDone = BackgroundPreferences.HasCompletedFirstGameScan(database);

        panel.Children.Add(CreateBackgroundToggle(
            "Démarrer avec Windows",
            firstScanDone
                ? $"{AppIdentity.DefaultDisplayName} démarre réduit dans la zone de notification, " +
                  "prêt à surveiller les nouveaux jeux."
                : "S'activera après le premier enregistrement des jeux dans le Gaming Hub.",
            BackgroundPreferences.IsAutostartEnabled(database),
            enabled =>
            {
                BackgroundPreferences.SetAutostartEnabled(database, enabled);
                AutostartService.ApplyPreference(database);
            }));

        panel.Children.Add(CreateBackgroundToggle(
            "Surveiller les nouveaux jeux en arrière-plan",
            "Vérification périodique et au retour de veille, " +
            "après le premier enregistrement. Un jeu certain est ajouté " +
            "automatiquement ; en cas de doute, tu reçois une notification " +
            "dans l'app (et Windows si activée dans Notifications), sans ajout.",
            BackgroundPreferences.IsWatchEnabled(database),
            enabled => BackgroundPreferences.SetWatchEnabled(database, enabled)));

        panel.Children.Add(CreateIntervalSelector(database));

    }

    /// <summary>
    /// Intervalle de vérification des nouveaux jeux, persisté en base :
    /// le changement réveille immédiatement la surveillance, qui
    /// recalcule son échéance sans redémarrer l'app (v0.7.1).
    ///
    /// v0.7.4 : rangée de boutons d'options à clic direct, plus de
    /// menu déroulant. Le ComboBox ne prenait pas le choix de Liam en
    /// conditions réelles (15 minutes restait affiché 30, paramètre
    /// non appliqué, malgré la persistance à SelectionChanged et à la
    /// fermeture du popup en v0.7.2) alors que la base écrivait et
    /// relisait correctement. Ici le clic écrit, relit la valeur
    /// réellement persistée, et l'affichage (bouton actif + texte
    /// d'état) suit cette valeur relue : aucun popup, aucun
    /// réalignement ne peut écraser le choix.
    /// </summary>
    private Border CreateIntervalSelector(LumizDatabase database)
    {
        var stack = new StackPanel();
        stack.Children.Add(CreateText(
            "Intervalle de vérification des nouveaux jeux", 12,
            (Brush)FindResource("LumizText"), FontWeights.SemiBold));

        var optionsPanel = new WrapPanel
        {
            Margin = new Thickness(0, 10, 0, 0)
        };
        var status = CreateText(
            "", 10, (Brush)FindResource("LumizSecondaryText"),
            FontWeights.Normal);
        status.Margin = new Thickness(0, 8, 0, 0);

        var optionButtons = new List<(int Minutes, Button Button)>();

        // L'affichage suit toujours la valeur relue en base, jamais
        // un état local : à l'ouverture, au retour sur la page (la
        // vue est reconstruite) et après chaque clic.
        void RefreshSelection(int persistedMinutes)
        {
            foreach (var (minutes, button) in optionButtons)
            {
                button.Style = (Style)FindResource(
                    minutes == persistedMinutes
                        ? "LumizPrimaryButtonStyle"
                        : "LumizButtonStyle");
            }
            status.Text = WatchIntervalSelector.StatusTextFor(persistedMinutes);
        }

        foreach (var option in WatchIntervalSelector.Options)
        {
            int minutes = option.Minutes;
            var button = new Button
            {
                Content = WatchIntervalSelector.ShortLabelFor(minutes),
                Padding = new Thickness(16, 8, 16, 8),
                Margin = new Thickness(0, 0, 8, 8),
                ToolTip = option.Label
            };
            button.Click += (_, _) =>
            {
                int persisted = WatchIntervalSelector.Select(database, minutes);
                RefreshSelection(persisted);
            };
            optionButtons.Add((minutes, button));
            optionsPanel.Children.Add(button);
        }

        RefreshSelection(WatchIntervalSelector.CurrentMinutes(database));

        stack.Children.Add(optionsPanel);
        stack.Children.Add(status);
        return CreateCard(stack);
    }

    private void AddNotificationSettings(StackPanel panel)
    {
        LumizDatabase database;
        try { database = LumizDatabase.Shared; }
        catch (Exception)
        {
            AddSection(panel, "Notifications",
                "Réglages indisponibles : la base locale n'a pas pu être ouverte.");
            return;
        }

        panel.Children.Add(CreateBackgroundToggle(
            "Notifications Windows",
            "Fenêtre Windows quand un nouveau jeu demande ton avis. " +
            "Désactivée, tout reste dans le centre de notifications de l'app.",
            BackgroundPreferences.IsWindowsNotificationsEnabled(database),
            enabled => BackgroundPreferences.SetWindowsNotificationsEnabled(database, enabled)));

        AddSection(panel, "Centre de notifications",
            "Les notifications des modules apparaissent dans le panneau accessible depuis la cloche de la barre supérieure. Lue ou effacée, une notification disparaît et ne revient jamais.");

        var clear = new Button
        {
            Content = "Effacer l'historique des notifications",
            Style = (Style)FindResource("LumizButtonStyle"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 12)
        };
        clear.Click += (_, _) =>
        {
            // Efface l'historique en base ET à l'écran (v0.8.1 :
            // avant, les cartes restaient affichées jusqu'au
            // redémarrage). Les clés anti-doublon sont conservées en
            // base, rien ne sera re-signalé.
            NotificationCenter.ClearHistory(database);
            clear.Content = "Historique effacé";
            clear.IsEnabled = false;
        };
        panel.Children.Add(clear);
    }

    private void ShowCategory(string title, string description)
    {
        var panel = new StackPanel();
        panel.Children.Add(CreateText(title, 30,
            (Brush)FindResource("LumizText"), FontWeights.Bold));
        var intro = CreateText(description, 13,
            (Brush)FindResource("LumizSecondaryText"), FontWeights.Normal);
        intro.Margin = new Thickness(0, 8, 0, 22);
        panel.Children.Add(intro);

        switch (title)
        {
            case "Notifications":
                AddNotificationSettings(panel);
                break;

            default: // Général : démarrage, surveillance Gaming Hub et
                     // informations, fusionnés en une seule zone (v0.7.1,
                     // les anciennes zones Général et Gaming Hub étaient
                     // quasi identiques).
                AddBackgroundSettings(panel);
                AddLibrarySection(panel);
                AddApiCredentialsSection(panel);
                AddSection(panel, "Développeur", "Laboratoire Lumiz");
                AddSection(panel, "Version de l'application",
                    $"{DisplayNameService.Load(DataDirectory)} · {Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)}");
                AddSection(panel, "Données locales", DataDirectory);
                var openFolder = new Button
                {
                    Content = "Ouvrir le dossier des données",
                    Style = (Style)FindResource("LumizButtonStyle"),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 0, 0, 12)
                };
                openFolder.Click += (_, _) =>
                {
                    Directory.CreateDirectory(DataDirectory);
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{DataDirectory}\"")
                    {
                        UseShellExecute = true
                    });
                };
                panel.Children.Add(openFolder);
#if PUBLIC_LAUNCHER
                AddBugReportSection(panel);
#else
                AddBugAdminSection(panel);
#endif
                AddResetSection(panel);
                AddUninstallSection(panel);
                break;
        }

        NavigateCategory(new UserControl { Content = panel });
    }

    /// <summary>
    /// Bibliothèque et reconnaissance, avec le bouton discret
    /// « Ajouter un jeu… » demandé par Liam (v0.8.4) : caché ici
    /// dans les Paramètres, pour les jeux hors vrais stores que la
    /// détection automatique rate. Sélecteur exe/raccourci ou
    /// dossier, nom prérempli modifiable, recherche IGDB de la
    /// jaquette, confirmation, ajout durable jamais retiré par un
    /// scan. Doublon détecté sans écraser l'entrée existante.
    /// </summary>
    private void AddLibrarySection(StackPanel panel)
    {
        var stack = new StackPanel();
        stack.Children.Add(CreateText(
            "Bibliothèque et reconnaissance", 12,
            (Brush)FindResource("LumizText"), FontWeights.SemiBold));
        var description = CreateText(
            "Bibliothèque locale incrémentale : les jeux enregistrés et " +
            "tes réponses (oui / non / ignorer / reporter) sont conservés " +
            "sans réindexation. Les correspondances IGDB certaines sont " +
            "ajoutées automatiquement, les doutes te sont signalés sans " +
            "ajout. Un jeu que la détection rate (hors vrais stores) peut " +
            "être ajouté à la main : il ne sera jamais retiré par un scan.",
            10, (Brush)FindResource("LumizSecondaryText"), FontWeights.Normal);
        description.Margin = new Thickness(0, 6, 0, 12);
        stack.Children.Add(description);

        var status = CreateText(
            "", 10, (Brush)FindResource("LumizSecondaryText"),
            FontWeights.Normal);
        status.Margin = new Thickness(0, 8, 0, 0);

        var buttons = new WrapPanel();
        var addFile = new Button
        {
            Content = "Ajouter un jeu…",
            Style = (Style)FindResource("LumizButtonStyle"),
            Margin = new Thickness(0, 0, 8, 0)
        };
        addFile.Click += async (_, _) =>
        {
            var dialog = new OpenFileDialog
            {
                Title = "Choisir l'exécutable ou le raccourci du jeu",
                Filter = "Jeu (*.exe;*.lnk;*.url;*.bat;*.cmd)|*.exe;*.lnk;*.url;*.bat;*.cmd" +
                         "|Tous les fichiers (*.*)|*.*",
                CheckFileExists = true
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true)
                await AddManualGameAsync(dialog.FileName, status);
        };
        buttons.Children.Add(addFile);

        var addFolder = new Button
        {
            Content = "Ajouter depuis un dossier…",
            Style = (Style)FindResource("LumizButtonStyle")
        };
        addFolder.Click += async (_, _) =>
        {
            var dialog = new OpenFolderDialog
            {
                Title = "Choisir le dossier du jeu"
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true)
                await AddManualGameAsync(dialog.FolderName, status);
        };
        buttons.Children.Add(addFolder);

        // Jaquette manuelle (v0.9.9, demande de Liam : à côté de
        // « Ajouter un jeu », pour les jeux sans jaquette) : image
        // locale, URL https, ou recherche IGDB/SteamGridDB.
        var addCover = new Button
        {
            Content = "Ajouter une jaquette…",
            Style = (Style)FindResource("LumizButtonStyle"),
            Margin = new Thickness(8, 0, 0, 0)
        };
        addCover.Click += async (_, _) => await AddManualCoverAsync(status);
        buttons.Children.Add(addCover);

        // Retrait déplacé ici (v10.0) : plus de bouton Retirer sur
        // les plaquettes. Liste des jeux, clic = confirmation puis
        // retrait durable (réponse ignorée, jamais ré-ajouté).
        var removeGame = new Button
        {
            Content = "Retirer un jeu…",
            Style = (Style)FindResource("LumizButtonStyle"),
            Margin = new Thickness(8, 0, 0, 0)
        };
        removeGame.Click += (_, _) => RemoveGameFromSettings(status);
        buttons.Children.Add(removeGame);
        stack.Children.Add(buttons);
        stack.Children.Add(status);
        panel.Children.Add(CreateCard(stack));
    }


    /// <summary>Retrait d'un jeu depuis Paramètres (v10.0).</summary>
    private void RemoveGameFromSettings(TextBlock status)
    {
        var library = new GameLibraryService(LumizDatabase.Shared);
        library.Load();
        var games = library.Data.Games
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        if (games.Count == 0)
        {
            AppDialog.ShowInformation(Window.GetWindow(this),
                "Retirer un jeu", "Ta bibliothèque est vide.");
            return;
        }
        int? index = AppDialog.Choose(Window.GetWindow(this),
            "Retirer un jeu",
            "Choisis le jeu à retirer de ta bibliothèque :",
            games.Select(g => g.Name).ToList());
        if (index is null) return;
        var game = games[index.Value];
        if (!AppDialog.Confirm(Window.GetWindow(this),
                "Retirer un jeu",
                $"Retirer « {game.Name} » de ta bibliothèque ?\n\n" +
                "Le jeu ne sera pas désinstallé. Ta réponse est " +
                "enregistrée durablement : la surveillance ne le " +
                "ré-ajoutera pas.",
                confirmLabel: "Retirer", cancelLabel: "Annuler",
                danger: true))
            return;
        if (library.RemoveGame(game.Id))
        {
            if (!string.IsNullOrWhiteSpace(game.ExecutablePath))
                library.IgnoreApplication(game.ExecutablePath, game.Name);
            status.Text = $"« {game.Name} » retiré de ta bibliothèque.";
        }
    }

    /// <summary>
    /// Configuration intégrée des clés API (v0.9.8, correctif racine
    /// du refus d'authentification du 24/12) : IGDB Client ID/Secret
    /// et SteamGridDB, champs masqués, nettoyage des guillemets/
    /// espaces collés, stockage DPAPI CurrentUser propre à cette
    /// saveur, appliqué sans redémarrage. Anciens user secrets des
    /// deux saveurs lus en repli. Boutons de test avec cause exacte
    /// (étape, HTTP, message serveur assaini), aucun secret affiché
    /// ni journalisé. Après enregistrement/test réussi, caches
    /// négatifs invalidés : scan = retry candidats + jaquettes.
    /// </summary>
    private void AddApiCredentialsSection(StackPanel panel)
    {
        var stack = new StackPanel();
        stack.Children.Add(CreateText(
            "Clés API (IGDB / SteamGridDB)", 12,
            (Brush)FindResource("LumizText"), FontWeights.SemiBold));
        var description = CreateText(
            "IGDB reconnaît tes jeux (application confidentielle Twitch, " +
            "dev.twitch.tv/console/apps), SteamGridDB fournit des " +
            "jaquettes en repli (steamgriddb.com, profil → API). " +
            "Colle les valeurs ici : elles restent sur cet ordinateur, " +
            "chiffrées pour ton compte Windows, propres à cette " +
            "version de l'app, et s'appliquent sans redémarrage. " +
            "Ne les colle jamais dans un chat. Les anciennes clés " +
            "user secrets sont encore lues en repli si un champ est vide.",
            10, (Brush)FindResource("LumizSecondaryText"), FontWeights.Normal);
        description.Margin = new Thickness(0, 6, 0, 12);
        stack.Children.Add(description);

        ApiCredentials current;
        ApiCredentials stored;
        try
        {
            current = GameMetadataServices.CurrentCredentials();
            stored = GameMetadataServices.CredentialsStore.LoadStored();
        }
        catch (Exception)
        {
            current = ApiCredentials.Empty;
            stored = ApiCredentials.Empty;
        }

        var status = CreateText("", 10,
            (Brush)FindResource("LumizSecondaryText"), FontWeights.Normal);
        status.Margin = new Thickness(0, 10, 0, 0);

        string StateLine(string label, string? effective, string? integrated) =>
            effective is null
                ? $"{label} : absente."
                : integrated is not null
                    ? $"{label} : enregistrée ici (chiffrée)."
                    : $"{label} : trouvée dans les anciens user secrets (repli).";

        void RefreshStatus(string? prefix = null)
        {
            ApiCredentials eff = GameMetadataServices.CurrentCredentials();
            ApiCredentials sto =
                GameMetadataServices.CredentialsStore.LoadStored();
            status.Text = (prefix is null ? string.Empty : prefix + "\n") +
                StateLine("IGDB Client ID", eff.IgdbClientId, sto.IgdbClientId) + "\n" +
                StateLine("IGDB Client Secret", eff.IgdbClientSecret, sto.IgdbClientSecret) + "\n" +
                StateLine("SteamGridDB", eff.SteamGridDbApiKey, sto.SteamGridDbApiKey);
        }

        PasswordBox MakeField(string label, bool hasEffective)
        {
            var caption = CreateText(label, 10,
                (Brush)FindResource("LumizSecondaryText"),
                FontWeights.SemiBold);
            caption.Margin = new Thickness(0, 8, 0, 4);
            stack.Children.Add(caption);
            var box = new PasswordBox
            {
                PasswordChar = '•',
                FontSize = 12,
                Padding = new Thickness(10, 8, 10, 8),
                Background = (Brush)FindResource("LumizInset"),
                Foreground = (Brush)FindResource("LumizText"),
                BorderBrush = (Brush)FindResource("LumizBorder"),
                BorderThickness = new Thickness(1),
                ToolTip = hasEffective
                    ? "Valeur déjà présente (masquée) : laisse vide pour la garder, colle une nouvelle valeur pour la remplacer."
                    : "Colle la valeur ici (masquée)."
            };
            stack.Children.Add(box);
            return box;
        }

        PasswordBox igdbId = MakeField(
            "IGDB — Client ID (Twitch)", current.IgdbClientId is not null);
        PasswordBox igdbSecret = MakeField(
            "IGDB — Client Secret (Twitch)", current.IgdbClientSecret is not null);
        PasswordBox steamGrid = MakeField(
            "SteamGridDB — clé API", current.SteamGridDbApiKey is not null);

        var hint = CreateText(
            "Champ laissé vide = valeur actuelle gardée. Guillemets et " +
            "espaces collés par erreur sont nettoyés automatiquement.",
            10, (Brush)FindResource("LumizMutedText"), FontWeights.Normal);
        hint.Margin = new Thickness(0, 8, 0, 12);
        stack.Children.Add(hint);

        // Valeur à enregistrer : saisie nettoyée si présente, sinon
        // valeur intégrée actuelle (jamais le repli recopié en dur).
        ApiCredentials PendingCredentials()
        {
            ApiCredentials sto =
                GameMetadataServices.CredentialsStore.LoadStored();
            string? Pick(PasswordBox box, string? kept) =>
                CredentialCleaner.Clean(box.Password) ?? kept;
            return new ApiCredentials(
                Pick(igdbId, sto.IgdbClientId),
                Pick(igdbSecret, sto.IgdbClientSecret),
                Pick(steamGrid, sto.SteamGridDbApiKey));
        }

        bool SavePending()
        {
            try
            {
                GameMetadataServices.SaveCredentials(PendingCredentials());
                igdbId.Clear(); igdbSecret.Clear(); steamGrid.Clear();
                return true;
            }
            catch (Exception ex)
            {
                status.Text = "Enregistrement impossible : " + ex.Message;
                return false;
            }
        }

        var buttons = new WrapPanel();
        Button MakeButton(string label, bool primary = false)
        {
            var button = new Button
            {
                Content = label,
                Style = (Style)FindResource(primary
                    ? "LumizPrimaryButtonStyle" : "LumizButtonStyle"),
                Margin = new Thickness(0, 0, 8, 8)
            };
            buttons.Children.Add(button);
            return button;
        }

        Button save = MakeButton("Enregistrer les clés", primary: true);
        save.Click += (_, _) =>
        {
            if (SavePending())
                RefreshStatus(
                    "Clés enregistrées et appliquées sans redémarrage. " +
                    "Teste IGDB / SteamGridDB, puis refais un scan : " +
                    "les candidats conservés seront retentés.");
        };

        Button testIgdb = MakeButton("Tester IGDB");
        testIgdb.Click += async (_, _) =>
        {
            if (!SavePending()) return;
            testIgdb.IsEnabled = false;
            status.Text = "Test IGDB en cours (jeton Twitch, puis API IGDB)…";
            try
            {
                ApiTestResult result = await GameMetadataServices
                    .CreateIgdbService().TestConnectionAsync();
                RefreshStatus(result.Message);
            }
            catch (Exception ex)
            {
                status.Text = "Test IGDB impossible : " + ex.Message;
            }
            finally { testIgdb.IsEnabled = true; }
        };

        Button testSteamGrid = MakeButton("Tester SteamGridDB");
        testSteamGrid.Click += async (_, _) =>
        {
            if (!SavePending()) return;
            testSteamGrid.IsEnabled = false;
            status.Text = "Test SteamGridDB en cours…";
            try
            {
                ApiTestResult result = await GameMetadataServices
                    .CreateSteamGridDbService().TestConnectionAsync();
                RefreshStatus(result.Message);
            }
            catch (Exception ex)
            {
                status.Text = "Test SteamGridDB impossible : " + ex.Message;
            }
            finally { testSteamGrid.IsEnabled = true; }
        };

        stack.Children.Add(buttons);
        stack.Children.Add(status);
        RefreshStatus();
        panel.Children.Add(CreateCard(stack));
    }

    private async Task AddManualGameAsync(string chosenPath, TextBlock status)
    {
        string suggested = ManualGameAddService.SuggestName(chosenPath);
        string? name = PromptGameName(suggested, chosenPath);
        if (name is null)
            return; // annulé : rien n'est ajouté

        var candidate = ManualGameAddService.BuildCandidate(
            chosenPath, name,
            resolveShortcut: ResolveManualShortcut);
        if (candidate is null)
        {
            AppDialog.ShowWarning(Window.GetWindow(this),
                "Ajouter un jeu",
                "Aucun exécutable de jeu réel trouvé à cet endroit.\n\n" +
                chosenPath);
            return;
        }

        status.Text = $"Recherche IGDB pour « {candidate.Name} »…";
        GameEntry enriched = candidate;
        try
        {
            enriched = await GameMetadataServices.CreateRecognitionService()
                .EnrichManualCandidateAsync(candidate);
        }
        catch (Exception)
        {
            // IGDB injoignable ou clés absentes : l'ajout manuel reste
            // possible, jaquette placeholder propre dans le Gaming Hub.
            enriched = candidate;
        }

        string coverLine = enriched.HasCover
            ? "Jaquette IGDB trouvée."
            : "Aucune jaquette IGDB : placeholder propre dans le Gaming Hub.";
        if (!AppDialog.Confirm(Window.GetWindow(this),
                "Ajouter un jeu",
                $"Ajouter « {enriched.Name} » à ta bibliothèque ?\n\n" +
                $"Lancement : {enriched.ExecutablePath}\n{coverLine}\n\n" +
                "Il ne sera jamais retiré par un scan automatique.",
                confirmLabel: "Ajouter", cancelLabel: "Annuler",
                defaultConfirm: true))
        {
            status.Text = "Ajout annulé.";
            return;
        }

        var library = new GameLibraryService(LumizDatabase.Shared);
        library.Load();
        var outcome = ManualGameAddService.AddConfirmed(library, enriched);
        status.Text = outcome switch
        {
            ManualAddOutcome.Added =>
                $"« {enriched.Name} » ajouté à ta bibliothèque (Gaming Hub).",
            ManualAddOutcome.AlreadyInLibrary =>
                $"« {enriched.Name} » était déjà dans ta bibliothèque : " +
                "doublon évité, entrée existante protégée.",
            ManualAddOutcome.SelfApplication =>
                "C'est cette application elle-même : elle n'est jamais " +
                "ajoutée comme jeu.",
            _ => "Ajout impossible : chemin non lançable."
        };
    }


    /// <summary>
    /// Jaquette manuelle (v0.9.9) : choix d'un jeu sans jaquette,
    /// puis source — image locale choisie, URL https, ou recherche
    /// automatique IGDB puis SteamGridDB. Contenu validé par
    /// signature d'image, copié dans Covers, appliqué immédiatement
    /// et persisté ; un échec ne touche pas la jaquette actuelle.
    /// </summary>
    private async Task AddManualCoverAsync(TextBlock status)
    {
        var library = new GameLibraryService(LumizDatabase.Shared);
        library.Load();
        library.MergeDuplicateGames();
        var withoutCover = ManualCoverService.GamesWithoutCover(library.Data.Games);
        if (withoutCover.Count == 0)
        {
            AppDialog.ShowInformation(Window.GetWindow(this),
                "Ajouter une jaquette",
                "Tous les jeux de ta bibliothèque ont déjà une jaquette.");
            return;
        }

        int? gameIndex = AppDialog.Choose(Window.GetWindow(this),
            "Ajouter une jaquette",
            "Choisis le jeu sans jaquette :",
            withoutCover.Select(g => g.Name).ToList());
        if (gameIndex is null)
            return;
        var game = withoutCover[gameIndex.Value];

        int? source = AppDialog.Choose(Window.GetWindow(this),
            "Ajouter une jaquette",
            $"Jaquette pour « {game.Name} » : d'où vient l'image ?",
            new[]
            {
                "Image sur cet ordinateur…",
                "Depuis une URL (https)…",
                "Rechercher automatiquement (IGDB / SteamGridDB)"
            });
        if (source is null)
            return;

        var covers = new ManualCoverService(GameMetadataServices.CoversDirectory);
        string? coverPath = null;
        try
        {
            switch (source.Value)
            {
                case 0:
                {
                    var dialog = new OpenFileDialog
                    {
                        Title = $"Image de jaquette pour {game.Name}",
                        Filter = "Images (*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp)" +
                                 "|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp" +
                                 "|Tous les fichiers (*.*)|*.*",
                        CheckFileExists = true
                    };
                    if (dialog.ShowDialog(Window.GetWindow(this)) != true)
                        return;
                    coverPath = covers.SetCoverFromLocalFile(game, dialog.FileName);
                    break;
                }
                case 1:
                {
                    string? url = AppDialog.Prompt(Window.GetWindow(this),
                        "Ajouter une jaquette",
                        "URL https de l'image de jaquette", string.Empty,
                        confirmLabel: "Télécharger");
                    if (url is null)
                        return;
                    status.Text = $"Téléchargement de la jaquette de « {game.Name} »…";
                    coverPath = await covers.SetCoverFromUrlAsync(game, url);
                    break;
                }
                default:
                {
                    status.Text =
                        $"Recherche de jaquette pour « {game.Name} » (IGDB / SteamGridDB)…";
                    // IGDB d'abord (métadonnées + URL de couverture),
                    // puis cache IGDB → SteamGridDB par le nom.
                    var enriched = await GameMetadataServices
                        .CreateRecognitionService()
                        .EnrichManualCandidateAsync(game);
                    if (!string.IsNullOrWhiteSpace(enriched.CoverImageUrl))
                        game.CoverImageUrl = enriched.CoverImageUrl;
                    coverPath = await GameMetadataServices
                        .CreateCoverCacheService().EnsureCoverAsync(game);
                    if (coverPath is not null)
                        game.CoverImagePath = coverPath;
                    break;
                }
            }
        }
        catch (Exception)
        {
            coverPath = null;
        }

        if (coverPath is null)
        {
            status.Text =
                $"Aucune jaquette valide trouvée pour « {game.Name} » : " +
                "essaie une autre image ou une autre URL.";
            return;
        }
        library.UpdateGame(game);
        status.Text = $"Jaquette ajoutée pour « {game.Name} » (Gaming Hub).";
    }

    /// <summary>Nom prérempli, modifiable, avant confirmation (dialogue propre v0.9.0).</summary>
    private string? PromptGameName(string suggested, string chosenPath) =>
        AppDialog.Prompt(Window.GetWindow(this), "Ajouter un jeu",
            "Nom du jeu\n" + chosenPath, suggested);

    /// <summary>Cible d'un raccourci .lnk (COM) ou .url choisi à la main.</summary>
    private static string? ResolveManualShortcut(string shortcutPath)
    {
        try
        {
            if (shortcutPath.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
            {
                var parsed = GameLibraryDiscoveryRules.ParseUrlShortcut(
                    ManualGameAddService.SuggestName(shortcutPath),
                    File.ReadAllText(shortcutPath));
                return parsed?.TargetPath;
            }
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return null;
            object? shell = Activator.CreateInstance(shellType);
            if (shell is null) return null;
            object? shortcut = shellType.InvokeMember(
                "CreateShortcut",
                System.Reflection.BindingFlags.InvokeMethod,
                null, shell, new object[] { shortcutPath });
            return shortcut?.GetType().InvokeMember(
                "TargetPath",
                System.Reflection.BindingFlags.GetProperty,
                null, shortcut, null) as string;
        }
        catch (Exception)
        {
            return null;
        }
    }


#if PUBLIC_LAUNCHER
    /// <summary>
    /// Bouton « Signalez un bug » (saveur publique uniquement,
    /// v0.9.0) : absent du binaire Liam, code exclu à la
    /// compilation. Formulaire propre, texte utilisateur seulement
    /// (+ version), file locale hors ligne. Voir
    /// docs/bug-report-contract.md.
    /// </summary>
    private void AddBugReportSection(StackPanel panel)
    {
        var stack = new StackPanel();
        stack.Children.Add(CreateText(
            "Signalez un bug", 12,
            (Brush)FindResource("LumizText"), FontWeights.SemiBold));
        var description = CreateText(
            "Un problème ? Décris-le en quelques mots. Seuls ton texte " +
            "et la version de l'app sont envoyés, aucune information " +
            "personnelle, aucun journal.",
            10, (Brush)FindResource("LumizSecondaryText"),
            FontWeights.Normal);
        description.Margin = new Thickness(0, 6, 0, 12);
        stack.Children.Add(description);
        var button = new Button
        {
            Content = "Signalez un bug",
            Style = (Style)FindResource("LumizButtonStyle"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        button.Click += async (_, _) =>
            await BugReportWindow.ShowAsync(Window.GetWindow(this));
        stack.Children.Add(button);
        panel.Children.Add(CreateCard(stack));
    }
#endif

#if !PUBLIC_LAUNCHER
    /// <summary>
    /// Vue admin des bugs signalés (saveur Liam uniquement,
    /// v0.9.1) : voir les rapports de tout le monde en lecture
    /// seule, aucun bouton signaler ici. Code admin exclu du
    /// binaire public à la compilation.
    /// </summary>
    private void AddBugAdminSection(StackPanel panel)
    {
        var stack = new StackPanel();
        stack.Children.Add(CreateText(
            "Bugs signalés — vue admin", 12,
            (Brush)FindResource("LumizText"), FontWeights.SemiBold));
        var description = CreateText(
            "Rapports envoyés depuis la version publique (texte + " +
            "version, aucune information personnelle), en lecture " +
            "seule. Accès authentifié par token user secrets, " +
            "boucle locale ou Tailscale seulement.",
            10, (Brush)FindResource("LumizSecondaryText"),
            FontWeights.Normal);
        description.Margin = new Thickness(0, 6, 0, 12);
        stack.Children.Add(description);
        var button = new Button
        {
            Content = "Voir les bugs signalés",
            Style = (Style)FindResource("LumizButtonStyle"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        button.Click += (_, _) =>
            BugAdminWindow.Show(Window.GetWindow(this));
        stack.Children.Add(button);
        panel.Children.Add(CreateCard(stack));
    }
#endif

    /// <summary>
    /// Bouton « Réinitialiser l'app » (v0.7.2, demande de Liam) :
    /// confirmation claire d'abord (défaut sur Non, annulation
    /// possible), puis l'ancien dossier de données est renommé en
    /// sauvegarde datée, jamais supprimé, et l'app redémarre comme
    /// neuve. Les clés IGDB/SteamGridDB en user secrets restent
    /// intactes. Voir AppResetService et App.ResetApplicationAndRestart.
    /// </summary>
    private void AddResetSection(StackPanel panel)
    {
        var stack = new StackPanel();
        stack.Children.Add(CreateText(
            "Réinitialiser l'app", 12,
            (Brush)FindResource("LumizText"), FontWeights.SemiBold));
        var description = CreateText(
            "Repartir comme si l'app venait d'être installée : jeux, " +
            "projets, notes et réglages à zéro, premier enregistrement " +
            "des jeux à refaire. L'ancien dossier de données est renommé " +
            "en sauvegarde datée, jamais supprimé, et tes clés IGDB et " +
            "SteamGridDB (chiffrées) restent intactes.",
            10, (Brush)FindResource("LumizSecondaryText"), FontWeights.Normal);
        description.Margin = new Thickness(0, 6, 0, 12);
        stack.Children.Add(description);

        var reset = new Button
        {
            Content = "Réinitialiser l'app",
            Style = (Style)FindResource("LumizDangerButtonStyle"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        reset.Click += (_, _) =>
        {
            if (!AppDialog.Confirm(Window.GetWindow(this),
                    AppResetService.ConfirmationTitle,
                    AppResetService.BuildConfirmationMessage(
                        DataDirectory, DateTime.Now),
                    confirmLabel: "Réinitialiser",
                    cancelLabel: "Annuler", danger: true)) return;

            reset.IsEnabled = false;
            try
            {
                ((App)Application.Current).ResetApplicationAndRestart();
            }
            catch (Exception ex)
            {
                reset.IsEnabled = true;
                AppDialog.ShowError(Window.GetWindow(this),
                    AppResetService.ConfirmationTitle,
                    "La réinitialisation n'a pas pu se faire, tes données " +
                    "actuelles sont intactes.\n\n" + ex.Message);
            }
        };
        stack.Children.Add(reset);
        panel.Children.Add(CreateCard(stack));
    }

    /// <summary>
    /// Bouton « Désinstaller » (v0.8.0) : lance le désinstallateur
    /// livré à côté de l'app (LumizLauncher.Uninstall.exe en saveur
    /// Liam, Uninstaller.exe en saveur publique v0.9.2), ou le mode
    /// --uninstall de l'exécutable principal s'il est absent. La
    /// confirmation et le choix garder/supprimer les données se font
    /// dans le désinstallateur ; rien n'est supprimé depuis ce bouton.
    /// </summary>
    private void AddUninstallSection(StackPanel panel)
    {
        var stack = new StackPanel();
        stack.Children.Add(CreateText(
            $"Désinstaller {AppIdentity.DefaultDisplayName}", 12,
            (Brush)FindResource("LumizText"), FontWeights.SemiBold));
        var description = CreateText(
            "Ouvre le désinstallateur autonome : confirmation d'abord, " +
            "choix de garder ou supprimer tes données (jeux " +
            "enregistrés, projets, notes, réglages, clés API), " +
            "démarrage automatique et raccourcis retirés. Tes jeux et " +
            "tes projets ne sont jamais touchés.",
            10, (Brush)FindResource("LumizSecondaryText"), FontWeights.Normal);
        description.Margin = new Thickness(0, 6, 0, 12);
        stack.Children.Add(description);

        var uninstall = new Button
        {
            Content = $"Désinstaller {AppIdentity.DefaultDisplayName}",
            Style = (Style)FindResource("LumizDangerButtonStyle"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        uninstall.Click += (_, _) =>
        {
            string? exePath = Environment.ProcessPath;
            string? directory = exePath is null
                ? null
                : Path.GetDirectoryName(exePath);
            string uninstaller = directory is null
                ? string.Empty
                : Path.Combine(directory, UninstallPlan.UninstallerFileName);
            try
            {
                if (File.Exists(uninstaller))
                {
                    Process.Start(new ProcessStartInfo(uninstaller)
                    {
                        UseShellExecute = true,
                        WorkingDirectory = directory!
                    });
                }
                else if (!string.IsNullOrWhiteSpace(exePath))
                {
                    Process.Start(new ProcessStartInfo(exePath,
                        UninstallPlan.UninstallArgument)
                    {
                        UseShellExecute = true,
                        WorkingDirectory = directory ?? string.Empty
                    });
                }
            }
            catch (Exception ex)
            {
                AppDialog.ShowError(Window.GetWindow(this),
                    $"Désinstaller {AppIdentity.DefaultDisplayName}",
                    "Le désinstallateur n'a pas pu démarrer.\n\n" + ex.Message);
            }
        };
        stack.Children.Add(uninstall);
        panel.Children.Add(CreateCard(stack));
    }

    private void UpdateCategoryHighlight(string title)
    {
        foreach (var button in new[]
                 { CategoryGeneral, CategoryNotifications })
        {
            bool active = string.Equals(
                button.Tag?.ToString(), title, StringComparison.OrdinalIgnoreCase);
            button.Style = (Style)FindResource(
                active ? "LumizNavButtonActiveStyle" : "LumizNavButtonStyle");
        }
    }

    private void Category_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        string title = button.Tag?.ToString() ?? "Général";
        string description = title switch
        {
            "Notifications" => "Notifications Windows et historique de l'app.",
            _ => "Démarrage, surveillance des nouveaux jeux et bibliothèque : de vrais réglages, appliqués immédiatement."
        };
        UpdateCategoryHighlight(title);
        ShowCategory(title, description);
    }
}
