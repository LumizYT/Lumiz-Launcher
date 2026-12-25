using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LumizLauncher.Core.Services;

namespace LumizLauncher.UI.Uninstall;

/// <summary>
/// Confirmation de désinstallation (v0.8.0), fenêtre autonome en code
/// (le désinstallateur ne dépend d'aucune vue de l'app), aux couleurs
/// de l'identité v0.6+ : fond bleu-noir, accent violet vers cyan.
/// Trois choix explicites, annulation par défaut : garder mes
/// données, supprimer mes données, annuler. Rien n'est supprimé tant
/// qu'un des deux premiers n'est pas cliqué.
/// </summary>
public sealed class UninstallWindow : Window
{
    /// <summary>
    /// Choix de Liam : true = supprimer aussi les données,
    /// false = les garder, null = annulé (rien n'est touché).
    /// </summary>
    public bool? DeleteDataChoice { get; private set; }

    public UninstallWindow(string confirmationMessage)
    {
        Title = $"Désinstaller {AppIdentity.DefaultDisplayName}";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString("#0A0C14"));

        var panel = new StackPanel { Margin = new Thickness(28) };

        panel.Children.Add(new TextBlock
        {
            Text = $"Désinstaller {AppIdentity.DefaultDisplayName}",
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            Foreground = Brush("#F2F4FA"),
            Margin = new Thickness(0, 0, 0, 16)
        });

        panel.Children.Add(new TextBlock
        {
            Text = confirmationMessage,
            FontSize = 13,
            LineHeight = 19,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("#A7B0C4"),
            Margin = new Thickness(0, 0, 0, 24)
        });

        var keepData = CreateButton(
            "Désinstaller et garder mes données",
            "Recommandé : réinstallation possible sans rien perdre",
            accent: true);
        keepData.Click += (_, _) => Choose(deleteData: false);
        panel.Children.Add(keepData);

        var deleteData = CreateButton(
            "Désinstaller et supprimer mes données",
            "Données, sauvegardes et clés API supprimées définitivement",
            accent: false);
        deleteData.Click += (_, _) => Choose(deleteData: true);
        panel.Children.Add(deleteData);

        var cancel = CreateButton(
            "Annuler",
            "Rien ne sera supprimé",
            accent: false);
        cancel.IsCancel = true;
        cancel.Click += (_, _) => Close();
        panel.Children.Add(cancel);

        Content = panel;
    }

    private void Choose(bool deleteData)
    {
        DeleteDataChoice = deleteData;
        DialogResult = true;
        Close();
    }

    private static Button CreateButton(string title, string subtitle, bool accent)
    {
        var content = new StackPanel();
        content.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brush(accent ? "#FFFFFF" : "#F2F4FA")
        });
        content.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 11,
            Foreground = Brush(accent ? "#E6E2FF" : "#7E89A3"),
            Margin = new Thickness(0, 2, 0, 0)
        });

        return new Button
        {
            Content = content,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(16, 10, 16, 10),
            Margin = new Thickness(0, 0, 0, 10),
            Cursor = System.Windows.Input.Cursors.Hand,
            Foreground = Brush("#F2F4FA"),
            BorderThickness = new Thickness(1),
            BorderBrush = Brush(accent ? "#7C6CFF" : "#262C42"),
            Background = accent
                ? new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#7C6CFF"),
                    (Color)ColorConverter.ConvertFromString("#22D3EE"),
                    new Point(0, 0), new Point(1, 1))
                : Brush("#151927")
        };
    }

    private static SolidColorBrush Brush(string hex) =>
        new((Color)ColorConverter.ConvertFromString(hex));
}
