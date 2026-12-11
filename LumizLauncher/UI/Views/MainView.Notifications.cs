using System;
using System.Windows;
using System.Windows.Threading;

namespace LumizLauncher.UI.Views;

public partial class MainView
{
    public static event Action<string, string>? NotificationRequested;

    public static void PublishNotification(string title, string message)
    {
        NotificationRequested?.Invoke(title, message);
    }

    private void HandleNotificationRequested(string title, string message)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => HandleNotificationRequested(title, message));
            return;
        }

        _notifications.Insert(0, new LauncherNotification
        {
            Title = title,
            Message = message,
            CreatedAt = DateTime.Now,
            IsRead = false
        });

        if (_notifications.Count > 100)
            _notifications.RemoveAt(_notifications.Count - 1);

        UpdateNotificationBadge();

        if (ContextPanel.Visibility == Visibility.Visible &&
            ContextPanelTitle.Text == "Notifications")
        {
            ContextPanelContent.Content = BuildNotificationsContent();
        }
    }
}
