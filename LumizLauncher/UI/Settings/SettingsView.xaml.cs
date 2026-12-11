
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace LumizLauncher.UI.Settings
{
    public partial class SettingsView : UserControl
    {
        private readonly TranslateTransform _settingsOffset = new();

        private static readonly Duration NavigationDuration =
            new(TimeSpan.FromMilliseconds(190));

        public SettingsView()
        {
            InitializeComponent();

            SettingsContent.RenderTransform = _settingsOffset;

            ShowCategory("Paramètres",
                "Personnalise ton expérience Lumiz Launcher.");
        }

        private void NavigateCategory(UserControl newContent)
        {
            var fadeOut = new DoubleAnimation(
                1, 0, TimeSpan.FromMilliseconds(90));

            fadeOut.Completed += (_, _) =>
            {
                SettingsContent.Content = newContent;
                SettingsContent.Opacity = 0;
                _settingsOffset.Y = 10;

                var fadeIn = new DoubleAnimation(0, 1, NavigationDuration);
                var slideIn = new DoubleAnimation(10, 0, NavigationDuration);

                fadeIn.EasingFunction = new CubicEase
                {
                    EasingMode = EasingMode.EaseOut
                };

                slideIn.EasingFunction = new CubicEase
                {
                    EasingMode = EasingMode.EaseOut
                };

                SettingsContent.BeginAnimation(
                    UIElement.OpacityProperty, fadeIn);

                _settingsOffset.BeginAnimation(
                    TranslateTransform.YProperty, slideIn);
            };

            SettingsContent.BeginAnimation(
                UIElement.OpacityProperty, fadeOut);
        }

        private void ShowCategory(string title, string description)
        {
            var panel = new StackPanel();

            panel.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 30,
                FontWeight = FontWeights.Bold,
                Foreground = (Brush)FindResource("LumizText")
            });

            panel.Children.Add(new TextBlock
            {
                Text = description,
                FontSize = 13,
                Foreground = (Brush)FindResource("LumizSecondaryText"),
                Margin = new Thickness(0, 8, 0, 30),
                TextWrapping = TextWrapping.Wrap
            });

            var card = new Border
            {
                Background = (Brush)FindResource("LumizCard"),
                BorderBrush = (Brush)FindResource("LumizBorder"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(24),
                Child = new TextBlock
                {
                    Text = "Cette catégorie sera configurée ultérieurement.",
                    FontSize = 13,
                    Foreground = (Brush)FindResource("LumizSecondaryText"),
                    TextWrapping = TextWrapping.Wrap
                }
            };

            panel.Children.Add(card);

            NavigateCategory(new UserControl
            {
                Content = panel
            });
        }

        private void Category_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button)
                return;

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
                "Général" => "Configure les préférences générales de Lumiz Launcher.",
                "Apparence" => "Personnalise l'apparence et le thème du launcher.",
                "Notifications" => "Gère les notifications de Lumiz Launcher.",
                "Gaming Hub" => "Personnalise ta bibliothèque et ton expérience de jeu.",
                "Performances" => "Configure les performances et les animations.",
                "Raccourcis" => "Personnalise les raccourcis clavier.",
                "Modules" => "Gère les différents modules du launcher.",
                _ => "Personnalise ton expérience Lumiz Launcher."
            };

            ShowCategory(title, description);
        }
    }
}