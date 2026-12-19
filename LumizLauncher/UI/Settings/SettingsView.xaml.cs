using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LumizLauncher.Core.Data;
using LumizLauncher.Core.Services;
using LumizLauncher.Infrastructure.Windows;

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
                ? "Lumiz Launcher démarre réduit dans la zone de notification, " +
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
    /// </summary>
    private Border CreateIntervalSelector(LumizDatabase database)
    {
        var stack = new StackPanel();
        stack.Children.Add(CreateText(
            "Intervalle de vérification des nouveaux jeux", 12,
            (Brush)FindResource("LumizText"), FontWeights.SemiBold));
        var combo = new ComboBox
        {
            Width = 220,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0)
        };
        foreach (var minutes in BackgroundPreferences.AllowedWatchIntervalMinutes)
            combo.Items.Add(new ComboBoxItem
            {
                Content = minutes >= 60
                    ? $"Toutes les {minutes / 60} h"
                    : $"Toutes les {minutes} minutes",
                Tag = minutes
            });
        // Affichage initial relu en base, avant tout abonnement :
        // ce qui est montré est exactement ce qui est persisté.
        bool applyingSelection = true;
        combo.SelectedIndex = Array.IndexOf(
            BackgroundPreferences.AllowedWatchIntervalMinutes,
            BackgroundPreferences.GetWatchIntervalMinutes(database));
        applyingSelection = false;

        // Persistance du choix (v0.7.2 : choisir 15 minutes restait
        // affiché 30, la sélection n'était pas appliquée). On persiste
        // dès le changement ET à la fermeture du menu déroulant, puis
        // on relit la base : l'affichage suit toujours la valeur
        // réellement enregistrée, jamais un choix perdu en route.
        void PersistSelection()
        {
            if (applyingSelection) return;
            if (combo.SelectedItem is not ComboBoxItem item ||
                item.Tag is not int minutes)
                return;
            BackgroundPreferences.SetWatchIntervalMinutes(database, minutes);
            int persisted = BackgroundPreferences.GetWatchIntervalMinutes(database);
            int persistedIndex = Array.IndexOf(
                BackgroundPreferences.AllowedWatchIntervalMinutes, persisted);
            if (combo.SelectedIndex != persistedIndex)
            {
                applyingSelection = true;
                combo.SelectedIndex = persistedIndex;
                applyingSelection = false;
            }
        }
        combo.SelectionChanged += (_, _) => PersistSelection();
        combo.DropDownClosed += (_, _) => PersistSelection();
        stack.Children.Add(combo);
        var text = CreateText(
            "Prend effet immédiatement : l'échéance de la prochaine vérification est recalculée tout de suite.",
            10, (Brush)FindResource("LumizSecondaryText"), FontWeights.Normal);
        text.Margin = new Thickness(0, 8, 0, 0);
        stack.Children.Add(text);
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
            "Les notifications des modules apparaissent dans le panneau accessible depuis la cloche de la barre supérieure. Les 100 plus récentes sont conservées dans la base locale.");

        var clear = new Button
        {
            Content = "Effacer l'historique des notifications",
            Style = (Style)FindResource("LumizButtonStyle"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 12)
        };
        clear.Click += (_, _) =>
        {
            // Efface l'historique affiché ; les clés anti-doublon sont
            // conservées en base, rien ne sera re-signalé.
            database.ClearNotifications();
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
                AddSection(panel, "Bibliothèque et reconnaissance",
                    "Bibliothèque locale incrémentale : les jeux enregistrés et tes réponses (oui / non / ignorer / reporter) sont conservés sans réindexation. Les correspondances IGDB certaines sont ajoutées automatiquement, les doutes te sont signalés sans ajout.");
                AddSection(panel, "Version de l'application",
                    $"Lumiz Launcher · {Assembly.GetExecutingAssembly().GetName().Version}");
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
                AddResetSection(panel);
                break;
        }

        NavigateCategory(new UserControl { Content = panel });
    }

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
            "SteamGridDB restent intactes.",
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
            var answer = MessageBox.Show(
                Window.GetWindow(this),
                AppResetService.BuildConfirmationMessage(
                    DataDirectory, DateTime.Now),
                AppResetService.ConfirmationTitle,
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;

            reset.IsEnabled = false;
            try
            {
                ((App)Application.Current).ResetApplicationAndRestart();
            }
            catch (Exception ex)
            {
                reset.IsEnabled = true;
                MessageBox.Show(
                    Window.GetWindow(this),
                    "La réinitialisation n'a pas pu se faire, tes données " +
                    "actuelles sont intactes.\n\n" + ex.Message,
                    AppResetService.ConfirmationTitle,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        };
        stack.Children.Add(reset);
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
