using LumizLauncher.Core.Data;
using LumizLauncher.Core.Services;
using LumizLauncher.Modules.GamingHub.Services;

namespace LumizLauncher.Infrastructure.Windows;

/// <summary>
/// Alertes d'arrière-plan : notification persistée dans lumiz.db (visible
/// dans la zone notifications en haut de l'app, même après redémarrage)
/// et, pour les doutes, toast Windows via le balloon tip du tray existant.
/// Aucune dépendance lourde, aucun doublon (clé anti-doublon en base).
/// </summary>
public sealed class TrayNotificationSink : IBackgroundNotificationSink
{
    private readonly LumizDatabase _database;
    private readonly SystemTrayService _tray;

    public TrayNotificationSink(LumizDatabase database, SystemTrayService tray)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _tray = tray ?? throw new ArgumentNullException(nameof(tray));
    }

    public bool Notify(string title, string message, string dedupeKey, bool showToast)
    {
        bool isNew = NotificationCenter.Publish(_database, title, message, dedupeKey);
        // Réglage Paramètres : toast Windows désactivable, la notification
        // reste toujours visible dans l'app.
        if (isNew && showToast &&
            BackgroundPreferences.IsWindowsNotificationsEnabled(_database))
            _tray.ShowNotification(title, message);
        return isNew;
    }
}
