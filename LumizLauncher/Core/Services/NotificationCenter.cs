using LumizLauncher.Core.Data;
using LumizLauncher.Core.Models;

namespace LumizLauncher.Core.Services;

/// <summary>
/// Point d'entrée unique des notifications : persistance dans lumiz.db
/// (avec anti-doublon optionnel) puis diffusion à l'interface, qui les
/// affiche dans la zone notifications en haut de l'app.
/// Une notification déjà présente (même clé anti-doublon) n'est ni
/// ré-enregistrée ni rediffusée : pas de spam en arrière-plan.
/// </summary>
public static class NotificationCenter
{
    /// <summary>Diffusée uniquement pour les notifications nouvellement persistées.</summary>
    public static event Action<LauncherNotification>? Published;

    /// <returns>true si la notification est nouvelle, false si doublon écarté.</returns>
    public static bool Publish(
        LumizDatabase database,
        string title,
        string message,
        string? dedupeKey = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        if (!database.AddNotification(title, message, dedupeKey))
            return false;

        Published?.Invoke(new LauncherNotification
        {
            // L'Id exact n'est pas nécessaire à l'affichage ; la vue recharge
            // depuis la base quand elle en a besoin (marquer comme lu).
            Id = database.LastNotificationId(dedupeKey),
            Title = title,
            Message = message,
            CreatedAt = DateTime.Now,
            IsRead = false,
            DedupeKey = dedupeKey
        });
        return true;
    }
}
