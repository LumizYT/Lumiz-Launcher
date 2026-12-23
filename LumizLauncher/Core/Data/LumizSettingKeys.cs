namespace LumizLauncher.Core.Data;

/// <summary>
/// Clés de la table settings (lumiz.db) liées à l'arrière-plan.
/// Toutes les valeurs sont persistées en base, jamais dans un fichier séparé.
/// </summary>
public static class LumizSettingKeys
{
    /// <summary>Date (ISO 8601 UTC) du premier scan de jeux réussi. Absente = jamais scanné.</summary>
    public const string FirstGameScanCompletedAt = "gaming.first_scan_completed_at";

    /// <summary>Démarrage avec Windows (clé Run HKCU, argument --background). Défaut : activé.</summary>
    public const string AutostartEnabled = "background.autostart_enabled";

    /// <summary>Surveillance périodique des nouveaux jeux. Défaut : activée.</summary>
    public const string BackgroundWatchEnabled = "background.watch_enabled";

    /// <summary>Dernière vérification d'arrière-plan (ISO 8601 UTC), à titre d'information.</summary>
    public const string LastBackgroundWatchAt = "background.last_watch_at";

    /// <summary>Notifications Windows (toast du tray) en cas de doute. Défaut : activées.
    /// Désactivées, la notification reste dans l'app, sans toast.</summary>
    public const string WindowsNotificationsEnabled = "background.windows_notifications_enabled";

    /// <summary>Intervalle de vérification des nouveaux jeux, en minutes (15/30/60/120). Défaut : 30.</summary>
    public const string WatchIntervalMinutes = "background.watch_interval_minutes";

    /// <summary>
    /// Reclassification unique v0.8.2 des anciens « À vérifier » (65 chez
    /// Liam le 23/12) selon la règle IGDB : skip si rien, ajout si certain,
    /// doute réel seulement gardé. Posée après le premier scan v0.8.2
    /// terminé sans IGDB injoignable.
    /// </summary>
    public const string IgdbReclassificationV082DoneAt = "gaming.igdb_reclassification_v082_done_at";

    /// <summary>
    /// Nettoyage unique v0.8.3 des faux positifs entrés sur le seul nom
    /// identique (Photos, Windhawk chez Liam le 23/12). Posée après le
    /// premier scan v0.8.3 terminé : ensuite, un jeu que Liam ajoute
    /// lui-même n'est plus jamais retiré par ce nettoyage.
    /// </summary>
    public const string FalsePositiveCleanupV083DoneAt = "gaming.false_positive_cleanup_v083_done_at";
}

/// <summary>
/// Préférences d'arrière-plan lues/écrites dans lumiz.db.
/// Règle centrale (demande de Liam) : rien ne démarre en arrière-plan
/// avant le premier enregistrement des jeux.
/// </summary>
public static class BackgroundPreferences
{
    /// <summary>
    /// Levée immédiatement après chaque changement de réglage
    /// d'arrière-plan (clé modifiée en argument). La surveillance s'y
    /// abonne pour reconfigurer son minuteur tout de suite, sans
    /// attendre la fin du cycle en cours ni un redémarrage (v0.7.1).
    /// </summary>
    public static event Action<string>? Changed;

    private static void RaiseChanged(string key) => Changed?.Invoke(key);

    public static bool HasCompletedFirstGameScan(LumizDatabase database) =>
        !string.IsNullOrWhiteSpace(database.GetSetting(LumizSettingKeys.FirstGameScanCompletedAt));

    /// <summary>Marque le premier scan réussi. Idempotent : la première date est conservée.</summary>
    public static void MarkFirstGameScanCompleted(LumizDatabase database)
    {
        if (HasCompletedFirstGameScan(database)) return;
        database.SetSetting(
            LumizSettingKeys.FirstGameScanCompletedAt,
            DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
        RaiseChanged(LumizSettingKeys.FirstGameScanCompletedAt);
    }

    /// <summary>
    /// Utilisateurs des versions précédentes : une bibliothèque déjà remplie
    /// (jeux ou décisions) prouve que le premier enregistrement a déjà eu lieu.
    /// </summary>
    public static bool EnsureFirstScanFlagForExistingLibrary(LumizDatabase database)
    {
        if (HasCompletedFirstGameScan(database)) return false;
        var library = database.LoadLibrary();
        if (library.Games.Count == 0 && library.Decisions.Count == 0)
            return false;
        MarkFirstGameScanCompleted(database);
        return true;
    }

    public static bool IsAutostartEnabled(LumizDatabase database) =>
        database.GetBoolSetting(LumizSettingKeys.AutostartEnabled, defaultValue: true);

    public static void SetAutostartEnabled(LumizDatabase database, bool enabled)
    {
        database.SetBoolSetting(LumizSettingKeys.AutostartEnabled, enabled);
        RaiseChanged(LumizSettingKeys.AutostartEnabled);
    }

    public static bool IsWatchEnabled(LumizDatabase database) =>
        database.GetBoolSetting(LumizSettingKeys.BackgroundWatchEnabled, defaultValue: true);

    public static void SetWatchEnabled(LumizDatabase database, bool enabled)
    {
        database.SetBoolSetting(LumizSettingKeys.BackgroundWatchEnabled, enabled);
        RaiseChanged(LumizSettingKeys.BackgroundWatchEnabled);
    }

    public static bool IsWindowsNotificationsEnabled(LumizDatabase database) =>
        database.GetBoolSetting(LumizSettingKeys.WindowsNotificationsEnabled, defaultValue: true);

    public static void SetWindowsNotificationsEnabled(LumizDatabase database, bool enabled)
    {
        // Relu à chaque notification par TrayNotificationSink : effet
        // immédiat dès la prochaine alerte, sans redémarrage.
        database.SetBoolSetting(LumizSettingKeys.WindowsNotificationsEnabled, enabled);
        RaiseChanged(LumizSettingKeys.WindowsNotificationsEnabled);
    }

    /// <summary>Intervalles proposés dans les Paramètres, en minutes.</summary>
    public static readonly int[] AllowedWatchIntervalMinutes = { 15, 30, 60, 120 };

    public const int DefaultWatchIntervalMinutes = 30;

    /// <summary>
    /// Intervalle de vérification relu en base à chaque cycle ; un
    /// changement dans les Paramètres réveille immédiatement la
    /// surveillance, qui recalcule l'échéance depuis la dernière
    /// vérification (v0.7.1). Toute valeur hors liste retombe sur 30.
    /// </summary>
    public static int GetWatchIntervalMinutes(LumizDatabase database)
    {
        var raw = database.GetSetting(LumizSettingKeys.WatchIntervalMinutes);
        return int.TryParse(raw, out var minutes) &&
               AllowedWatchIntervalMinutes.Contains(minutes)
            ? minutes
            : DefaultWatchIntervalMinutes;
    }

    public static void SetWatchIntervalMinutes(LumizDatabase database, int minutes)
    {
        database.SetSetting(
            LumizSettingKeys.WatchIntervalMinutes,
            (AllowedWatchIntervalMinutes.Contains(minutes)
                ? minutes
                : DefaultWatchIntervalMinutes).ToString(
                    System.Globalization.CultureInfo.InvariantCulture));
        RaiseChanged(LumizSettingKeys.WatchIntervalMinutes);
    }

    /// <summary>
    /// La clé Run Windows ne doit être écrite qu'après le premier scan,
    /// et seulement si Liam n'a pas désactivé le démarrage automatique.
    /// </summary>
    public static bool ShouldApplyAutostart(LumizDatabase database) =>
        HasCompletedFirstGameScan(database) && IsAutostartEnabled(database);

    /// <summary>La surveillance ne doit découvrir/reconnaître aucun jeu avant le premier scan.</summary>
    public static bool ShouldWatch(LumizDatabase database) =>
        HasCompletedFirstGameScan(database) && IsWatchEnabled(database);
}
