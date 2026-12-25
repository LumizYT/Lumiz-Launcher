using System.Collections.ObjectModel;
using LumizLauncher.Core.Data;
using LumizLauncher.Core.Models;
using LumizLauncher.Core.Services;

namespace LumizLauncher.UI.ViewModels;

/// <summary>
/// État de la zone notifications en haut de l'app, extrait de MainView.
/// Sémantique v0.8.1 (demande de Liam, comme WhatsApp) : une
/// notification lue ou effacée disparaît immédiatement de l'écran et
/// ne revient jamais, redémarrage compris. La réponse reste
/// enregistrée durablement par la clé anti-doublon en base, donc la
/// même question n'est jamais reposée. Le message de bienvenue est
/// persisté une seule fois (plus de message de session recréé à
/// chaque lancement quand la liste est vide).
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

    /// <summary>
    /// Charge les notifications non lues persistées (la plus récente
    /// d'abord), après avoir semé la bienvenue unique si la base est
    /// neuve. Les lignes déjà lues par une ancienne version ne sont
    /// jamais réaffichées.
    /// </summary>
    public void LoadPersisted()
    {
        if (_database is null) return;
        NotificationCenter.EnsureWelcome(_database);
        Notifications.Clear();
        foreach (var row in _database.LoadNotifications()
                     .Where(row => !row.IsRead)
                     .Take(MaxNotifications))
        {
            Notifications.Add(new LauncherNotification
            {
                Id = row.Id,
                Title = row.Title,
                Message = row.Message,
                CreatedAt = row.CreatedAt,
                IsRead = false,
                DedupeKey = row.DedupeKey
            });
        }
        RaiseChanged();
    }

    /// <summary>
    /// Ajoute une notification déjà persistée en tête de liste, sans
    /// réécrire en base. Une notification déjà lue, déjà affichée
    /// (même id) ou déjà signalée (même clé anti-doublon) est écartée.
    /// </summary>
    public void Add(LauncherNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        if (notification.IsRead)
            return; // lue = disparue, jamais réaffichée
        if (notification.Id > 0 && Notifications.Any(n => n.Id == notification.Id))
            return; // déjà affichée (ex. rechargement + diffusion)
        if (!string.IsNullOrWhiteSpace(notification.DedupeKey) &&
            Notifications.Any(n => string.Equals(
                n.DedupeKey, notification.DedupeKey, StringComparison.Ordinal)))
            return; // même question déjà à l'écran
        Notifications.Insert(0, notification);
        while (Notifications.Count > MaxNotifications)
            Notifications.RemoveAt(Notifications.Count - 1);
        RaiseChanged();
    }

    /// <summary>
    /// « Marquer comme lu » : la carte disparaît immédiatement de
    /// l'écran, la ligne est supprimée en base et la clé anti-doublon
    /// durable empêche tout retour au redémarrage. Même déjà marquée
    /// lue, une carte encore affichée est retirée.
    /// </summary>
    public void MarkRead(LauncherNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        notification.IsRead = true;
        for (int i = Notifications.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(Notifications[i], notification) ||
                (notification.Id > 0 && Notifications[i].Id == notification.Id))
                Notifications.RemoveAt(i);
        }
        _database?.DismissNotification(notification.Id);
        RaiseChanged();
    }

    /// <summary>
    /// Efface l'écran et l'historique persisté. Les clés anti-doublon
    /// (bienvenue comprise) sont conservées en base : rien ne revient.
    /// </summary>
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
