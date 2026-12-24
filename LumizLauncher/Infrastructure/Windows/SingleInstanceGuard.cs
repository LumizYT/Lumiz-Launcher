using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using LumizLauncher.Core.Services;

namespace LumizLauncher.Infrastructure.Windows;

/// <summary>
/// Verrou d'instance unique (v0.8.0) : mutex nommé tenu par la première
/// instance pendant toute sa vie, événements nommés pour qu'un second
/// lancement ramène la fenêtre existante au premier plan (ou que le
/// désinstallateur demande une fermeture propre), au lieu de créer une
/// nouvelle fenêtre, un nouveau tray et un nouveau scan.
///
/// Doit être créé et libéré sur le thread UI : un mutex Windows
/// appartient au thread qui l'a acquis, ReleaseMutex depuis un autre
/// thread échouerait. App le crée dans OnStartup et le libère dans
/// OnExit / avant la relance après réinitialisation, toujours sur le
/// thread UI.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;
    private readonly bool _ownsMutex;
    private EventWaitHandle? _showWindowEvent;
    private EventWaitHandle? _quitEvent;
    private readonly ManualResetEvent _stopListening = new(false);
    private Thread? _listenerThread;
    private bool _disposed;

    private SingleInstanceGuard(Mutex mutex, bool ownsMutex)
    {
        _mutex = mutex;
        _ownsMutex = ownsMutex;
    }

    /// <summary>Vrai si ce processus est l'instance principale.</summary>
    public bool IsPrimary => _ownsMutex;

    /// <summary>
    /// Tente de prendre le verrou. Si <paramref name="waitForHandover"/>
    /// (relance après réinitialisation), réessaie pendant quelques
    /// secondes le temps que l'ancienne instance libère le mutex.
    /// </summary>
    public static SingleInstanceGuard TryAcquire(bool waitForHandover)
    {
        var mutex = new Mutex(initiallyOwned: false, SingleInstancePolicy.MutexName);
        bool owns = TryWaitMutex(mutex, TimeSpan.Zero);
        if (!owns && waitForHandover)
            owns = TryWaitMutex(mutex, TimeSpan.FromSeconds(10));
        return new SingleInstanceGuard(mutex, owns);
    }

    private static bool TryWaitMutex(Mutex mutex, TimeSpan timeout)
    {
        try
        {
            return mutex.WaitOne(timeout);
        }
        catch (AbandonedMutexException)
        {
            // L'instance précédente a planté sans libérer : le verrou
            // nous appartient désormais, on devient l'instance principale.
            return true;
        }
    }

    /// <summary>
    /// Instance principale : crée les événements nommés et écoute, sur
    /// un thread dédié, les demandes « affiche ta fenêtre » (second
    /// lancement) et « quitte proprement » (désinstallateur). Les
    /// actions sont exécutées sur le thread UI via le Dispatcher.
    /// </summary>
    public void StartListening(Action onShowWindowRequested, Action onQuitRequested)
    {
        if (!_ownsMutex || _listenerThread is not null) return;

        _showWindowEvent = new EventWaitHandle(false,
            EventResetMode.AutoReset, SingleInstancePolicy.ShowWindowEventName);
        _quitEvent = new EventWaitHandle(false,
            EventResetMode.AutoReset, SingleInstancePolicy.QuitEventName);

        _listenerThread = new Thread(() =>
        {
            WaitHandle[] handles = [_showWindowEvent, _quitEvent, _stopListening];
            while (true)
            {
                int signaled = WaitHandle.WaitAny(handles);
                if (signaled == 2) return; // libération du verrou
                var callback = signaled == 0
                    ? onShowWindowRequested
                    : onQuitRequested;
                Application.Current?.Dispatcher.BeginInvoke(callback);
            }
        })
        {
            IsBackground = true,
            Name = AppIdentity.AssemblyBaseName + "-SingleInstance"
        };
        _listenerThread.Start();
    }

    /// <summary>
    /// Second lancement : demande à l'instance existante de ramener sa
    /// fenêtre au premier plan. Réessaie brièvement : l'instance
    /// principale peut tenir le mutex une fraction de seconde avant
    /// d'avoir créé l'événement. Retourne faux si le signal n'a pas pu
    /// être envoyé (l'instance principale démarre, sa fenêtre va
    /// apparaître de toute façon).
    /// </summary>
    public static bool SignalExistingInstanceToShowWindow() =>
        SignalEvent(SingleInstancePolicy.ShowWindowEventName);

    /// <summary>
    /// Désinstallateur : demande à l'instance existante de quitter
    /// proprement (tray fermé, surveillance arrêtée). Faux si aucune
    /// instance n'écoute (app fermée, ou ancienne version sans
    /// instance unique : l'appelant demandera alors à Liam de fermer
    /// l'app via le tray).
    /// </summary>
    public static bool SignalExistingInstanceToQuit() =>
        SignalEvent(SingleInstancePolicy.QuitEventName);

    private static bool SignalEvent(string eventName)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                using var handle = EventWaitHandle.OpenExisting(eventName);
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

    /// <summary>
    /// Ramène la fenêtre principale au premier plan : affichée si elle
    /// était masquée dans le tray, restaurée si elle était réduite
    /// (un état maximisé est conservé), activée, et faite clignoter
    /// dans la barre des tâches si Windows refuse le premier plan.
    /// À appeler sur le thread UI.
    /// </summary>
    public static void BringMainWindowToFront()
    {
        var window = Application.Current?.MainWindow;
        if (window is null) return;

        var action = SingleInstancePolicy.DecideWindowAction(
            window.IsVisible,
            window.WindowState == WindowState.Minimized);
        switch (action)
        {
            case ExistingWindowAction.ShowAndActivate:
                window.Show();
                if (window.WindowState == WindowState.Minimized)
                    window.WindowState = WindowState.Normal;
                break;
            case ExistingWindowAction.RestoreAndActivate:
                window.WindowState = WindowState.Normal;
                break;
        }

        window.Activate();
        window.Focus();
        if (!window.IsActive)
        {
            // Windows bloque parfois le premier plan pour un processus
            // qui n'est pas au premier plan : bascule Topmost brève,
            // puis clignotement de l'icône si ça ne suffit pas.
            window.Topmost = true;
            window.Activate();
            window.Topmost = false;
            if (!window.IsActive)
                FlashTaskbarIcon(window);
        }
    }

    private static void FlashTaskbarIcon(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var info = new FlashWindowInfo
        {
            Size = (uint)Marshal.SizeOf<FlashWindowInfo>(),
            Handle = handle,
            // FLASHW_TRAY | FLASHW_TIMERNOFG : clignote jusqu'au premier plan.
            Flags = 0x00000002 | 0x0000000C,
            Count = 0,
            Timeout = 0
        };
        FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashWindowInfo
    {
        public uint Size;
        public IntPtr Handle;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FlashWindowInfo info);

    /// <summary>
    /// Libère le verrou : écoute arrêtée, événements fermés, mutex
    /// relâché (instance principale uniquement). Après libération, un
    /// nouveau lancement peut devenir l'instance principale — c'est ce
    /// qui permet la relance après réinitialisation et le redémarrage
    /// après un « Quitter » du tray.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _stopListening.Set();
        _listenerThread?.Join(TimeSpan.FromSeconds(2));
        _showWindowEvent?.Dispose();
        _quitEvent?.Dispose();
        _stopListening.Dispose();

        if (_ownsMutex)
        {
            try { _mutex.ReleaseMutex(); }
            catch (ApplicationException) { /* déjà relâché */ }
        }
        _mutex.Dispose();
    }
}
