#if !PUBLIC_LAUNCHER
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Extensions.Configuration;
using LumizLauncher.Core.Data;
using LumizLauncher.Core.Services;

namespace LumizLauncher.UI.Dialogs;

/// <summary>
/// Vue admin des bugs signalés (v0.9.1, saveur Liam uniquement :
/// ce fichier est vide/exclu dans la saveur publique, qui ne peut
/// que signaler). Lecture seule des rapports publics (texte +
/// version), boutons Lu / Résolu sans suppression définitive.
/// Token admin depuis les user secrets (BugAdmin:Token), endpoint
/// boucle locale/Tailscale seulement. Non configuré ou serveur
/// pas encore exposé : état honnête affiché, aucun faux rapport.
/// </summary>
public static class BugAdminWindow
{
    public static void Show(Window? owner)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddUserSecrets<BugAdminService>()
            .Build();
        string dataDirectory = LumizDatabase.DefaultRootDirectory;
        string? endpoint = BugAdminService.ResolveEndpoint(
            dataDirectory, configuration["BugAdmin:Endpoint"]);
        var service = new BugAdminService(
            dataDirectory, endpoint, configuration["BugAdmin:Token"]);

        var window = new Window
        {
            Title = "Bugs signalés — vue admin",
            Width = 680,
            Height = 620,
            Owner = owner,
            WindowStartupLocation = owner is null
                ? WindowStartupLocation.CenterScreen
                : WindowStartupLocation.CenterOwner,
            Background = (Brush)Application.Current.FindResource("LumizBackground"),
            Foreground = (Brush)Application.Current.FindResource("LumizText"),
            FontFamily = (FontFamily)Application.Current
                .FindResource("LumizFontFamily")
        };

        var body = new DockPanel { Margin = new Thickness(26) };
        var header = new StackPanel();
        header.Children.Add(new TextBlock
        {
            Text = "LABORATOIRE LUMIZ / ADMIN",
            Style = (Style)Application.Current.FindResource("LumizEyebrowStyle"),
            FontSize = 9
        });
        header.Children.Add(new TextBlock
        {
            Text = "Bugs signalés",
            FontSize = 21,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.FindResource("LumizText"),
            Margin = new Thickness(0, 4, 0, 0)
        });
        var status = new TextBlock
        {
            Text = "Chargement…",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current
                .FindResource("LumizSecondaryText"),
            Margin = new Thickness(0, 10, 0, 12)
        };
        header.Children.Add(status);
        DockPanel.SetDock(header, Dock.Top);
        body.Children.Add(header);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        var refresh = new Button
        {
            Content = "Actualiser",
            Style = (Style)Application.Current
                .FindResource("LumizGhostButtonStyle"),
            MinWidth = 104
        };
        var close = new Button
        {
            Content = "Fermer",
            Style = (Style)Application.Current
                .FindResource("LumizPrimaryButtonStyle"),
            MinWidth = 104,
            Margin = new Thickness(8, 0, 0, 0),
            IsCancel = true
        };
        close.Click += (_, _) => window.Close();
        footer.Children.Add(refresh);
        footer.Children.Add(close);
        DockPanel.SetDock(footer, Dock.Bottom);
        body.Children.Add(footer);

        var list = new StackPanel();
        var scroll = new ScrollViewer
        {
            Content = list,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        body.Children.Add(scroll);
        window.Content = body;

        async Task LoadAsync()
        {
            refresh.IsEnabled = false;
            status.Text = "Chargement…";
            BugAdminResult result = await service.FetchReportsAsync();
            list.Children.Clear();
            if (result.Outcome != BugAdminOutcome.Ok)
            {
                status.Text = result.UserMessage;
                refresh.IsEnabled = true;
                return;
            }
            int unread = result.Reports.Count(
                r => r.Status == BugAdminService.StatusNew);
            status.Text = result.Reports.Count == 0
                ? "Aucun bug signalé pour le moment."
                : $"{result.Reports.Count} rapport(s), {unread} non lu(s). " +
                  "Lecture seule : Lu / Résolu ne supprime rien.";
            foreach (BugAdminReport report in result.Reports)
                list.Children.Add(CreateReportCard(report, service, LoadAsync));
            refresh.IsEnabled = true;
        }

        refresh.Click += async (_, _) => await LoadAsync();
        window.Loaded += async (_, _) => await LoadAsync();
        window.ShowDialog();
    }

    private static Border CreateReportCard(
        BugAdminReport report, BugAdminService service,
        Func<Task> reload)
    {
        var stack = new StackPanel();
        string state = report.Status switch
        {
            BugAdminService.StatusResolved => "Résolu",
            BugAdminService.StatusRead => "Lu",
            _ => "Nouveau"
        };
        stack.Children.Add(new TextBlock
        {
            Text = $"{state} · version {report.AppVersion} · " +
                   $"reçu {report.ReceivedAtUtc}",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current
                .FindResource("LumizAccentAlt"),
            TextWrapping = TextWrapping.Wrap
        });
        stack.Children.Add(new TextBlock
        {
            Text = report.Message,
            FontSize = 13,
            LineHeight = 18,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.FindResource("LumizText"),
            Margin = new Thickness(0, 6, 0, 10)
        });
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        if (report.Status == BugAdminService.StatusNew)
        {
            var read = new Button
            {
                Content = "Marquer lu",
                Style = (Style)Application.Current
                    .FindResource("LumizGhostButtonStyle"),
                MinWidth = 104
            };
            read.Click += async (_, _) =>
            {
                read.IsEnabled = false;
                if (await service.SetStatusAsync(
                        report.ReportId, BugAdminService.StatusRead))
                    await reload();
                else
                    read.IsEnabled = true;
            };
            buttons.Children.Add(read);
        }
        if (report.Status != BugAdminService.StatusResolved)
        {
            var resolved = new Button
            {
                Content = "Résolu",
                Style = (Style)Application.Current
                    .FindResource("LumizPrimaryButtonStyle"),
                MinWidth = 104,
                Margin = new Thickness(8, 0, 0, 0)
            };
            resolved.Click += async (_, _) =>
            {
                resolved.IsEnabled = false;
                if (await service.SetStatusAsync(
                        report.ReportId, BugAdminService.StatusResolved))
                    await reload();
                else
                    resolved.IsEnabled = true;
            };
            buttons.Children.Add(resolved);
        }
        stack.Children.Add(buttons);
        return new Border
        {
            Background = (Brush)Application.Current.FindResource("LumizCard"),
            BorderBrush = (Brush)Application.Current.FindResource("LumizBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 0, 0, 10),
            Child = stack
        };
    }
}
#endif
