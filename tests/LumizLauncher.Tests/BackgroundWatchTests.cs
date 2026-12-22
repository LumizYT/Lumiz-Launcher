using LumizLauncher.Core.Data;
using LumizLauncher.Core.Interfaces;
using LumizLauncher.Core.Models;
using LumizLauncher.Core.Services;
using LumizLauncher.Modules.GamingHub;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using LumizLauncher.UI.ViewModels;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// Régression v0.4.0 : surveillance d'arrière-plan sobre après le premier
/// scan, ajout certain / doute notifié sans ajout, autostart, ViewModels
/// extraits et contrat de module enrichi.
/// </summary>
public sealed class BackgroundWatchTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-bg-tests-" + Guid.NewGuid().ToString("N"));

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

    private sealed class FakeDiscovery : IGameDiscovery
    {
        public List<GameEntry> Applications = new();
        public int Calls;
        public Task<IReadOnlyList<GameEntry>> DiscoverAsync(
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<GameEntry>>(Applications);
        }
    }

    private sealed class FakeRecognizer : IGameRecognizer
    {
        public bool IsConfigured { get; set; } = true;
        public int Calls;
        public Func<GameEntry, GameRecognitionResult> Decide = app => new()
        {
            Decision = GameRecognitionDecision.Game,
            Confidence = 0.98,
            Reason = "Nom identique et éditeur compatible.",
            MatchedGame = new GameEntry
            {
                Id = app.Id,
                Name = app.Name,
                ExecutablePath = app.ExecutablePath,
                InstallPath = app.InstallPath
            }
        };

        public Task<IReadOnlyList<(GameEntry, GameRecognitionResult)>> RecognizeAsync(
            IReadOnlyList<GameEntry> applications,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            IReadOnlyList<(GameEntry, GameRecognitionResult)> results =
                applications.Select(app => (app, Decide(app))).ToList();
            return Task.FromResult(results);
        }
    }

    /// <summary>Sink réel côté persistance, toast simplement enregistré.</summary>
    private sealed class RecordingSink : IBackgroundNotificationSink
    {
        private readonly LumizDatabase _db;
        public List<(string Title, bool ShowToast)> Toasts = new();
        public RecordingSink(LumizDatabase db) => _db = db;

        public bool Notify(string title, string message, string dedupeKey, bool showToast)
        {
            bool isNew = NotificationCenter.Publish(_db, title, message, dedupeKey);
            if (isNew && showToast) Toasts.Add((title, showToast));
            return isNew;
        }
    }

    private static GameEntry NewApp(string name = "Minecraft",
        string path = @"C:\Steam\steamapps\common\Minecraft\mc.exe") => new()
    {
        Name = name,
        ExecutablePath = path,
        InstallPath = Path.GetDirectoryName(path) ?? string.Empty
    };

    private (BackgroundGameWatchService Watch, FakeDiscovery Discovery,
        FakeRecognizer Recognizer, RecordingSink Sink)
        NewWatch(LumizDatabase db)
    {
        var discovery = new FakeDiscovery();
        var recognizer = new FakeRecognizer();
        var sink = new RecordingSink(db);
        var watch = new BackgroundGameWatchService(db, discovery, recognizer, sink);
        return (watch, discovery, recognizer, sink);
    }

    [Fact]
    public async Task Pas_de_surveillance_avant_le_premier_scan()
    {
        var db = NewDatabase();
        var (watch, discovery, recognizer, _) = NewWatch(db);
        discovery.Applications.Add(NewApp());

        var result = await watch.CheckOnceAsync();

        Assert.True(result.Skipped);
        Assert.Equal(0, discovery.Calls);
        Assert.Equal(0, recognizer.Calls);
        Assert.Empty(db.LoadLibrary().Games);
        Assert.Empty(db.LoadNotifications());
    }

    [Fact]
    public async Task Nouveau_jeu_certain_ajoute_automatiquement()
    {
        var db = NewDatabase();
        BackgroundPreferences.MarkFirstGameScanCompleted(db);
        var (watch, discovery, _, sink) = NewWatch(db);
        discovery.Applications.Add(NewApp());

        var result = await watch.CheckOnceAsync();

        Assert.False(result.Skipped);
        Assert.Equal(1, result.Added);
        var games = db.LoadLibrary().Games;
        Assert.Single(games);
        Assert.Equal("Minecraft", games[0].Name);
        // Notification persistée dans la zone notifications, sans toast.
        var notifications = db.LoadNotifications();
        Assert.Single(notifications);
        Assert.Contains("Minecraft", notifications[0].Title);
        Assert.Empty(sink.Toasts);

        // Deuxième tick : plus aucun candidat, aucun doublon.
        var again = await watch.CheckOnceAsync();
        Assert.Equal(0, again.Candidates);
        Assert.Single(db.LoadLibrary().Games);
        Assert.Single(db.LoadNotifications());
    }

    [Fact]
    public async Task Jeu_incertain_notification_persistee_et_toast_sans_ajout()
    {
        var db = NewDatabase();
        BackgroundPreferences.MarkFirstGameScanCompleted(db);
        var (watch, discovery, recognizer, sink) = NewWatch(db);
        discovery.Applications.Add(NewApp("Jeu Mystère", @"C:\Jeux\mystere.exe"));
        recognizer.Decide = _ => new GameRecognitionResult
        {
            Decision = GameRecognitionDecision.NeedsReview,
            Confidence = 0.75,
            Reason = "Nom identique, mais éditeur insuffisant ou différent."
        };

        var result = await watch.CheckOnceAsync();

        Assert.Equal(1, result.Uncertain);
        Assert.Equal(0, result.Added);
        Assert.Empty(db.LoadLibrary().Games);
        Assert.Contains(@"C:\Jeux\mystere.exe", db.LoadLibrary().DeferredApplications);
        var notifications = db.LoadNotifications();
        Assert.Single(notifications);
        Assert.Contains("Vérification nécessaire", notifications[0].Title);
        Assert.False(notifications[0].IsRead);
        Assert.Single(sink.Toasts); // toast Windows demandé

        // Reporté : jamais re-signalé aux ticks suivants.
        var again = await watch.CheckOnceAsync();
        Assert.Equal(0, again.Candidates);
        Assert.Single(db.LoadNotifications());
        Assert.Single(sink.Toasts);
    }

    [Fact]
    public async Task Surveillance_desactivee_dans_les_reglages_aucune_decouverte()
    {
        var db = NewDatabase();
        BackgroundPreferences.MarkFirstGameScanCompleted(db);
        BackgroundPreferences.SetWatchEnabled(db, false);
        var (watch, discovery, recognizer, _) = NewWatch(db);
        discovery.Applications.Add(NewApp());

        var result = await watch.CheckOnceAsync();

        Assert.True(result.Skipped);
        Assert.Equal(0, discovery.Calls);
        Assert.Equal(0, recognizer.Calls);
    }

    [Fact]
    public async Task Cles_igdb_absentes_une_seule_notification_pas_de_decouverte()
    {
        var db = NewDatabase();
        BackgroundPreferences.MarkFirstGameScanCompleted(db);
        var (watch, discovery, recognizer, sink) = NewWatch(db);
        recognizer.IsConfigured = false;
        discovery.Applications.Add(NewApp());

        Assert.True((await watch.CheckOnceAsync()).Skipped);
        Assert.True((await watch.CheckOnceAsync()).Skipped);

        Assert.Equal(0, discovery.Calls);
        Assert.Single(db.LoadNotifications());
        Assert.Single(sink.Toasts);
    }

    [Fact]
    public void Intervalle_sobre_30_minutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(30), BackgroundGameWatchService.DefaultInterval);
        Assert.True(BackgroundGameWatchService.DefaultInitialDelay >= TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void Bibliotheque_existante_vaut_premier_enregistrement()
    {
        var db = NewDatabase();
        Assert.False(BackgroundPreferences.EnsureFirstScanFlagForExistingLibrary(db));
        Assert.False(BackgroundPreferences.HasCompletedFirstGameScan(db));

        var library = new GameLibraryService(db);
        library.Load();
        Assert.True(library.AddGame(NewApp()));

        Assert.True(BackgroundPreferences.EnsureFirstScanFlagForExistingLibrary(db));
        Assert.True(BackgroundPreferences.HasCompletedFirstGameScan(db));
        // Idempotent.
        Assert.False(BackgroundPreferences.EnsureFirstScanFlagForExistingLibrary(db));
    }

    [Fact]
    public void Autostart_commande_run_et_regle_premier_scan()
    {
        Assert.Equal(
            @"""C:\Program Files\Lumiz Launcher\LumizLauncher.exe"" --background",
            AutostartCommand.BuildRunCommand(
                @"C:\Program Files\Lumiz Launcher\LumizLauncher.exe"));
        Assert.True(AutostartCommand.IsBackgroundLaunch(new[] { "--background" }));
        Assert.False(AutostartCommand.IsBackgroundLaunch(Array.Empty<string>()));
        Assert.Throws<ArgumentException>(() => AutostartCommand.BuildRunCommand(" "));

        var db = NewDatabase();
        // Activé par défaut, mais jamais appliqué avant le premier scan.
        Assert.True(BackgroundPreferences.IsAutostartEnabled(db));
        Assert.False(BackgroundPreferences.ShouldApplyAutostart(db));

        BackgroundPreferences.MarkFirstGameScanCompleted(db);
        Assert.True(BackgroundPreferences.ShouldApplyAutostart(db));

        BackgroundPreferences.SetAutostartEnabled(db, false);
        Assert.False(BackgroundPreferences.ShouldApplyAutostart(db));
        // Préférence persistée en base.
        Assert.False(BackgroundPreferences.IsAutostartEnabled(new LumizDatabase(_root)));
    }

    [Fact]
    public void Notifications_viewmodel_badge_lecture_et_effacement_persistes()
    {
        var db = NewDatabase();
        db.AddNotification("Titre 1", "Message 1");
        db.AddNotification("Titre 2", "Message 2", dedupeKey: "k2");
        // Anti-doublon en base.
        Assert.False(db.AddNotification("Titre 2 bis", "doublon", dedupeKey: "k2"));

        var vm = new NotificationsViewModel(db);
        vm.LoadPersisted();
        Assert.Equal(2, vm.Notifications.Count);
        Assert.Equal(2, vm.UnreadCount);
        Assert.True(vm.HasUnread);
        Assert.Equal("2", vm.BadgeText);

        // v0.8.1 : marquer comme lu fait disparaître la carte tout de
        // suite (écran et base affichée), sans retour au redémarrage.
        vm.MarkRead(vm.Notifications[0]);
        Assert.Equal(1, vm.UnreadCount);
        Assert.Single(vm.Notifications);
        Assert.Single(db.LoadNotifications());
        Assert.False(db.AddNotification("Titre 2 ter", "doublon", dedupeKey: "k2"));

        // Ajout déjà affiché : ignoré.
        vm.Add(vm.Notifications[0]);
        Assert.Single(vm.Notifications);

        vm.Clear();
        Assert.Empty(vm.Notifications);
        Assert.Empty(db.LoadNotifications());
        Assert.False(vm.HasUnread);
    }

    [Fact]
    public void Notifications_viewmodel_badge_plafonne_a_99_plus()
    {
        var vm = new NotificationsViewModel();
        for (int i = 0; i < 105; i++)
            vm.Add(new LauncherNotification { Title = "N" + i });
        Assert.Equal(NotificationsViewModel.MaxNotifications, vm.Notifications.Count);
        Assert.Equal("99+", vm.BadgeText);
    }

    [Fact]
    public void Navigation_viewmodel_modules_et_inconnu()
    {
        var vm = new NavigationViewModel();
        vm.Register("gaming-hub", () => "vue-gaming");
        vm.Register("notes", () => "vue-notes");
        var navigations = new List<(string, object)>();
        vm.NavigationRequested += (id, content) => navigations.Add((id, content));

        Assert.True(vm.TryNavigate("notes"));
        Assert.Equal("notes", vm.CurrentModuleId);
        Assert.Equal(new[] { ("notes", (object)"vue-notes") }, navigations);

        Assert.False(vm.TryNavigate("module-inconnu"));
        Assert.Equal("notes", vm.CurrentModuleId);
        Assert.Single(navigations);
    }

    private sealed class MinimalModule : ILumizModule
    {
        public string Id => "minimal";
        public string Name => "Minimal";
        public string Description => "Module historique sans les nouveaux membres.";
    }

    [Fact]
    public async Task Contrat_module_enrichi_sans_casse_et_tri()
    {
        ILumizModule minimal = new MinimalModule();
        Assert.False(minimal.SupportsBackground);
        Assert.Equal(100, minimal.SortOrder);
        minimal.OnActivated(); // ne doit pas lever
        await minimal.OnBackgroundTickAsync();

        var manager = new ModuleManager();
        manager.RegisterModule(minimal);
        manager.RegisterModule(new GamingHubModule());
        Assert.Equal("gaming-hub", manager.Modules[0].Id); // SortOrder 10 d'abord
        Assert.Single(manager.BackgroundModules);
        Assert.Equal("gaming-hub", manager.BackgroundModules[0].Id);
    }
}
