#if PUBLIC_LAUNCHER
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LumizLauncher.Core.Data;
using LumizLauncher.Core.Services;

namespace LumizLauncher.UI.Dialogs;

/// <summary>
/// Formulaire « Signalez un bug » (saveur publique uniquement,
/// v0.9.0 ; ce fichier est vide dans la saveur Liam, le bouton et le
/// formulaire n'existent pas dans son binaire). Dialogue propre
/// violet-cyan, texte utilisateur seulement : l'écran dit exactement
/// ce qui part (texte + version) et ce qui ne part jamais.
/// </summary>
public static class BugReportWindow
{
    public static async Task ShowAsync(Window? owner)
    {
        string version = Assembly.GetExecutingAssembly()
            .GetName().Version?.ToString(3) ?? "0.9.0";
        var service = new BugReportService(
            LumizDatabase.DefaultRootDirectory, version);
        string? embeddedEndpoint = Assembly.GetExecutingAssembly()
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "BugReportEndpoint")?.Value;

        var window = new Window
        {
            Title = "Signalez un bug",
            Width = 560,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            Owner = owner,
            WindowStartupLocation = owner is null
                ? WindowStartupLocation.CenterScreen
                : WindowStartupLocation.CenterOwner,
            Background = (Brush)Application.Current.FindResource("LumizBackground"),
            Foreground = (Brush)Application.Current.FindResource("LumizText"),
            FontFamily = (FontFamily)Application.Current
                .FindResource("LumizFontFamily")
        };

        var body = new StackPanel { Margin = new Thickness(26) };
        body.Children.Add(new TextBlock
        {
            Text = "LAUNCHER",
            Style = (Style)Application.Current.FindResource("LumizEyebrowStyle"),
            FontSize = 9
        });
        body.Children.Add(new TextBlock
        {
            Text = "Signalez un bug",
            FontSize = 21,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.FindResource("LumizText"),
            Margin = new Thickness(0, 4, 0, 0)
        });
        body.Children.Add(new TextBlock
        {
            Text = "Décris ce qui ne fonctionne pas, et ce que tu faisais " +
                "juste avant. Seuls ton texte et la version de l'app " +
                $"({version}) sont envoyés : aucun nom, aucun chemin, " +
                "aucun journal, aucune information personnelle.",
            FontSize = 12,
            LineHeight = 18,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current
                .FindResource("LumizSecondaryText"),
            Margin = new Thickness(0, 12, 0, 14)
        });

        var box = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MinHeight = 130,
            MaxLength = BugReportService.MaxMessageLength,
            FontSize = 13,
            Padding = new Thickness(12, 10, 12, 10),
            Background = (Brush)Application.Current.FindResource("LumizInset"),
            Foreground = (Brush)Application.Current.FindResource("LumizText"),
            CaretBrush = (Brush)Application.Current.FindResource("LumizAccentAlt"),
            BorderBrush = (Brush)Application.Current.FindResource("LumizBorder"),
            BorderThickness = new Thickness(1)
        };
        body.Children.Add(box);

        var status = new TextBlock
        {
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current
                .FindResource("LumizSecondaryText"),
            Margin = new Thickness(0, 10, 0, 0)
        };
        body.Children.Add(status);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        var cancel = new Button
        {
            Content = "Annuler",
            Style = (Style)Application.Current
                .FindResource("LumizGhostButtonStyle"),
            MinWidth = 104,
            IsCancel = true
        };
        cancel.Click += (_, _) => window.Close();
        var send = new Button
        {
            Content = "Envoyer",
            Style = (Style)Application.Current
                .FindResource("LumizPrimaryButtonStyle"),
            MinWidth = 104,
            Margin = new Thickness(8, 0, 0, 0)
        };
        send.Click += async (_, _) =>
        {
            string? text = BugReportService.TryNormalizeMessage(
                box.Text, out string? error);
            if (text is null)
            {
                status.Text = error;
                box.Focus();
                return;
            }
            send.IsEnabled = false;
            cancel.IsEnabled = false;
            status.Text = "Envoi en cours…";
            try
            {
                BugReportResult result = await service.SubmitAsync(
                    text, embeddedEndpoint);
                window.Close();
                AppDialog.ShowInformation(owner, "Signalez un bug",
                    result.UserMessage);
            }
            catch (Exception)
            {
                // File locale impossible à écrire : rien n'est perdu
                // à l'écran, l'utilisateur peut réessayer/copier.
                send.IsEnabled = true;
                cancel.IsEnabled = true;
                status.Text = "L'envoi n'a pas pu se faire et le " +
                    "rapport n'a pas pu être conservé localement. " +
                    "Réessaie dans un instant.";
            }
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(send);
        body.Children.Add(buttons);
        window.Content = body;
        window.Loaded += (_, _) => box.Focus();
        window.ShowDialog();
        await Task.CompletedTask;
    }
}
#endif
