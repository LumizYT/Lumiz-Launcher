using LumizLauncher.Core.Data;
using LumizLauncher.Core.Models;

namespace LumizLauncher.Core.Services;

/// <summary>
/// Point d'entrée unique des notifications : persistance dans lumiz.db
/// (avec anti-doublon optionnel) puis diffusion à l'interface, qui les
/// affiche dans la zone notifications en haut de l'app.
/// Une notification déjà présente (même clé anti-doublon) n'est ni
/// ré-enregistrée ni rediffusée : pas de spam en arrière-plan.
/// Lue ou supprimée, une notification disparaît de l'écran et de la
/// base affichée ; sa clé anti-doublon durable empêche tout retour :
/// la même question n'est jamais reposée (règle de Liam).
/// </summary>
public static class NotificationCenter
{
    /// <summary>Clé anti-doublon du message de bienvenue (une seule fois).</summary>
    public const string WelcomeDedupeKey = "welcome:" + AppIdentity.FlavorName;

    public static string WelcomeTitle =>
        $"{AppIdentity.DefaultDisplayName} est prêt";

    public static string WelcomeMessage =>
#if PUBLIC_LAUNCHER
        "Ton espace est opérationnel. Bienvenue !";
#else
        "Le studio est opérationnel. Bienvenue dans ton espace Lumiz !";
#endif

    /// <summary>Diffusée uniquement pour les notifications nouvellement persistées.</summary>
    public static event Action<LauncherNotification>? Published;

    /// <summary>
    /// Diffusée après un effacement d'historique demandé hors du panneau
    /// notifications (Paramètres, v0.8.1) : l'écran doit se vider aussi,
    /// pas seulement la base.
    /// </summary>
    public static event Action? HistoryCleared;

    /// <returns>true si la notification est nouvelle, false si doublon écarté.</returns>
    public static bool Publish(
        LumizDatabase database,
        string title,
        string message,
        string? dedupeKey = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        if (!database.TryAddNotification(title, message, dedupeKey, out long id))
            return false;

        Published?.Invoke(new LauncherNotification
        {
            // Id exact de la ligne insérée (v0.8.1) : « marquer comme
            // lu » supprime cette carte-là, pas une voisine.
            Id = id,
            Title = title,
            Message = message,
            CreatedAt = DateTime.Now,
            IsRead = false,
            DedupeKey = dedupeKey
        });
        return true;
    }

    /// <summary>
    /// Sème le message de bienvenue persisté, une seule fois dans la
    /// vie de la base (voir LumizDatabase.EnsureWelcomeNotification).
    /// </summary>
    public static bool EnsureWelcome(LumizDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        return database.EnsureWelcomeNotification(
            WelcomeTitle, WelcomeMessage, WelcomeDedupeKey);
    }

    /// <summary>
    /// Efface l'historique en base ET prévient l'interface (v0.8.1 :
    /// l'effacement depuis les Paramètres vidait la base sans vider la
    /// liste affichée, les cartes restaient à l'écran). Les clés
    /// anti-doublon sont conservées : rien n'est re-signalé.
    /// </summary>
    public static void ClearHistory(LumizDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        database.ClearNotifications();
        HistoryCleared?.Invoke();
    }
}
