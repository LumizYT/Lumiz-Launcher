using System.Collections.ObjectModel;
using LumizLauncher.Core.Data;
using LumizLauncher.Core.Models;

namespace LumizLauncher.UI.ViewModels;

/// <summary>
/// État de la zone notifications en haut de l'app, extrait de MainView.
/// Les notifications persistées vivent dans lumiz.db ; marquer comme lu et
/// tout effacer écrivent en base. Les notifications de session (Id = 0,
/// ex. message de bienvenue) ne sont jamais persistées.
/// Toutes les propriétés exposées à la vue sont en lecture seule :
/// tout binding XAML vers elles doit rester OneWay.
/// </summary>
public sealed class NotificationsViewModel : ViewModelBase
{
    /// <summary>Nombre maximal de notifications conservées à l'écran.</summary>
    public const int MaxNotifications = 100;

    private readonly LumizDatabase? _database;

    public NotificationsViewModel(LumizDatabase? database = null) => _database = database;

    public ObservableCollection<LauncherNotification> Notifications { get; } = new();

    public int UnreadCount => Notifications.Count(n => !n.IsRead);

    public bool HasUnread => UnreadCount > 0;

    /// <summary>Texte du badge sur la cloche ("99+" au-delà de 99).</summary>
    public string BadgeText => UnreadCount > 99 ? "99+" : UnreadCount.ToString();

    /// <summary>Déclenché après tout changement (ajout, lecture, effacement).</summary>
    public event Action? Changed;

    /// <summary>Charge l'historique persisté (le plus récent d'abord).</summary>
    public void LoadPersisted()
    {
        if (_database is null) return;
        Notifications.Clear();
        foreach (var row in _database.LoadNotifications().Take(MaxNotifications))
        {
            Notifications.Add(new LauncherNotification
            {
                Id = row.Id,
                Title = row.Title,
                Message = row.Message,
                CreatedAt = row.CreatedAt,
                IsRead = row.IsRead,
                DedupeKey = row.DedupeKey
            });
        }
        RaiseChanged();
    }

    /// <summary>
    /// Ajoute une notification déjà persistée (ou de session si Id = 0)
    /// en tête de liste, sans réécrire en base.
    /// </summary>
    public void Add(LauncherNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        if (notification.Id > 0 && Notifications.Any(n => n.Id == notification.Id))
            return; // déjà affichée (ex. rechargement + diffusion)
        Notifications.Insert(0, notification);
        while (Notifications.Count > MaxNotifications)
            Notifications.RemoveAt(Notifications.Count - 1);
        RaiseChanged();
    }

    public void MarkRead(LauncherNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        if (notification.IsRead) return;
        notification.IsRead = true;
        _database?.MarkNotificationRead(notification.Id);
        RaiseChanged();
    }

    /// <summary>Efface l'écran et l'historique persisté.</summary>
    public void Clear()
    {
        Notifications.Clear();
        _database?.ClearNotifications();
        RaiseChanged();
    }

    private void RaiseChanged()
    {
        OnPropertyChanged(nameof(UnreadCount));
        OnPropertyChanged(nameof(HasUnread));
        OnPropertyChanged(nameof(BadgeText));
        Changed?.Invoke();
    }
}
