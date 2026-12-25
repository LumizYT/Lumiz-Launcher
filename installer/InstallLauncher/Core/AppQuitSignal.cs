namespace InstallLauncher.Core;

/// <summary>
/// Demande d'arrêt propre à l'application Launcher en cours
/// (fenêtre + tray + surveillance), via l'événement nommé de son
/// instance unique. Cause racine du bug « le désinstallateur ne
/// désinstalle rien » (test réel Liam, 2026-12-24) : le
/// désinstallateur public fermait la fenêtre principale
/// (CloseMainWindow), mais l'app vit dans le tray et annule cette
/// fermeture (Hide) — le processus ne quittait jamais et la
/// désinstallation abandonnait sans rien supprimer. Le
/// désinstallateur personnel signalait déjà cet événement ; le
/// public doit faire pareil. Le nom doit rester identique à
/// SingleInstancePolicy.QuitEventName (saveur publique) côté app.
/// </summary>
public static class AppQuitSignal
{
    public const string QuitEventName =
        @"Local\Launcher.SingleInstance.Quit";

    /// <summary>
    /// Signale l'événement « quitte proprement ». Réessaie
    /// brièvement (l'instance principale peut tenir le mutex une
    /// fraction de seconde avant d'avoir créé l'événement).
    /// Retourne false si aucun événement n'existe (app absente ou
    /// ancienne version sans instance unique).
    /// </summary>
    public static bool Signal()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        for (int attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                using var handle =
                    EventWaitHandle.OpenExisting(QuitEventName);
                handle.Set();
                return true;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Thread.Sleep(100);
            }
        }
        return false;
    }
}
