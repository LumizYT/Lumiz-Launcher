using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using LumizLauncher.Modules.Notes.Models;
using LumizLauncher.Modules.ProjectManager.Models;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// Régressions v0.7.0, retours de Liam après test réel v0.6.0/v0.6.1 :
/// pourcentage Project Manager figé, état manuel inutile, surlignage
/// navigation figé sur Gaming Hub, notes impossibles à nommer,
/// Game Tracker à supprimer, Paramètres décoratifs, textes tronqués.
/// </summary>
public class V070Tests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v070-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private LumizDatabase NewDatabase()
    {
        var db = new LumizDatabase(_root);
        db.Initialize();
        return db;
    }

    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(
            Path.GetDirectoryName(typeof(V070Tests).Assembly.Location)!);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "LumizLauncher")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "LumizLauncher");
    }

    private static string ReadSource(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { SourceRoot() }.Concat(parts).ToArray()));

    // 1. Project Manager : pourcentage + état automatique + pause

    [Fact]
    public void Etape_cochee_augmente_le_pourcentage_immediatement()
    {
        var project = new ProjectEntry { Name = "P" };
        var step1 = new ProjectStep { Title = "A" };
        var step2 = new ProjectStep { Title = "B" };
        project.Steps.Add(step1);
        project.Steps.Add(step2);
        Assert.Equal(0, project.Progress);

        var notified = new List<string?>();
        project.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        step1.IsCompleted = true;
        Assert.Equal(50, project.Progress);
        Assert.Contains(nameof(ProjectEntry.Progress), notified);

        step2.IsCompleted = true;
        Assert.Equal(100, project.Progress);
        Assert.Equal(ProjectStatus.Completed, project.Status);
        Assert.Equal("Terminé", project.StatusLabel);

        step1.IsCompleted = false;
        Assert.Equal(50, project.Progress);
        Assert.Equal(ProjectStatus.InProgress, project.Status);
    }

    [Fact]
    public void Etat_automatique_et_pause_persistee()
    {
        var db = NewDatabase();
        var project = new ProjectEntry { Id = "p1", Name = "P" };
        Assert.Equal(ProjectStatus.InProgress, project.Status); // défaut
        project.Steps.Add(new ProjectStep { Id = "s1", Title = "A", IsCompleted = true });
        Assert.Equal(ProjectStatus.Completed, project.Status);

        // Pause : ne passe pas terminé tout seul, persistée en base.
        project.TogglePause();
        Assert.Equal(ProjectStatus.Paused, project.Status);
        Assert.Equal("▶", project.PauseButtonLabel);
        db.SaveProjects(new[] { project });
        var loaded = Assert.Single(new LumizDatabase(_root).LoadProjects());
        Assert.Equal(ProjectStatus.Paused, loaded.Status);
        Assert.Equal(100, loaded.Progress);

        // Reprise : l'automatique recalcule (tout coché = terminé).
        loaded.TogglePause();
        Assert.Equal(ProjectStatus.Completed, loaded.Status);
        Assert.Equal("⏸", loaded.PauseButtonLabel);

        // Ajouter une étape à un projet terminé le rouvre.
        loaded.Steps.Add(new ProjectStep { Title = "Nouvelle" });
        Assert.Equal(ProjectStatus.InProgress, loaded.Status);
        Assert.Equal(50, loaded.Progress);
    }

    [Fact]
    public void Project_manager_sans_choix_manuel_avec_bouton_pause()
    {
        var xaml = ReadSource("Modules", "ProjectManager", "Views", "ProjectManagerView.xaml");
        Assert.DoesNotContain("ProjectStatusBox", xaml);
        Assert.Contains("PauseProjectButton", xaml);
        Assert.Contains("ÉTAT DU PROJET (AUTOMATIQUE)", xaml);
        var cs = ReadSource("Modules", "ProjectManager", "Views", "ProjectManagerView.xaml.cs");
        Assert.Contains("TogglePause", cs);
        Assert.Contains("SelectedProject_PropertyChanged", cs);
    }

    // 2. Navigation : surlignage suit le module actif

    [Fact]
    public void Navigation_surlignage_suit_le_module_actif()
    {
        var xaml = ReadSource("UI", "Views", "MainView.xaml");
        // Plus aucun bouton actif codé en dur dans le XAML.
        Assert.DoesNotContain("Style=\"{StaticResource SidebarButtonActive}\"", xaml);
        foreach (var tag in new[]
                 {
                     "gaming-hub", "project-manager", "notes", "file-manager",
                     "network-monitor", "backup-manager", "toolbox",
                     "system-cleaner", "hardware-monitor"
                 })
            Assert.Contains($"Tag=\"{tag}\"", xaml);

        var cs = ReadSource("UI", "Views", "MainView.xaml.cs");
        Assert.Contains("UpdateNavHighlight(moduleId)", cs);
        Assert.Contains("SidebarButtonActive", cs);
    }

    // 3. Notes nommables

    [Fact]
    public void Note_renommee_persistee_et_notes_existantes_conservees()
    {
        var db = NewDatabase();
        db.SaveNotes(new[]
        {
            new NoteEntry { Id = "n1", Title = "Ancienne", Content = "à garder" },
            new NoteEntry { Id = "n2", Title = "Nouvelle note", Content = "" }
        });

        var notes = db.LoadNotes();
        var renamed = notes.Single(n => n.Id == "n2");
        var notified = new List<string?>();
        renamed.PropertyChanged += (_, e) => notified.Add(e.PropertyName);
        renamed.Title = "Idées Laboratoire";
        Assert.Contains(nameof(NoteEntry.Title), notified); // liste en direct
        db.SaveNotes(notes);

        var reloaded = new LumizDatabase(_root).LoadNotes();
        Assert.Equal(2, reloaded.Count);
        Assert.Equal("Idées Laboratoire", reloaded.Single(n => n.Id == "n2").Title);
        Assert.Equal("à garder", reloaded.Single(n => n.Id == "n1").Content);

        var xaml = ReadSource("Modules", "Notes", "Views", "NotesView.xaml");
        Assert.Contains("TITRE DE LA NOTE", xaml);
        Assert.Contains("NoteTitleBox", xaml);
    }

    // 4. Game Tracker supprimé, données conservées

    [Fact]
    public void Game_tracker_supprime_sans_lien_mort_donnees_conservees()
    {
        Assert.False(Directory.Exists(
            Path.Combine(SourceRoot(), "Modules", "GameTracker")));
        var xaml = ReadSource("UI", "Views", "MainView.xaml");
        Assert.DoesNotContain("Game Tracker", xaml);
        Assert.DoesNotContain("game-tracker", xaml);
        var cs = ReadSource("UI", "Views", "MainView.xaml.cs");
        Assert.DoesNotContain("game-tracker", cs);
        Assert.False(File.Exists(Path.Combine(
            SourceRoot(), "UI", "Views", "MainView.GameTracker.cs")));

        // Base existante avec données tracker : intacte après ouverture.
        var db = NewDatabase();
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                   $"Data Source={db.DatabasePath}"))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText =
                "INSERT INTO tracker_entries(id,title,status,notes,added_at,updated_at,sort_order) " +
                "VALUES('t1','Zelda','InProgress','','2026-12-01T10:00:00','2026-12-02T10:00:00',0);";
            cmd.ExecuteNonQuery();
        }
        var reopened = new LumizDatabase(_root);
        reopened.Initialize();
        reopened.MigrateLegacyJson();
        using var check = new Microsoft.Data.Sqlite.SqliteConnection(
            $"Data Source={reopened.DatabasePath}");
        check.Open();
        using var count = check.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM tracker_entries WHERE id='t1';";
        Assert.Equal(1L, (long)count.ExecuteScalar()!);
    }

    // 5. Paramètres réels persistés

    [Fact]
    public void Parametres_reels_persistes_avec_effet()
    {
        var db = NewDatabase();
        // Défauts
        Assert.True(BackgroundPreferences.IsAutostartEnabled(db));
        Assert.True(BackgroundPreferences.IsWatchEnabled(db));
        Assert.True(BackgroundPreferences.IsWindowsNotificationsEnabled(db));
        Assert.Equal(30, BackgroundPreferences.GetWatchIntervalMinutes(db));

        BackgroundPreferences.SetAutostartEnabled(db, false);
        BackgroundPreferences.SetWatchEnabled(db, false);
        BackgroundPreferences.SetWindowsNotificationsEnabled(db, false);
        BackgroundPreferences.SetWatchIntervalMinutes(db, 60);

        var reopened = new LumizDatabase(_root);
        Assert.False(BackgroundPreferences.IsAutostartEnabled(reopened));
        Assert.False(BackgroundPreferences.IsWatchEnabled(reopened));
        Assert.False(BackgroundPreferences.IsWindowsNotificationsEnabled(reopened));
        Assert.Equal(60, BackgroundPreferences.GetWatchIntervalMinutes(reopened));

        // Valeur hors liste : repli propre sur 30.
        BackgroundPreferences.SetWatchIntervalMinutes(db, 7);
        Assert.Equal(30, BackgroundPreferences.GetWatchIntervalMinutes(db));

        // L'intervalle des Paramètres pilote réellement la surveillance.
        BackgroundPreferences.SetWatchIntervalMinutes(db, 120);
        var watch = new BackgroundGameWatchService(
            db,
            new FakeDiscovery(),
            new FakeRecognizer(),
            new FakeSink());
        Assert.Equal(TimeSpan.FromMinutes(120), watch.CurrentInterval);
        BackgroundPreferences.SetWatchIntervalMinutes(db, 15);
        Assert.Equal(TimeSpan.FromMinutes(15), watch.CurrentInterval);

        // Le toast Windows respecte le réglage, l'UI expose les réglages.
        var sink = ReadSource("Infrastructure", "Windows", "TrayNotificationSink.cs");
        Assert.Contains("IsWindowsNotificationsEnabled", sink);
        var settings = ReadSource("UI", "Settings", "SettingsView.xaml.cs");
        Assert.Contains("Démarrer avec Windows", settings);
        Assert.Contains("Surveiller les nouveaux jeux", settings);
        Assert.Contains("Notifications Windows", settings);
        Assert.Contains("CreateIntervalSelector", settings);
        // v0.8.1 : effacement via NotificationCenter (base + écran)
        Assert.Contains("NotificationCenter.ClearHistory", settings);
        // Plus de catégories décoratives.
        var settingsXaml = ReadSource("UI", "Settings", "SettingsView.xaml");
        Assert.DoesNotContain("Apparence", settingsXaml);
        Assert.DoesNotContain("Performances", settingsXaml);
        Assert.DoesNotContain("Raccourcis", settingsXaml);
    }

    private sealed class FakeDiscovery : IGameDiscovery
    {
        public Task<IReadOnlyList<GameEntry>> DiscoverAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GameEntry>>(Array.Empty<GameEntry>());
    }

    private sealed class FakeRecognizer : IGameRecognizer
    {
        public bool IsConfigured => true;

        public Task<IReadOnlyList<(GameEntry Application, GameRecognitionResult Recognition)>>
            RecognizeAsync(
                IReadOnlyList<GameEntry> applications,
                CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<(GameEntry, GameRecognitionResult)>>(
                Array.Empty<(GameEntry, GameRecognitionResult)>());
    }

    private sealed class FakeSink : IBackgroundNotificationSink
    {
        public bool Notify(string title, string message, string dedupeKey, bool showToast) => true;
    }

    // 6. Textes entiers

    [Fact]
    public void Aucun_texte_tronque_dans_les_modules()
    {
        foreach (string xaml in Directory.EnumerateFiles(
                     SourceRoot(), "*.xaml", SearchOption.AllDirectories))
        {
            var content = File.ReadAllText(xaml);
            Assert.False(content.Contains("TextTrimming"),
                $"TextTrimming encore présent dans {Path.GetFileName(xaml)}");
        }
        var theme = ReadSource("UI", "Themes", "LumizTheme.xaml");
        foreach (var style in new[]
                 {
                     "LumizTitleStyle", "LumizBodyStyle", "LumizCaptionStyle",
                     "LumizSectionTitleStyle", "LumizLabelStyle"
                 })
        {
            int start = theme.IndexOf($"x:Key=\"{style}\"", StringComparison.Ordinal);
            Assert.True(start >= 0, style);
            int end = theme.IndexOf("</Style>", start, StringComparison.Ordinal);
            Assert.Contains("TextWrapping\" Value=\"Wrap\"", theme[start..end]);
        }
    }
}
