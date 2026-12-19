using System.Windows;
using LumizLauncher.Core.Data;
using LumizLauncher.Core.Models;
using LumizLauncher.Core.Services;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    /// <summary>
    /// Publie une notification persistée (lumiz.db) affichée dans la zone
    /// notifications en haut de l'app. Conservé pour les appels existants ;
    /// le nouveau code peut utiliser NotificationCenter directement.
    /// </summary>
    public static void PublishNotification(string title, string message) =>
        NotificationCenter.Publish(LumizDatabase.Shared, title, message);

    private void HandleNotificationPublished(LauncherNotification notification)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => HandleNotificationPublished(notification));
            return;
        }

        // L'ajout déclenche NotificationsViewModel.Changed, qui met à jour
        // le badge et le panneau s'il est ouvert.
        _notificationsVm.Add(notification);
    }

    private void HandleNotificationsChanged()
    {
        UpdateNotificationBadge();

        if (ContextPanel.Visibility == Visibility.Visible &&
            ContextPanelTitle.Text == "Notifications")
        {
            ContextPanelContent.Content = BuildNotificationsContent();
        }
    }
}
