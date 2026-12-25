namespace LumizLauncher.Core.Services;

/// <summary>Ce qu'un lancement de Lumiz Launcher doit faire (v0.8.0).</summary>
public enum LaunchDecision
{
    /// <summary>Première instance : fenêtre, tray et surveillance démarrent normalement.</summary>
    StartAsPrimary,

    /// <summary>
    /// Une instance tourne déjà : lui demander de ramener sa fenêtre au
    /// premier plan, puis quitter sans créer ni fenêtre, ni tray, ni scan.
    /// </summary>
    SignalExistingAndExit,

    /// <summary>
    /// Une instance tourne déjà et ce lancement est en arrière-plan
    /// (démarrage avec Windows) : quitter en silence, surtout sans
    /// faire surgir la fenêtre de l'instance existante.
    /// </summary>
    ExitSilently,

    /// <summary>
    /// Relance interne après réinitialisation : l'ancienne instance est
    /// en train de quitter, attendre qu'elle libère le verrou puis
    /// prendre sa place au lieu de lui signaler de s'afficher.
    /// </summary>
    WaitForHandover
}

/// <summary>Comment ramener la fenêtre existante au premier plan.</summary>
public enum ExistingWindowAction
{
    /// <summary>Fenêtre masquée dans le tray : l'afficher puis l'activer.</summary>
    ShowAndActivate,

    /// <summary>Fenêtre réduite : la restaurer (sans toucher à un état maximisé) puis l'activer.</summary>
    RestoreAndActivate,

    /// <summary>Fenêtre déjà visible : l'activer, et la faire clignoter si Windows refuse le premier plan.</summary>
    ActivateAndFlashIfNeeded
}

/// <summary>
/// Logique pure de l'instance unique (v0.8.0, bug signalé par Liam le
/// 2026-12-20 : chaque lancement créait une nouvelle instance et une
/// nouvelle icône tray). Aucune dépendance WPF/Windows : les décisions
/// sont testables hors Windows, le verrou réel (mutex nommé + événements
/// nommés) vit dans Infrastructure/Windows/SingleInstanceGuard.
///
/// Principe : la première instance tient un mutex nommé pendant toute
/// sa vie et écoute deux événements nommés (afficher la fenêtre,
/// quitter proprement pour le désinstallateur). Un second lancement
/// détecte le mutex, signale l'événement d'affichage et quitte
/// immédiatement, avant toute création de fenêtre, de tray ou de scan.
/// </summary>
public static class SingleInstancePolicy
{
    /// <summary>Mutex nommé tenu par l'instance principale (session utilisateur courante).</summary>
    public const string MutexName =
#if PUBLIC_LAUNCHER
        @"Local\Launcher.SingleInstance";
#else
        @"Local\LaboratoireLumiz.LumizLauncher.SingleInstance";
#endif

    /// <summary>Événement nommé : « ramène ta fenêtre au premier plan ».</summary>
    public const string ShowWindowEventName = MutexName + ".ShowWindow";

    /// <summary>
    /// Événement nommé : « quitte proprement » (utilisé par le
    /// désinstallateur autonome avant de supprimer les fichiers).
    /// </summary>
    public const string QuitEventName = MutexName + ".Quit";

    /// <summary>
    /// Argument interne de la relance après réinitialisation : attendre
    /// la libération du verrou par l'ancienne instance au lieu de
    /// conclure qu'une instance tourne déjà.
    /// </summary>
    public const string HandoverArgument = "--relance-apres-reinitialisation";

    public static bool IsHandoverLaunch(IEnumerable<string> args) =>
        args.Any(arg => string.Equals(arg, HandoverArgument,
            StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Décision de lancement. <paramref name="mutexAcquired"/> vaut vrai
    /// si ce processus vient de prendre le verrou (première instance).
    /// Un lancement --background qui trouve une instance déjà là ne
    /// doit jamais faire surgir sa fenêtre (démarrage avec Windows
    /// pendant que Liam utilise déjà l'app).
    /// </summary>
    public static LaunchDecision Decide(
        bool mutexAcquired, bool backgroundLaunch, bool handoverLaunch)
    {
        if (mutexAcquired) return LaunchDecision.StartAsPrimary;
        if (handoverLaunch) return LaunchDecision.WaitForHandover;
        if (backgroundLaunch) return LaunchDecision.ExitSilently;
        return LaunchDecision.SignalExistingAndExit;
    }

    /// <summary>
    /// Action pour ramener la fenêtre existante devant, selon son état.
    /// Un état maximisé n'est jamais dé-maximisé : seule une fenêtre
    /// réduite est restaurée.
    /// </summary>
    public static ExistingWindowAction DecideWindowAction(
        bool isVisible, bool isMinimized)
    {
        if (!isVisible) return ExistingWindowAction.ShowAndActivate;
        if (isMinimized) return ExistingWindowAction.RestoreAndActivate;
        return ExistingWindowAction.ActivateAndFlashIfNeeded;
    }
}
