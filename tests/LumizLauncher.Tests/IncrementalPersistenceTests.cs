using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GameTracker.Models;
using LumizLauncher.Modules.GameTracker.Services;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using LumizLauncher.Modules.Notes.Models;
using LumizLauncher.Modules.Notes.Services;
using LumizLauncher.Modules.ProjectManager.Models;
using LumizLauncher.Modules.ProjectManager.Services;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// Régression v0.5.0 — modèle incrémental durable, comme Lumiz Search :
/// jeux et réponses enregistrés en SQLite, jamais réindexés ni reposés,
/// notifications traitées jamais re-signalées, migration v3 → v4 sans
/// perte, upserts sans rechargement destructeur.
/// Un « redémarrage simulé » = nouvelle instance LumizDatabase sur le
/// même dossier.
/// </summary>
public sealed class IncrementalPersistenceTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v050-tests-" + Guid.NewGuid().ToString("N"));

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

    /// <summary>Redémarrage simulé : nouvelle instance, même dossier.</summary>
    private LumizDatabase Restart() => NewDatabase();

    private sealed class FakeDiscovery : IGameDiscovery
    {
        public List<GameEntry> Applications = new();
        public Task<IReadOnlyList<GameEntry>> DiscoverAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GameEntry>>(Applications);
    }

    private sealed class FakeRecognizer : IGameRecognizer
    {
        public bool IsConfigured => true;
        public int Calls;
        public List<string> RecognizedPaths = new();
        public Func<GameEntry, GameRecognitionResult> Decide = app => new()
        {
            Decision = GameRecognitionDecision.Game,
            Confidence = 0.98,
            Reason = "Certain.",
            MatchedGame = new GameEntry
            {
                Id = app.Id, Name = app.Name,
                ExecutablePath = app.ExecutablePath, InstallPath = app.InstallPath
            }
        };

        public Task<IReadOnlyList<(GameEntry, GameRecognitionResult)>> RecognizeAsync(
            IReadOnlyList<GameEntry> applications,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            RecognizedPaths.AddRange(applications.Select(a => a.ExecutablePath));
            IReadOnlyList<(GameEntry, GameRecognitionResult)> results =
                applications.Select(app => (app, Decide(app))).ToList();
            return Task.FromResult(results);
        }
    }

    private sealed class RecordingSink : IBackgroundNotificationSink
    {
        private readonly LumizDatabase _db;
        public RecordingSink(LumizDatabase db) => _db = db;
        public bool Notify(string title, string message, string dedupeKey, bool showToast) =>
            LumizLauncher.Core.Services.NotificationCenter.Publish(
                _db, title, message, dedupeKey);
    }

    private static GameEntry App(string name, string path) => new()
    {
        Name = name,
        ExecutablePath = path,
        InstallPath = Path.GetDirectoryName(path) ?? string.Empty
    };

    private (BackgroundGameWatchService Watch, FakeDiscovery Discovery,
        FakeRecognizer Recognizer) NewWatch(LumizDatabase db)
    {
        var discovery = new FakeDiscovery();
        var recognizer = new FakeRecognizer();
        var watch = new BackgroundGameWatchService(
            db, discovery, recognizer, new RecordingSink(db));
        return (watch, discovery, recognizer);
    }

    [Fact]
    public async Task Second_lancement_aucune_reindexation_des_connus()
    {
        var db = NewDatabase();
        BackgroundPreferences.MarkFirstGameScanCompleted(db);
        var (watch, discovery, recognizer) = NewWatch(db);
        discovery.Applications.Add(App("Minecraft", @"C:\Jeux\mc.exe"));
        discovery.Applications.Add(App("Outil", @"C:\Outils\outil.exe"));
        recognizer.Decide = app => app.Name == "Outil"
            ? new GameRecognitionResult
            {
                Decision = GameRecognitionDecision.NotGame, Confidence = 0.99,
                Reason = "Pas un jeu."
            }
            : new GameRecognitionResult
            {
                Decision = GameRecognitionDecision.Game, Confidence = 0.98,
                Reason = "Certain.",
                MatchedGame = App(app.Name, app.ExecutablePath)
            };

        var first = await watch.CheckOnceAsync();
        Assert.Equal(2, first.Candidates);
        Assert.Equal(1, recognizer.Calls);

        // Redémarrage simulé : même découverte, rien ne doit être ré-analysé.
        var db2 = Restart();
        var (watch2, discovery2, recognizer2) = NewWatch(db2);
        discovery2.Applications.AddRange(discovery.Applications);

        var second = await watch2.CheckOnceAsync();
        Assert.Equal(0, second.Candidates);
        Assert.Equal(0, recognizer2.Calls); // recognizer jamais appelé pour les connus
        Assert.Single(db2.LoadLibrary().Games);
        Assert.Equal(GameDecisionKind.Confirmed,
            db2.GetGameDecision(@"c:\jeux\MC.EXE")?.Decision); // casse ignorée
        Assert.Equal(GameDecisionKind.Ignored,
            db2.GetGameDecision(@"C:\Outils\outil.exe")?.Decision);
    }

    [Fact]
    public async Task Oui_jamais_repose_apres_redemarrage()
    {
        var db = NewDatabase();
        var library = new GameLibraryService(db);
        library.Load();
        library.DeferApplication(@"C:\Jeux\mystere.exe", "Jeu Mystère");

        // Redémarrage : le reporté est consultable dans « À vérifier ».
        var db2 = Restart();
        var library2 = new GameLibraryService(db2);
        library2.Load();
        var review = Assert.Single(library2.DeferredReviews);
        Assert.Equal("Jeu Mystère", review.DisplayLabel);
        Assert.NotNull(review.DecidedAt);

        // Réponse « oui » : jeu ajouté + décision confirmed durable.
        Assert.True(library2.ConfirmApplication(review));

        var db3 = Restart();
        BackgroundPreferences.MarkFirstGameScanCompleted(db3);
        var (watch, discovery, recognizer) = NewWatch(db3);
        discovery.Applications.Add(App("Jeu Mystère", @"C:\Jeux\mystere.exe"));
        var result = await watch.CheckOnceAsync();

        Assert.Equal(0, result.Candidates);
        Assert.Equal(0, recognizer.Calls);
        Assert.Empty(db3.LoadNotifications());
        Assert.Single(db3.LoadLibrary().Games);
        Assert.Equal(GameDecisionKind.Confirmed,
            db3.GetGameDecision(@"C:\Jeux\mystere.exe")?.Decision);
    }

    [Fact]
    public async Task Non_jamais_repose_apres_redemarrage()
    {
        var db = NewDatabase();
        var library = new GameLibraryService(db);
        library.Load();
        library.DeferApplication(@"C:\Jeux\pasunjeu.exe", "Pas Un Jeu");
        library.RejectApplication(@"C:\Jeux\pasunjeu.exe", "Pas Un Jeu");

        var db2 = Restart();
        BackgroundPreferences.MarkFirstGameScanCompleted(db2);
        var library2 = new GameLibraryService(db2);
        library2.Load();
        Assert.Empty(library2.DeferredReviews);
        Assert.True(library2.IsRejected(@"C:\Jeux\pasunjeu.exe"));
        Assert.Contains(@"C:\Jeux\pasunjeu.exe", db2.LoadLibrary().RejectedApplications);

        var (watch, discovery, recognizer) = NewWatch(db2);
        discovery.Applications.Add(App("Pas Un Jeu", @"C:\Jeux\pasunjeu.exe"));
        var result = await watch.CheckOnceAsync();
        Assert.Equal(0, result.Candidates);
        Assert.Equal(0, recognizer.Calls);
        Assert.Empty(db2.LoadNotifications());
        Assert.Empty(db2.LoadLibrary().Games);
    }

    [Fact]
    public async Task Reporter_jamais_renotifie_meme_apres_effacement()
    {
        var db = NewDatabase();
        BackgroundPreferences.MarkFirstGameScanCompleted(db);
        var (watch, discovery, recognizer) = NewWatch(db);
        discovery.Applications.Add(App("Jeu Mystère", @"C:\Jeux\mystere.exe"));
        recognizer.Decide = _ => new GameRecognitionResult
        {
            Decision = GameRecognitionDecision.NeedsReview, Confidence = 0.7,
            Reason = "Doute."
        };

        var first = await watch.CheckOnceAsync();
        Assert.Equal(1, first.Uncertain);
        Assert.Single(db.LoadNotifications());

        // L'utilisateur efface l'historique, puis redémarre l'app.
        db.ClearNotifications();
        Assert.Empty(db.LoadNotifications());

        var db2 = Restart();
        var (watch2, discovery2, recognizer2) = NewWatch(db2);
        discovery2.Applications.Add(App("Jeu Mystère", @"C:\Jeux\mystere.exe"));
        var second = await watch2.CheckOnceAsync();

        Assert.Equal(0, second.Candidates);
        Assert.Equal(0, recognizer2.Calls);
        Assert.Empty(db2.LoadNotifications()); // jamais re-notifié
        // …mais toujours répondable dans « À vérifier ».
        var library = new GameLibraryService(db2);
        library.Load();
        Assert.Single(library.DeferredReviews);
    }

    [Fact]
    public void Notification_dedupe_survit_a_clear_et_redemarrage()
    {
        var db = NewDatabase();
        Assert.True(db.AddNotification("Titre", "Message", dedupeKey: "game-review:x"));
        Assert.False(db.AddNotification("Titre", "Message", dedupeKey: "game-review:x"));

        db.ClearNotifications();
        Assert.Empty(db.LoadNotifications());
        Assert.True(db.HasNotificationDedupeKey("game-review:x"));
        Assert.False(db.AddNotification("Titre", "Message", dedupeKey: "game-review:x"));

        var db2 = Restart();
        Assert.False(db2.AddNotification("Titre", "Message", dedupeKey: "game-review:x"));
        Assert.Empty(db2.LoadNotifications());
        // Une autre clé reste signalable.
        Assert.True(db2.AddNotification("Autre", "Message", dedupeKey: "game-review:y"));
    }

    [Fact]
    public void Projet_note_tracker_reglage_retrouves_apres_redemarrage()
    {
        var db = NewDatabase();
        var project = new ProjectEntry { Id = "p1", Name = "Lumiz" };
        project.Steps.Add(new ProjectStep { Id = "s1", Title = "Étape 1" });
        db.SaveProjects(new[] { project });
        db.SaveNotes(new[] { new NoteEntry { Id = "n1", Title = "Idée", Content = "v1" } });
        db.SaveTracker(new[] { new TrackedGame { Id = "t1", Title = "Zelda" } });
        db.SetBoolSetting("background.watch_enabled", false);

        // Modifications incrémentales immédiates (upsert unitaire).
        project.Name = "Lumiz modifié";
        project.Steps[0].IsCompleted = true;
        db.UpsertProject(project);
        db.UpsertNote(new NoteEntry { Id = "n1", Title = "Idée", Content = "v2" });
        db.UpsertTrackerEntry(new TrackedGame
        {
            Id = "t1", Title = "Zelda", Status = GameProgressStatus.Completed
        });

        var db2 = Restart();
        var loaded = Assert.Single(db2.LoadProjects());
        Assert.Equal("Lumiz modifié", loaded.Name);
        Assert.True(loaded.Steps[0].IsCompleted);
        Assert.Equal("v2", Assert.Single(db2.LoadNotes()).Content);
        Assert.Equal(GameProgressStatus.Completed,
            Assert.Single(db2.LoadTracker()).Status);
        Assert.False(db2.GetBoolSetting("background.watch_enabled", true));
    }

    [Fact]
    public void Stores_sauvegarde_immediate_et_restauration()
    {
        var db = NewDatabase();
        var projects = new ProjectStore(db);
        projects.Load();
        projects.Projects.Add(new ProjectEntry { Name = "Projet A" });
        projects.Save();

        var notes = new NoteStore(db);
        notes.Load();
        notes.Notes.Add(new NoteEntry { Title = "Note A", Content = "contenu" });
        notes.Save();

        var tracker = new GameTrackerStore(db);
        tracker.Load();
        tracker.Games.Add(new TrackedGame { Title = "Jeu A" });
        tracker.Save();

        var db2 = Restart();
        var projects2 = new ProjectStore(db2);
        projects2.Load();
        Assert.Equal("Projet A", Assert.Single(projects2.Projects).Name);
        var notes2 = new NoteStore(db2);
        notes2.Load();
        Assert.Equal("Note A", Assert.Single(notes2.Notes).Title);
        var tracker2 = new GameTrackerStore(db2);
        tracker2.Load();
        Assert.Equal("Jeu A", Assert.Single(tracker2.Games).Title);
    }

    [Fact]
    public void Sauvegardes_sans_delete_global_ni_perte_de_decisions()
    {
        var db = NewDatabase();
        var library = new GameLibraryService(db);
        library.Load();
        library.AddGame(App("Minecraft", @"C:\Jeux\mc.exe"));
        library.RejectApplication(@"C:\Jeux\non.exe", "Non");
        db.SaveNotes(new[] { new NoteEntry { Id = "n1", Title = "À garder" } });

        // Sauvegarde complète avec un état mémoire partiel : les décisions
        // durables et les autres modules ne sont jamais effacés.
        db.SaveLibrary(new GameLibraryData());
        Assert.Empty(db.LoadLibrary().Games); // suppression ciblée assumée
        Assert.Equal(GameDecisionKind.Rejected,
            db.GetGameDecision(@"C:\Jeux\non.exe")?.Decision);
        Assert.Equal(GameDecisionKind.Confirmed,
            db.GetGameDecision(@"C:\Jeux\mc.exe")?.Decision);
        Assert.Single(db.LoadNotes());

        // Idem entre modules : vider les projets ne touche pas les notes.
        db.SaveProjects(Array.Empty<ProjectEntry>());
        Assert.Single(db.LoadNotes());
    }

    [Fact]
    public async Task Jeu_disparu_marque_non_installe_sans_suppression_ni_question()
    {
        var db = NewDatabase();
        BackgroundPreferences.MarkFirstGameScanCompleted(db);
        var library = new GameLibraryService(db);
        library.Load();
        library.AddGame(App("Minecraft", @"C:\Jeux\mc.exe"));
        library.AddGame(App("Zelda", @"C:\Jeux\zelda.exe"));

        // Découverte sans Minecraft (désinstallé), avec Zelda toujours là.
        var (watch, discovery, recognizer) = NewWatch(db);
        discovery.Applications.Add(App("Zelda", @"C:\Jeux\zelda.exe"));
        var result = await watch.CheckOnceAsync();

        Assert.Equal(1, result.Missing);
        Assert.Equal(0, result.Candidates);
        Assert.Equal(0, recognizer.Calls);
        Assert.Empty(db.LoadNotifications());
        var games = db.LoadLibrary().Games;
        Assert.Equal(2, games.Count); // rien n'est supprimé
        Assert.False(games.Single(g => g.Name == "Minecraft").IsInstalled);
        Assert.True(games.Single(g => g.Name == "Zelda").IsInstalled);

        // Réapparition : redevient installé, toujours sans question.
        discovery.Applications.Add(App("Minecraft", @"C:\Jeux\mc.exe"));
        await watch.CheckOnceAsync();
        Assert.True(db.LoadLibrary().Games
            .Single(g => g.Name == "Minecraft").IsInstalled);
        Assert.Empty(db.LoadNotifications());
    }

    [Fact]
    public void Reindexation_complete_respecte_non_et_ignorer()
    {
        var db = NewDatabase();
        var library = new GameLibraryService(db);
        library.Load();
        library.AddGame(App("Connu", @"C:\Jeux\connu.exe"));
        library.DeferApplication(@"C:\Jeux\reporte.exe", "Reporté");
        library.RejectApplication(@"C:\Jeux\non.exe", "Non");
        library.IgnoreApplication(@"C:\Jeux\ignore.exe", "Ignoré");

        var apps = new[]
        {
            App("Connu", @"C:\Jeux\connu.exe"),
            App("Reporté", @"C:\Jeux\reporte.exe"),
            App("Non", @"C:\Jeux\non.exe"),
            App("Ignoré", @"C:\Jeux\ignore.exe"),
            App("Nouveau", @"C:\Jeux\nouveau.exe")
        };

        // Incrémental : seul le nouveau est candidat.
        var incremental = GameScanPlanner.SelectCandidates(apps, library);
        Assert.Equal(new[] { @"C:\Jeux\nouveau.exe" },
            incremental.Select(a => a.ExecutablePath));

        // Réindexation complète explicite : connu et reporté ré-analysés,
        // non et ignorer toujours respectés.
        var full = GameScanPlanner.SelectCandidates(apps, library, fullReindex: true);
        Assert.Equal(
            new[] { @"C:\Jeux\connu.exe", @"C:\Jeux\reporte.exe", @"C:\Jeux\nouveau.exe" },
            full.Select(a => a.ExecutablePath));
    }

    [Fact]
    public void Migration_v3_vers_v4_sans_perte()
    {
        Directory.CreateDirectory(_root);
        string dbPath = Path.Combine(_root, "lumiz.db");
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                   $"Data Source={dbPath}"))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE game_decisions(
                  executable_path TEXT PRIMARY KEY COLLATE NOCASE,
                  decision TEXT NOT NULL CHECK(decision IN ('ignored','deferred')));
                INSERT INTO game_decisions VALUES('C:\Old\a.exe','ignored');
                INSERT INTO game_decisions VALUES('C:\Jeux\Mystere.exe','deferred');
                CREATE TABLE notifications(
                  id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL DEFAULT '',
                  message TEXT NOT NULL DEFAULT '', created_at TEXT NOT NULL,
                  is_read INTEGER NOT NULL DEFAULT 0, dedupe_key TEXT);
                INSERT INTO notifications(title,message,created_at,dedupe_key)
                  VALUES('Vérification','msg','2026-12-18T10:00:00','game-review:c:\jeux\mystere.exe');
                PRAGMA user_version=3;
                """;
            cmd.ExecuteNonQuery();
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var db = new LumizDatabase(_root);
        db.Initialize();
        db.Initialize(); // idempotent

        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                   $"Data Source={dbPath}"))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA user_version;";
            Assert.Equal(4L, (long)cmd.ExecuteScalar()!);
            cmd.CommandText =
                "SELECT normalized_path FROM game_decisions " +
                "WHERE executable_path='C:\\Jeux\\Mystere.exe';";
            Assert.Equal(@"c:\jeux\mystere.exe", (string)cmd.ExecuteScalar()!);
        }

        var decisions = db.LoadGameDecisions();
        Assert.Equal(2, decisions.Count);
        Assert.Equal(GameDecisionKind.Ignored,
            decisions.Single(d => d.ExecutablePath == @"C:\Old\a.exe").Decision);
        var deferred = decisions.Single(d => d.Decision == GameDecisionKind.Deferred);
        Assert.NotNull(deferred.DecidedAt);

        // Les nouvelles décisions sont acceptées par le schéma v4.
        db.RecordGameDecision(@"C:\Jeux\oui.exe", GameDecisionKind.Confirmed, "Oui");
        db.RecordGameDecision(@"C:\Jeux\non.exe", GameDecisionKind.Rejected, "Non");
        Assert.Equal(4, db.LoadGameDecisions().Count);

        // La clé anti-doublon v3 est reprise : effacer ne la fait pas revenir.
        Assert.True(db.HasNotificationDedupeKey(@"game-review:c:\jeux\mystere.exe"));
        db.ClearNotifications();
        Assert.False(db.AddNotification(
            "Vérification", "msg", dedupeKey: @"game-review:c:\jeux\mystere.exe"));
    }
}
