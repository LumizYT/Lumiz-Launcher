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
        ShowCategory("Paramètres", "Informations et préférences de Lumiz Launcher.");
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
            "Vérification toutes les 30 minutes et au retour de veille, " +
            "après le premier enregistrement. Un jeu certain est ajouté " +
            "automatiquement ; en cas de doute, tu reçois une notification Windows " +
            "et une notification dans l'app, sans ajout.",
            BackgroundPreferences.IsWatchEnabled(database),
            enabled => BackgroundPreferences.SetWatchEnabled(database, enabled)));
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
            case "Général":
                AddSection(panel, "Version de l'application",
                    $"Lumiz Launcher · {Assembly.GetExecutingAssembly().GetName().Version}");
                AddSection(panel, "Données locales",
                    DataDirectory);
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
                AddBackgroundSettings(panel);
                break;

            case "Apparence":
                AddSection(panel, "Thème Lumiz",
                    "Interface sombre bleu-noir, surfaces épurées et accent violet électrique. Le thème est appliqué à l'ensemble des modules.");
                AddSection(panel, "Identité visuelle",
                    "Palette principale : bleu-noir froid, violet électrique et cyan. Le confort de lecture reste prioritaire.");
                break;

            case "Notifications":
                AddSection(panel, "Centre de notifications",
                    "Les notifications des modules apparaissent dans le panneau accessible depuis la cloche de la barre supérieure.");
                AddSection(panel, "Conservation",
                    "Les notifications sont conservées dans la base locale (lumiz.db) et restent visibles après redémarrage. Les 100 plus récentes sont gardées.");
                break;

            case "Gaming Hub":
                AddSection(panel, "Bibliothèque",
                    "La bibliothèque est stockée localement et dispose d'une copie de secours automatique.");
                AddSection(panel, "Reconnaissance",
                    "Les correspondances IGDB à très haute confiance sont ajoutées automatiquement. Les détections ambiguës génèrent une notification, sans ajout.");
                AddSection(panel, "Arrière-plan",
                    "Après le premier enregistrement, Lumiz Launcher reste dans la zone de notification, démarre avec Windows et vérifie les nouveaux jeux toutes les 30 minutes. Réglages dans Général.");
                break;

            case "Performances":
                AddSection(panel, "Actualisation matérielle",
                    "Le Hardware Monitor actualise les informations de ressources toutes les 3 secondes.");
                AddSection(panel, "Réseau",
                    "Le Network Monitor actualise les débits des interfaces réseau chaque seconde.");
                AddSection(panel, "Animations",
                    "Les transitions de navigation sont volontairement courtes pour conserver une interface fluide.");
                break;

            case "Raccourcis":
                AddSection(panel, "Actions rapides",
                    "Les raccourcis vers les outils Windows sont accessibles depuis l'éclair de la barre supérieure et depuis Toolbox.");
                AddSection(panel, "Raccourcis clavier",
                    "La personnalisation des raccourcis clavier n'est pas encore disponible.");
                break;

            case "Modules":
                AddSection(panel, "Modules disponibles",
                    "Gaming Hub · Project Manager · Notes · File Manager · Game Tracker · Hardware Monitor · Network Monitor · Backup Manager · Toolbox · System Cleaner.");
                AddSection(panel, "Architecture",
                    "Les modules sont séparés afin de pouvoir évoluer indépendamment. Les données utilisateur restent locales.");
                break;

            default:
                AddSection(panel, "Laboratoire Lumiz",
                    "Un espace de travail modulaire conçu autour du principe : confort avant tout.");
                break;
        }

        NavigateCategory(new UserControl { Content = panel });
    }

    private void Category_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;

        string category = button.Content?.ToString() ?? "";
        string title = category.Contains("Général") ? "Général"
            : category.Contains("Apparence") ? "Apparence"
            : category.Contains("Notifications") ? "Notifications"
            : category.Contains("Gaming Hub") ? "Gaming Hub"
            : category.Contains("Performances") ? "Performances"
            : category.Contains("Raccourcis") ? "Raccourcis"
            : category.Contains("Modules") ? "Modules"
            : "Paramètres";

        string description = title switch
        {
            "Général" => "Informations générales et emplacement des données.",
            "Apparence" => "Identité visuelle de l'application.",
            "Notifications" => "Fonctionnement du centre de notifications.",
            "Gaming Hub" => "Bibliothèque et reconnaissance des jeux.",
            "Performances" => "Informations sur l'actualisation des ressources.",
            "Raccourcis" => "Accès rapide aux outils et raccourcis.",
            "Modules" => "Modules disponibles dans le Laboratoire Lumiz.",
            _ => "Informations et préférences de Lumiz Launcher."
        };

        ShowCategory(title, description);
    }
}
