using LumizLauncher.Core.Data;

namespace LumizLauncher.Core.Services;

/// <summary>
/// Sélection de l'intervalle de vérification des nouveaux jeux
/// (v0.7.4). Logique pure, sans WPF, pour être testée hors Windows.
///
/// Contexte : le menu déroulant ComboBox ne prenait pas le choix de
/// Liam en conditions réelles (choisir 15 minutes restait affiché 30,
/// paramètre non appliqué, signalé les 19/12 en v0.7.1, v0.7.2 et
/// v0.7.3), alors que la couche base persistait et relisait
/// correctement. Le sélecteur est donc devenu une rangée de boutons
/// d'options à clic direct : aucun popup, aucune SelectionChanged,
/// aucun réalignement qui puisse écraser le choix. Le clic écrit en
/// base, relit la valeur réellement persistée et c'est cette valeur
/// relue qui pilote l'affichage (bouton actif + texte d'état).
/// </summary>
public static class WatchIntervalSelector
{
    /// <summary>Une option proposée : minutes + libellé affiché.</summary>
    public sealed record Option(int Minutes, string Label);

    /// <summary>Options dans l'ordre d'affichage : 15, 30, 60, 120.</summary>
    public static IReadOnlyList<Option> Options { get; } =
        BackgroundPreferences.AllowedWatchIntervalMinutes
            .Select(minutes => new Option(minutes, LabelFor(minutes)))
            .ToList();

    public static string LabelFor(int minutes) => minutes >= 60
        ? $"Toutes les {minutes / 60} h"
        : $"Toutes les {minutes} minutes";

    /// <summary>Libellé court du bouton d'option : « 15 min », « 1 h »…</summary>
    public static string ShortLabelFor(int minutes) => minutes >= 60
        ? $"{minutes / 60} h"
        : $"{minutes} min";

    /// <summary>
    /// Valeur actuellement persistée, relue en base à chaque appel :
    /// c'est elle, et elle seule, qui détermine le bouton actif à
    /// l'ouverture de la page et au retour sur la page.
    /// </summary>
    public static int CurrentMinutes(LumizDatabase database) =>
        BackgroundPreferences.GetWatchIntervalMinutes(database);

    /// <summary>
    /// Applique un clic sur une option : écriture immédiate en base
    /// (la surveillance est réveillée par l'événement Changed de
    /// BackgroundPreferences et recalcule son échéance), puis relecture
    /// de la valeur réellement persistée. Le retour est la valeur à
    /// afficher : choisir 15 retourne 15, jamais l'ancien 30.
    /// </summary>
    public static int Select(LumizDatabase database, int minutes)
    {
        BackgroundPreferences.SetWatchIntervalMinutes(database, minutes);
        return BackgroundPreferences.GetWatchIntervalMinutes(database);
    }

    /// <summary>Texte d'état affiché sous les options, preuve visible du choix.</summary>
    public static string StatusTextFor(int persistedMinutes) =>
        $"Intervalle actuel : {LabelFor(persistedMinutes).ToLowerInvariant()}. " +
        "Prend effet immédiatement : l'échéance de la prochaine " +
        "vérification est recalculée tout de suite.";
}
