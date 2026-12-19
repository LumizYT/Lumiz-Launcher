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
}

/// <summary>
/// Préférences d'arrière-plan lues/écrites dans lumiz.db.
/// Règle centrale (demande de Liam) : rien ne démarre en arrière-plan
/// avant le premier enregistrement des jeux.
/// </summary>
public static class BackgroundPreferences
{
    public static bool HasCompletedFirstGameScan(LumizDatabase database) =>
        !string.IsNullOrWhiteSpace(database.GetSetting(LumizSettingKeys.FirstGameScanCompletedAt));

    /// <summary>Marque le premier scan réussi. Idempotent : la première date est conservée.</summary>
    public static void MarkFirstGameScanCompleted(LumizDatabase database)
    {
        if (HasCompletedFirstGameScan(database)) return;
        database.SetSetting(
            LumizSettingKeys.FirstGameScanCompletedAt,
            DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Utilisateurs des versions précédentes : une bibliothèque déjà remplie
    /// (jeux ou décisions) prouve que le premier enregistrement a déjà eu lieu.
    /// </summary>
    public static bool EnsureFirstScanFlagForExistingLibrary(LumizDatabase database)
    {
        if (HasCompletedFirstGameScan(database)) return false;
        var library = database.LoadLibrary();
        if (library.Games.Count == 0 &&
            library.IgnoredApplications.Count == 0 &&
            library.DeferredApplications.Count == 0)
            return false;
        MarkFirstGameScanCompleted(database);
        return true;
    }

    public static bool IsAutostartEnabled(LumizDatabase database) =>
        database.GetBoolSetting(LumizSettingKeys.AutostartEnabled, defaultValue: true);

    public static void SetAutostartEnabled(LumizDatabase database, bool enabled) =>
        database.SetBoolSetting(LumizSettingKeys.AutostartEnabled, enabled);

    public static bool IsWatchEnabled(LumizDatabase database) =>
        database.GetBoolSetting(LumizSettingKeys.BackgroundWatchEnabled, defaultValue: true);

    public static void SetWatchEnabled(LumizDatabase database, bool enabled) =>
        database.SetBoolSetting(LumizSettingKeys.BackgroundWatchEnabled, enabled);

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
