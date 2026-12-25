
using System.Drawing;
using LumizLauncher.Core.Services;
using System.Windows;
using Forms = System.Windows.Forms;

namespace LumizLauncher.Infrastructure.Windows;

public class SystemTrayService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Icon _applicationIcon;

    public SystemTrayService()
    {
        _applicationIcon = LoadApplicationIcon();

        _notifyIcon = new Forms.NotifyIcon
        {
            Text = DisplayNameService.Load(AppIdentity.DefaultDataDirectory),
            Icon = _applicationIcon,
            Visible = true,
            ContextMenuStrip = CreateContextMenu()
        };

        _notifyIcon.DoubleClick += (_, _) => ShowMainWindow();
        // Cliquer le toast Windows ouvre l'app (zone notifications en haut).
        _notifyIcon.BalloonTipClicked += (_, _) => ShowMainWindow();
    }

    private Forms.ContextMenuStrip CreateContextMenu()
    {
        var menu = new Forms.ContextMenuStrip();
        // Nom personnalisé relu à chaque ouverture du menu tray.
        menu.Opening += (_, _) =>
        {
            string name = DisplayNameService.Load(
                AppIdentity.DefaultDataDirectory);
            _notifyIcon.Text = name;
            if (menu.Items.Count >= 3)
            {
                menu.Items[0].Text = $"Ouvrir {name}";
                menu.Items[2].Text = $"Quitter {name}";
            }
        };

        menu.Items.Add($"Ouvrir {DisplayNameService.Load(AppIdentity.DefaultDataDirectory)}", null, (_, _) =>
        {
            ShowMainWindow();
        });

        menu.Items.Add(new Forms.ToolStripSeparator());

        menu.Items.Add($"Quitter {DisplayNameService.Load(AppIdentity.DefaultDataDirectory)}", null, (_, _) =>
        {
            ((App)Application.Current).ExitApplication();
        });

        return menu;
    }

    private static Icon LoadApplicationIcon()
    {
        // Ressource embarquée d'abord : indépendante du cache
        // d'icônes Windows et de l'extraction depuis l'exe
        // single-file, causes d'icône tray parfois générique/absente.
        try
        {
            var resource = Application.GetResourceStream(
                new Uri("pack://application:,,,/Assets/Icône.ico"));
            if (resource is not null)
            {
                using var stream = resource.Stream;
                using var embedded = new Icon(stream);
                return (Icon)embedded.Clone();
            }
        }
        catch { /* repli extraction exe ci-dessous */ }

        var exePath = Environment.ProcessPath;

        if (!string.IsNullOrWhiteSpace(exePath))
        {
            var icon = Icon.ExtractAssociatedIcon(exePath);

            if (icon is not null)
                return icon;
        }

        return (Icon)SystemIcons.Application.Clone();
    }

    public void ShowMainWindow()
    {
        // Même chemin que le second lancement (instance unique,
        // v0.8.0) : fenêtre affichée/restaurée/activée, état maximisé
        // conservé, clignotement si Windows refuse le premier plan.
        SingleInstanceGuard.BringMainWindowToFront();
    }


    /// <summary>
    /// Toast Windows via le balloon tip du tray. Sûr depuis n'importe quel
    /// thread : la surveillance d'arrière-plan tourne hors thread UI.
    /// </summary>
    public void ShowNotification(string title, string message)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => ShowNotification(title, message));
            return;
        }

        _notifyIcon.BalloonTipTitle = title;
        _notifyIcon.BalloonTipText = message;
        _notifyIcon.BalloonTipIcon = Forms.ToolTipIcon.Info;
        _notifyIcon.ShowBalloonTip(5000);
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _applicationIcon.Dispose();
    }
}
