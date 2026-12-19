using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.Notes.Models;
using LumizLauncher.Modules.ProjectManager.Models;
using Xunit;

namespace LumizLauncher.Tests;

public sealed class DatabaseTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    /// <summary>Game Tracker supprimé en v0.7.0 : table conservée, lue en SQL brut.</summary>
    private long TrackerRowCount(LumizDatabase db)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
            $"Data Source={db.DatabasePath}");
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM tracker_entries;";
        return (long)cmd.ExecuteScalar()!;
    }

    private void WriteLegacy(string folder, string file, string json)
    {
        string dir = Path.Combine(_root, folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, file), json);
    }

    private void WriteAllLegacy()
    {
        WriteLegacy("GamingHub", "library.json", """
            {"Games":[{"Id":"g1","Name":"Minecraft","ExecutablePath":"C:\\Games\\mc.exe",
              "Genres":["Sandbox"],"PlayTime":"02:30:00","IsInstalled":true}],
             "IgnoredApplications":["C:\\Old\\a.exe"],"DeferredApplications":["C:\\Old\\b.exe"],
             "Version":1,"LastSaved":"2026-12-01T10:00:00"}
            """);
        WriteLegacy("ProjectManager", "projects.json", """
            [{"Id":"p1","Name":"Lumiz","Description":"d","Notes":"n","Status":0,
              "CreatedAt":"2026-12-01T10:00:00","UpdatedAt":"2026-12-02T10:00:00",
              "Steps":[{"Id":"s1","Title":"Étape 1","IsCompleted":true},
                       {"Id":"s2","Title":"Étape 2","IsCompleted":false}]}]
            """);
        WriteLegacy("Notes", "notes.json", """
            [{"Id":"n1","Title":"Idée","Content":"contenu",
              "CreatedAt":"2026-12-01T10:00:00","ModifiedAt":"2026-12-02T10:00:00"}]
            """);
        WriteLegacy("GameTracker", "games.json", """
            [{"Id":"t1","Title":"Zelda","Status":1,"Notes":"top",
              "AddedAt":"2026-12-01T10:00:00","UpdatedAt":"2026-12-02T10:00:00"}]
            """);
    }

    [Fact]
    public void Migration_des_4_json_vers_sqlite()
    {
        WriteAllLegacy();
        var db = new LumizDatabase(_root);
        db.MigrateLegacyJson();

        var library = db.LoadLibrary();
        Assert.Single(library.Games);
        Assert.Equal("Minecraft", library.Games[0].Name);
        Assert.Equal(new[] { "Sandbox" }, library.Games[0].Genres);
        Assert.Equal(TimeSpan.FromHours(2.5), library.Games[0].PlayTime);
        Assert.Equal(new[] { @"C:\Old\a.exe" }, library.IgnoredApplications);
        Assert.Equal(new[] { @"C:\Old\b.exe" }, library.DeferredApplications);

        var projects = db.LoadProjects();
        Assert.Single(projects);
        Assert.Equal(2, projects[0].Steps.Count);
        Assert.True(projects[0].Steps[0].IsCompleted);
        Assert.Equal(50, projects[0].Progress);

        Assert.Single(db.LoadNotes());
        Assert.Equal("Idée", db.LoadNotes()[0].Title);

        // Module supprimé, mais la donnée historique migrée est conservée.
        Assert.Equal(1, TrackerRowCount(db));

        // JSON conservés, copie .bak créée, jamais supprimés.
        foreach (var (folder, file) in new[]
                 { ("GamingHub", "library.json"), ("ProjectManager", "projects.json"),
                   ("Notes", "notes.json"), ("GameTracker", "games.json") })
        {
            Assert.True(File.Exists(Path.Combine(_root, folder, file)));
            Assert.True(File.Exists(Path.Combine(_root, folder, file + ".bak")));
        }
    }

    [Fact]
    public void Migration_idempotente_sans_doublon()
    {
        WriteAllLegacy();
        var db = new LumizDatabase(_root);
        db.MigrateLegacyJson();
        db.MigrateLegacyJson();
        new LumizDatabase(_root).MigrateLegacyJson();

        Assert.Single(db.LoadLibrary().Games);
        Assert.Single(db.LoadProjects());
        Assert.Single(db.LoadNotes());
        Assert.Equal(1, TrackerRowCount(db));
    }

    [Fact]
    public void Sans_json_base_vide_et_utilisable()
    {
        var db = new LumizDatabase(_root);
        db.MigrateLegacyJson();
        Assert.Empty(db.LoadLibrary().Games);
        Assert.Empty(db.LoadProjects());
        Assert.Empty(db.LoadNotes());
        Assert.Equal(0, TrackerRowCount(db));
    }

    [Fact]
    public void Json_illisible_conserve_et_erreur_claire()
    {
        WriteLegacy("Notes", "notes.json", "{pas du json");
        var db = new LumizDatabase(_root);
        Assert.Throws<InvalidDataException>(() => db.MigrateLegacyJson());
        Assert.True(File.Exists(Path.Combine(_root, "Notes", "notes.json")));
    }

    [Fact]
    public void Crud_complet_sur_la_base()
    {
        var db = new LumizDatabase(_root);
        db.Initialize();

        db.SaveLibrary(new GameLibraryData
        {
            Games = { new GameEntry { Id = "g9", Name = "Test", ExecutablePath = @"C:\t.exe" } },
            IgnoredApplications = { @"C:\x.exe" }
        });
        Assert.Equal("Test", db.LoadLibrary().Games[0].Name);
        db.SaveLibrary(new GameLibraryData());
        Assert.Empty(db.LoadLibrary().Games);

        var project = new ProjectEntry { Id = "p9", Name = "P" };
        project.Steps.Add(new ProjectStep { Id = "s9", Title = "S", IsCompleted = true });
        db.SaveProjects(new[] { project });
        Assert.Equal(100, db.LoadProjects()[0].Progress);

        db.SaveNotes(new[] { new NoteEntry { Id = "n9", Title = "T", Content = "C" } });
        Assert.Equal("C", db.LoadNotes()[0].Content);

        Assert.Null(db.GetSetting("absent"));
        db.SetSetting("theme", "graphite");
        db.SetSetting("theme", "doré");
        Assert.Equal("doré", db.GetSetting("theme"));

        db.AddNotification("Titre", "Message");
        var notifications = db.LoadNotifications();
        Assert.Single(notifications);
        Assert.Equal("Titre", notifications[0].Title);
        Assert.False(notifications[0].IsRead);
    }

    [Fact]
    public void Schema_versionne_et_tables_presentes()
    {
        var db = new LumizDatabase(_root);
        db.Initialize();
        db.Initialize(); // idempotent
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
            $"Data Source={db.DatabasePath}");
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table';";
        var tables = new HashSet<string>();
        using (var reader = cmd.ExecuteReader())
            while (reader.Read()) tables.Add(reader.GetString(0));
        foreach (string expected in new[]
                 { "games", "game_decisions", "projects", "project_steps", "notes",
                   "tracker_entries", "settings", "notifications" })
            Assert.Contains(expected, tables);
        cmd.CommandText = "PRAGMA user_version;";
        Assert.Equal((long)LumizDatabase.CurrentSchemaVersion, (long)cmd.ExecuteScalar()!);
    }

    [Fact]
    public void Garde_fou_bindings_xaml_lecture_seule_en_oneway()
    {
        // Garde-fou type Lumiz Search v8 : aucun Binding TwoWay implicite
        // vers une propriété calculée en lecture seule connue.
        string repo = FindRepoRoot();
        // Progress/StatusLabel : propriétés calculées des modules.
        // UnreadCount/BadgeText/HasUnread/CurrentModuleId : ViewModels v0.4.0
        // en lecture seule, tout binding vers elles doit rester OneWay.
        string[] readOnlyProps =
        {
            "Progress", "StatusLabel",
            "UnreadCount", "BadgeText", "HasUnread", "CurrentModuleId"
        };
        foreach (string xaml in Directory.EnumerateFiles(
                     Path.Combine(repo, "LumizLauncher"), "*.xaml", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(xaml);
            foreach (string prop in readOnlyProps)
            {
                Assert.DoesNotContain($"Binding {prop}, Mode=TwoWay", text);
                Assert.DoesNotContain($"Binding Path={prop}, Mode=TwoWay", text);
            }
        }
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "LumizLauncher")))
                dir = dir.Parent;
            if (dir is not null) return dir.FullName;
        }
        throw new InvalidOperationException("Racine du dépôt introuvable.");
    }
}
