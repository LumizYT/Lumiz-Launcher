using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// Régressions v0.7.1, derniers retours de Liam après test réel v0.7.0 :
/// réglages non appliqués instantanément (intervalle de vérification),
/// zones Paramètres Général et Gaming Hub quasi identiques, textes
/// collés sans espace (« EMPLACEMENTS RAPIDES9 emplacements »).
/// </summary>
public class V071Tests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v071-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private LumizDatabase NewDatabase()
    {
        Directory.CreateDirectory(_root);
        var db = new LumizDatabase(_root);
        db.Initialize();
        return db;
    }

    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(
            Path.GetDirectoryName(typeof(V071Tests).Assembly.Location)!);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "LumizLauncher")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "LumizLauncher");
    }

    private static string ReadSource(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { SourceRoot() }.Concat(parts).ToArray()));

    // 1. Réglages appliqués immédiatement

    [Fact]
    public void Chaque_reglage_signale_son_changement_immediatement()
    {
        var db = NewDatabase();
        var changed = new List<string>();
        void Handler(string key) => changed.Add(key);
        BackgroundPreferences.Changed += Handler;
        try
        {
            BackgroundPreferences.SetWatchIntervalMinutes(db, 15);
            BackgroundPreferences.SetWatchEnabled(db, false);
            BackgroundPreferences.SetWatchEnabled(db, true);
            BackgroundPreferences.SetWindowsNotificationsEnabled(db, false);
            BackgroundPreferences.SetAutostartEnabled(db, false);
        }
        finally
        {
            BackgroundPreferences.Changed -= Handler;
        }

        Assert.Equal(new[]
        {
            LumizSettingKeys.WatchIntervalMinutes,
            LumizSettingKeys.BackgroundWatchEnabled,
            LumizSettingKeys.BackgroundWatchEnabled,
            LumizSettingKeys.WindowsNotificationsEnabled,
            LumizSettingKeys.AutostartEnabled
        }, changed);
        Assert.Equal(15, BackgroundPreferences.GetWatchIntervalMinutes(db));
        Assert.False(BackgroundPreferences.IsWindowsNotificationsEnabled(db));
    }

    [Fact]
    public void Intervalle_raccourci_ou_allonge_recalcule_lecheance()
    {
        var lastCheck = new DateTime(2026, 12, 19, 17, 0, 0, DateTimeKind.Utc);
        var now = lastCheck.AddMinutes(20);

        // Raccourci à 15 min alors que 20 min se sont écoulées :
        // échéance immédiate, pas d'attente de l'ancien cycle.
        Assert.Equal(TimeSpan.Zero, BackgroundGameWatchService.ComputeNextDelay(
            lastCheck, TimeSpan.FromMinutes(15), now));
        // Allongé à 120 min : échéance repoussée de 100 min.
        Assert.Equal(TimeSpan.FromMinutes(100),
            BackgroundGameWatchService.ComputeNextDelay(
                lastCheck, TimeSpan.FromMinutes(120), now));
        // Jamais de délai négatif, première vérification immédiate.
        Assert.Equal(TimeSpan.Zero, BackgroundGameWatchService.ComputeNextDelay(
            DateTime.MinValue, TimeSpan.FromMinutes(30), now));
    }

    private sealed class CountingDiscovery : IGameDiscovery
    {
        public int Calls;
        public Task<IReadOnlyList<GameEntry>> DiscoverAsync(
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult<IReadOnlyList<GameEntry>>(
                Array.Empty<GameEntry>());
        }
    }

    private sealed class IdleRecognizer : IGameRecognizer
    {
        public bool IsConfigured => true;
        public Task<IReadOnlyList<(GameEntry, GameRecognitionResult)>> RecognizeAsync(
            IReadOnlyList<GameEntry> applications,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<(GameEntry, GameRecognitionResult)>>(
                Array.Empty<(GameEntry, GameRecognitionResult)>());
    }

    private sealed class NullSink : IBackgroundNotificationSink
    {
        public bool Notify(string title, string message, string dedupeKey, bool showToast) => true;
    }

    [Fact]
    public async Task Reactiver_la_surveillance_verifie_immediatement()
    {
        var db = NewDatabase();
        BackgroundPreferences.MarkFirstGameScanCompleted(db);
        var discovery = new CountingDiscovery();
        // Intervalle d'une heure : sans réveil immédiat, aucune seconde
        // vérification ne pourrait arriver pendant le test.
        using var watch = new BackgroundGameWatchService(
            db, discovery, new IdleRecognizer(), new NullSink(),
            interval: TimeSpan.FromHours(1), initialDelay: TimeSpan.Zero);
        watch.Start();
        try
        {
            await WaitForAsync(() => discovery.Calls >= 1);
            int afterFirst = discovery.Calls;

            BackgroundPreferences.SetWatchEnabled(db, false);
            await Task.Delay(150);
            Assert.Equal(afterFirst, discovery.Calls);

            // Réactivation : effet immédiat, vérification tout de suite.
            BackgroundPreferences.SetWatchEnabled(db, true);
            await WaitForAsync(() => discovery.Calls > afterFirst);
        }
        finally
        {
            watch.Stop();
        }
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline,
                "Condition non remplie dans le délai imparti.");
            await Task.Delay(25);
        }
    }

    [Fact]
    public void Boucle_de_surveillance_reveillee_par_les_reglages()
    {
        var service = ReadSource("Modules", "GamingHub", "Services",
            "BackgroundGameWatchService.cs");
        Assert.Contains("BackgroundPreferences.Changed += OnPreferencesChanged", service);
        Assert.Contains("BackgroundPreferences.Changed -= OnPreferencesChanged", service);
        Assert.Contains("Task.WhenAny(delayTask, wakeTask)", service);
        Assert.DoesNotContain("await Task.Delay(CurrentInterval", service);
    }

    // 2. Zones Général / Gaming Hub fusionnées, aucun réglage perdu

    [Fact]
    public void Parametres_une_seule_zone_generale_sans_doublon()
    {
        var xaml = ReadSource("UI", "Settings", "SettingsView.xaml");
        var code = ReadSource("UI", "Settings", "SettingsView.xaml.cs");

        Assert.DoesNotContain("CategoryGamingHub", xaml);
        Assert.DoesNotContain("CategoryGamingHub", code);
        Assert.DoesNotContain("case \"Gaming Hub\"", code);
        Assert.Contains("CategoryGeneral", xaml);
        Assert.Contains("CategoryNotifications", xaml);

        // Tous les réglages toujours présents, une seule fois chacun.
        foreach (var setter in new[]
                 {
                     "SetAutostartEnabled", "SetWatchEnabled",
                     // v0.7.4 : l'intervalle passe par WatchIntervalSelector
                     // (boutons d'options), plus par le menu déroulant.
                     "WatchIntervalSelector.Select", "SetWindowsNotificationsEnabled",
                     "NotificationCenter.ClearHistory" /* v0.8.1 : base + écran */
                 })
            Assert.Contains(setter, code);
        Assert.Equal(1, CountOccurrences(code, "\"Notifications Windows\","));
        Assert.Contains("Bibliothèque et reconnaissance", code);
        Assert.Contains("Version de l'application", code);
        Assert.Contains("Ouvrir le dossier des données", code);
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0, index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }

    // 3. Textes collés : en-têtes titre + compteur/valeur

    [Fact]
    public void Aucun_dockpanel_ne_colle_son_dernier_element_au_titre()
    {
        var xamlFiles = Directory.GetFiles(
            SourceRoot(), "*.xaml", SearchOption.AllDirectories);
        Assert.NotEmpty(xamlFiles);
        foreach (var file in xamlFiles)
        {
            var text = File.ReadAllText(file);
            // Cause racine du bug : sans LastChildFill="False", le
            // dernier élément remplit l'espace restant et son texte,
            // aligné à gauche, se colle au titre.
            Assert.DoesNotContain("<DockPanel>", text);
            Assert.DoesNotContain("<DockPanel ", text.Replace(
                "<DockPanel LastChildFill=\"False\">", string.Empty));
        }

        // L'exemple signalé par Liam, et ses voisins du même motif.
        var fileManager = ReadSource("Modules", "FileManager", "Views",
            "FileManagerView.xaml");
        Assert.Contains("EMPLACEMENTS RAPIDES", fileManager);
        Assert.Contains("FolderCountText", fileManager);
        Assert.Contains("Margin=\"16,0,0,0\"", fileManager);
        foreach (var parts in new[]
                 {
                     new[] { "Modules", "HardwareMonitor", "Views", "HardwareMonitorView.xaml" },
                     new[] { "Modules", "NetworkMonitor", "Views", "NetworkMonitorView.xaml" },
                     new[] { "Modules", "BackupManager", "Views", "BackupManagerView.xaml" }
                 })
            Assert.Contains("Margin=\"16,0,0,0\"", ReadSource(parts));
    }
}
