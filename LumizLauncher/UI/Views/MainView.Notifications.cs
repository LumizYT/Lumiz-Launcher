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

    /// <summary>
    /// Historique effacé depuis les Paramètres (v0.8.1) : la base est
    /// déjà vide, on vide aussi la liste affichée et le badge. Le
    /// Clear du ViewModel ré-efface la base (idempotent) et déclenche
    /// Changed, qui reconstruit le panneau s'il est ouvert.
    /// </summary>
    private void HandleNotificationHistoryCleared()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(HandleNotificationHistoryCleared);
            return;
        }

        _notificationsVm.Clear();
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
