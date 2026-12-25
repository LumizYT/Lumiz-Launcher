namespace InstallLauncher.Core;

/// <summary>
/// Cycle de vie du désinstallateur public (v0.9.6).
///
/// Bug réel Liam (2026-12-24 17:20) : trois processus Uninstaller
/// restaient ouverts à 0 %. Causes combinées : aucune instance
/// unique (chaque lancement/clic pouvait créer un processus), la
/// copie temporaire affichait un dialogue modal absent de la barre
/// des tâches (ShowInTaskbar=false, facile à perdre derrière une
/// autre fenêtre), le parent silencieux attendait sans timeout, et
/// l'auto-suppression n'était programmée qu'en cas de succès.
///
/// Protocole : un mutex nommé borne toute l'opération à un seul
/// processus actif. Le processus d'origine le détient, lance la
/// copie temporaire avec un événement de relais, attend qu'elle
/// signale qu'elle est prête, puis relâche le mutex ; la copie
/// l'acquiert (attente bornée) et le détient jusqu'à sa sortie.
/// Un second lancement pendant l'opération sort immédiatement,
/// sans fenêtre ni processus résiduel.
/// </summary>
public static class UninstallerLifecycle
{
    public const string MutexName =
        @"Local\Launcher.Uninstaller.SingleInstance";
    public const string HandoverArgument = "--relais-instance";
    public const string HandoverEventPrefix =
        @"Local\Launcher.Uninstaller.Handover.";

    /// <summary>Attente max de la copie temporaire pour le mutex.</summary>
    public static readonly TimeSpan HandoverTimeout =
        TimeSpan.FromSeconds(30);

    /// <summary>Attente max du parent pour le signal de la copie.</summary>
    public static readonly TimeSpan StagedReadyTimeout =
        TimeSpan.FromSeconds(30);

    /// <summary>
    /// Attente max du parent silencieux pour la fin de la copie.
    /// Au-delà, la copie est arrêtée : jamais d'attente infinie ni
    /// de processus parent zombie.
    /// </summary>
    public static readonly TimeSpan SilentWaitTimeout =
        TimeSpan.FromMinutes(3);

    /// <summary>Fermeture automatique du dialogue de succès.</summary>
    public const int SuccessDialogSeconds = 5;

    /// <summary>Fermeture automatique du dialogue d'échec.</summary>
    public const int FailureDialogSeconds = 20;

    public static string NewHandoverEventName() =>
        HandoverEventPrefix + Guid.NewGuid().ToString("N");

    public static bool IsValidHandoverEventName(string? name) =>
        name is not null
        && name.StartsWith(HandoverEventPrefix, StringComparison.Ordinal)
        && name.Length > HandoverEventPrefix.Length
        && name[HandoverEventPrefix.Length..]
            .All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    /// <summary>
    /// Vrai seulement pour la copie temporaire créée par
    /// StageAndRun (%TEMP%\Uninstaller-&lt;guid&gt;.exe). L'auto-
    /// suppression ne doit jamais viser le Uninstaller.exe installé
    /// si l'argument de copie est passé à la main.
    /// </summary>
    public static bool IsStagedTempCopy(string? processPath, string tempPath)
    {
        if (string.IsNullOrWhiteSpace(processPath)
            || string.IsNullOrWhiteSpace(tempPath))
            return false;
        // Normalisation des séparateurs : le contrôle doit aussi
        // fonctionner dans les tests isolés sous Linux avec des
        // chemins Windows.
        string Normalize(string path) => path
            .Replace('\\', '/')
            .TrimEnd('/');
        string fullProcess = Normalize(processPath);
        string fullTemp = Normalize(tempPath) + "/";
        string fileName = fullProcess[(fullProcess.LastIndexOf('/') + 1)..];
        return fullProcess.StartsWith(fullTemp, StringComparison.OrdinalIgnoreCase)
            && fileName.StartsWith("Uninstaller-", StringComparison.OrdinalIgnoreCase)
            && fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && fileName.Length > "Uninstaller-.exe".Length;
    }

    /// <summary>
    /// Commande cmd.exe d'auto-suppression bornée : réessaie pendant
    /// environ 30 secondes après la sortie du processus, puis
    /// abandonne. Elle tourne dans un processus séparé et ne bloque
    /// jamais la fermeture du désinstallateur.
    /// </summary>
    public static string SelfDeleteCommand(string processPath)
    {
        string quoted = "\"" + processPath.Replace("\"", string.Empty) + "\"";
        return "/c for /L %i in (1,1,30) do "
            + $"(del /f /q {quoted} 2>nul & if not exist {quoted} exit) "
            + "& ping -n 2 127.0.0.1 >nul";
    }
}

/// <summary>
/// Détention du mutex d'instance unique du désinstallateur.
/// Acquérir et relâcher doivent se faire sur le même thread
/// (thread principal STA dans les deux processus).
/// </summary>
public sealed class UninstallerInstanceGuard : IDisposable
{
    private Mutex? _mutex;
    private bool _owned;

    private UninstallerInstanceGuard(Mutex mutex, bool owned)
    {
        _mutex = mutex;
        _owned = owned;
    }

    public bool IsOwned => _owned;

    /// <summary>Acquisition immédiate (lancement d'origine).</summary>
    public static UninstallerInstanceGuard TryAcquire()
    {
        var mutex = new Mutex(false, UninstallerLifecycle.MutexName);
        bool owned;
        try
        {
            owned = mutex.WaitOne(TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            // Ancien processus tué sans relâcher : on reprend la main.
            owned = true;
        }
        return new UninstallerInstanceGuard(mutex, owned);
    }

    /// <summary>
    /// Acquisition par la copie temporaire après relais : attente
    /// bornée du relâchement par le processus d'origine.
    /// </summary>
    public static UninstallerInstanceGuard AcquireAfterHandover()
    {
        var mutex = new Mutex(false, UninstallerLifecycle.MutexName);
        bool owned;
        try
        {
            owned = mutex.WaitOne(UninstallerLifecycle.HandoverTimeout);
        }
        catch (AbandonedMutexException)
        {
            owned = true;
        }
        return new UninstallerInstanceGuard(mutex, owned);
    }

    /// <summary>Relâche le mutex pour le relais vers la copie.</summary>
    public void ReleaseForHandover()
    {
        if (_owned && _mutex is not null)
        {
            _mutex.ReleaseMutex();
            _owned = false;
        }
    }

    public void Dispose()
    {
        ReleaseForHandover();
        _mutex?.Dispose();
        _mutex = null;
    }
}
