using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LumizLauncher.Core.Data;
using LumizLauncher.Infrastructure.Windows;

namespace LumizLauncher.UI.Settings;

public partial class SettingsView : UserControl
{
    private readonly TranslateTransform _settingsOffset = new();
    private static readonly Duration NavigationDuration =
        new(TimeSpan.FromMilliseconds(190));

    private string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Laboratoire Lumiz", "Lumiz Launcher");

    public SettingsView()
    {
        InitializeComponent();
        SettingsContent.RenderTransform = _settingsOffset;
        UpdateCategoryHighlight("Général");
        ShowCategory("Général", "Démarrage, surveillance et notifications : de vrais réglages, enregistrés immédiatement.");
    }

    private void NavigateCategory(UserControl newContent)
    {
        var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(90));
        fadeOut.Completed += (_, _) =>
        {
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

            SettingsContent.BeginAnimation(UIElement.OpacityProperty, fadeIn);
            _settingsOffset.BeginAnimation(TranslateTransform.YProperty, slideIn);
        };

        SettingsContent.BeginAnimation(UIElement.OpacityProperty, fadeOut);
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
            "dans l'app (et Windows si activée ci-dessous), sans ajout.",
            BackgroundPreferences.IsWatchEnabled(database),
            enabled => BackgroundPreferences.SetWatchEnabled(database, enabled)));

        panel.Children.Add(CreateIntervalSelector(database));

        panel.Children.Add(CreateBackgroundToggle(
            "Notifications Windows",
            "Affiche aussi une notification Windows quand un nouveau jeu " +
            "demande ton avis. Désactivée, la notification reste visible " +
            "dans l'app, sans fenêtre Windows.",
            BackgroundPreferences.IsWindowsNotificationsEnabled(database),
            enabled => BackgroundPreferences.SetWindowsNotificationsEnabled(database, enabled)));
    }

    /// <summary>
    /// Intervalle de vérification des nouveaux jeux, persisté en base et
    /// relu à chaque cycle par la surveillance : effet au cycle suivant,
    /// sans redémarrer l'app.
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
        int current = BackgroundPreferences.GetWatchIntervalMinutes(database);
        combo.SelectedIndex = Array.IndexOf(
            BackgroundPreferences.AllowedWatchIntervalMinutes, current);
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem item && item.Tag is int minutes)
                BackgroundPreferences.SetWatchIntervalMinutes(database, minutes);
        };
        stack.Children.Add(combo);
        var text = CreateText(
            "Prend effet au prochain cycle de surveillance, sans redémarrage.",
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

            case "Gaming Hub":
                AddBackgroundSettings(panel);
                AddSection(panel, "Bibliothèque et reconnaissance",
                    "Bibliothèque locale incrémentale : les jeux enregistrés et tes réponses (oui / non / ignorer / reporter) sont conservés sans réindexation. Les correspondances IGDB certaines sont ajoutées automatiquement, les doutes te sont signalés sans ajout.");
                break;

            default: // Général
                AddBackgroundSettings(panel);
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
                break;
        }

        NavigateCategory(new UserControl { Content = panel });
    }

    private void UpdateCategoryHighlight(string title)
    {
        foreach (var button in new[]
                 { CategoryGeneral, CategoryNotifications, CategoryGamingHub })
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
            "Gaming Hub" => "Surveillance des nouveaux jeux et bibliothèque.",
            _ => "Démarrage, surveillance et notifications : de vrais réglages, enregistrés immédiatement."
        };
        UpdateCategoryHighlight(title);
        ShowCategory(title, description);
    }
}
