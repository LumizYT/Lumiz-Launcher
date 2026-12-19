using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using LumizLauncher.Modules.GameTracker.Models;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.Notes.Models;
using LumizLauncher.Modules.ProjectManager.Models;

namespace LumizLauncher.Core.Data;

/// <summary>
/// Base de données unique de Lumiz Launcher (SQLite, fichier lumiz.db).
/// Remplace les anciens fichiers JSON séparés. Schéma versionné via
/// PRAGMA user_version ; migration automatique et idempotente depuis les
/// JSON historiques au premier lancement, fichiers conservés en .bak.
/// </summary>
public sealed class LumizDatabase
{
    public const int CurrentSchemaVersion = 3;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _rootDirectory;
    private readonly object _gate = new();

    public string DatabasePath { get; }

    /// <summary>Dossier racine des données (%LocalAppData%\Laboratoire Lumiz\Lumiz Launcher).</summary>
    public static string DefaultRootDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Laboratoire Lumiz", "Lumiz Launcher");

    private static readonly Lazy<LumizDatabase> SharedInstance = new(() =>
    {
        var db = new LumizDatabase(DefaultRootDirectory);
        db.Initialize();
        db.MigrateLegacyJson();
        return db;
    });

    /// <summary>Instance partagée de l'application, initialisée et migrée.</summary>
    public static LumizDatabase Shared => SharedInstance.Value;

    public LumizDatabase(string rootDirectory)
    {
        _rootDirectory = rootDirectory;
        DatabasePath = Path.Combine(rootDirectory, "lumiz.db");
    }

    private SqliteConnection Open()
    {
        Directory.CreateDirectory(_rootDirectory);
        var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Shared
            }.ToString());
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    /// <summary>Crée le schéma si besoin et applique les migrations de schéma.</summary>
    public void Initialize()
    {
        lock (_gate)
        {
            using var connection = Open();
            long version;
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "PRAGMA user_version;";
                version = (long)(cmd.ExecuteScalar() ?? 0L);
            }
            if (version >= CurrentSchemaVersion) return;

            using var tx = connection.BeginTransaction();
            if (version < 1) CreateSchemaV1(connection, tx);
            if (version < 2) CreateSchemaV2(connection, tx);
            if (version < 3) CreateSchemaV3(connection, tx);
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = $"PRAGMA user_version={CurrentSchemaVersion};";
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    private static void CreateSchemaV1(SqliteConnection c, SqliteTransaction tx)
    {
        const string sql = """
            CREATE TABLE IF NOT EXISTS games(
              id TEXT PRIMARY KEY, name TEXT NOT NULL, executable_path TEXT NOT NULL DEFAULT '',
              install_path TEXT NOT NULL DEFAULT '', executable_name TEXT, is_installed INTEGER NOT NULL DEFAULT 1,
              installed_publisher TEXT, installed_display_version TEXT, description TEXT, developer TEXT,
              publisher TEXT, genres TEXT NOT NULL DEFAULT '[]', release_date TEXT, release_year INTEGER,
              community_rating REAL, community_rating_count INTEGER, max_players INTEGER, release_type TEXT,
              esrb TEXT, video_url TEXT, website_url TEXT, cover_image_path TEXT, cover_image_url TEXT,
              platform TEXT, platform_game_id TEXT, verification_source TEXT, metadata_last_updated TEXT,
              last_played TEXT, play_time_ticks INTEGER NOT NULL DEFAULT 0, sort_order INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS game_decisions(
              executable_path TEXT PRIMARY KEY COLLATE NOCASE,
              decision TEXT NOT NULL CHECK(decision IN ('ignored','deferred')));
            CREATE TABLE IF NOT EXISTS projects(
              id TEXT PRIMARY KEY, name TEXT NOT NULL DEFAULT '', description TEXT NOT NULL DEFAULT '',
              notes TEXT NOT NULL DEFAULT '', status TEXT NOT NULL DEFAULT 'InProgress',
              created_at TEXT NOT NULL, updated_at TEXT NOT NULL, sort_order INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS project_steps(
              id TEXT PRIMARY KEY, project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
              title TEXT NOT NULL DEFAULT '', is_completed INTEGER NOT NULL DEFAULT 0,
              sort_order INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS notes(
              id TEXT PRIMARY KEY, title TEXT NOT NULL DEFAULT '', content TEXT NOT NULL DEFAULT '',
              created_at TEXT NOT NULL, modified_at TEXT NOT NULL, sort_order INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS tracker_entries(
              id TEXT PRIMARY KEY, title TEXT NOT NULL DEFAULT '', status TEXT NOT NULL DEFAULT 'ToDiscover',
              notes TEXT NOT NULL DEFAULT '', added_at TEXT NOT NULL, updated_at TEXT NOT NULL,
              sort_order INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT);
            CREATE TABLE IF NOT EXISTS notifications(
              id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL DEFAULT '',
              message TEXT NOT NULL DEFAULT '', created_at TEXT NOT NULL, is_read INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS migration_state(
              source TEXT PRIMARY KEY, migrated_at TEXT NOT NULL, item_count INTEGER NOT NULL);
            """;
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void CreateSchemaV2(SqliteConnection c, SqliteTransaction tx)
    {
        // Cache des métadonnées externes (IGDB, SteamGridDB), avec expiration.
        const string sql = """
            CREATE TABLE IF NOT EXISTS metadata_cache(
              provider TEXT NOT NULL, cache_key TEXT NOT NULL,
              payload_json TEXT NOT NULL, fetched_at TEXT NOT NULL,
              expires_at TEXT NOT NULL,
              PRIMARY KEY(provider, cache_key));
            """;
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void CreateSchemaV3(SqliteConnection c, SqliteTransaction tx)
    {
        // Anti-doublon des notifications d'arrière-plan : une même clé
        // (ex. jeu incertain déjà signalé) ne crée qu'une seule notification.
        bool hasDedupeKey = false;
        using (var check = c.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = "PRAGMA table_info(notifications);";
            using var reader = check.ExecuteReader();
            while (reader.Read())
                if (reader.GetString(1) == "dedupe_key") hasDedupeKey = true;
        }
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            (hasDedupeKey ? "" : "ALTER TABLE notifications ADD COLUMN dedupe_key TEXT;") +
            "CREATE UNIQUE INDEX IF NOT EXISTS ux_notifications_dedupe " +
            "ON notifications(dedupe_key) WHERE dedupe_key IS NOT NULL;";
        cmd.ExecuteNonQuery();
    }

    // ---------- Cache de métadonnées externes ----------

    public string? GetMetadataCache(string provider, string key)
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText =
                "SELECT payload_json FROM metadata_cache WHERE provider=$p AND cache_key=$k AND expires_at>$now;";
            cmd.Parameters.AddWithValue("$p", provider);
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$now", Format(DateTime.UtcNow));
            return cmd.ExecuteScalar() as string;
        }
    }

    public void SetMetadataCache(string provider, string key, string payloadJson, TimeSpan ttl)
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                INSERT INTO metadata_cache(provider,cache_key,payload_json,fetched_at,expires_at)
                VALUES($p,$k,$payload,$fetched,$expires)
                ON CONFLICT(provider,cache_key) DO UPDATE SET
                  payload_json=$payload, fetched_at=$fetched, expires_at=$expires;
                """;
            DateTime now = DateTime.UtcNow;
            cmd.Parameters.AddWithValue("$p", provider);
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$payload", payloadJson);
            cmd.Parameters.AddWithValue("$fetched", Format(now));
            cmd.Parameters.AddWithValue("$expires", Format(now.Add(ttl)));
            cmd.ExecuteNonQuery();
        }
    }

    // ---------- Migration depuis les JSON historiques ----------

    private string LegacyPath(params string[] parts) =>
        Path.Combine(new[] { _rootDirectory }.Concat(parts).ToArray());

    /// <summary>
    /// Migre les 4 JSON historiques vers la base. Idempotent : chaque source
    /// n'est migrée qu'une fois (table migration_state), dans une transaction,
    /// compteurs vérifiés, fichier JSON copié en .bak et jamais supprimé.
    /// Un JSON illisible est signalé par exception sans rien écrire.
    /// </summary>
    public void MigrateLegacyJson()
    {
        Initialize();
        MigrateOne("library", LegacyPath("GamingHub", "library.json"), (c, tx) =>
        {
            var data = ReadJson<GameLibraryData>(LegacyPath("GamingHub", "library.json"));
            InsertLibrary(c, tx, data);
            return data.Games.Count + data.IgnoredApplications.Count + data.DeferredApplications.Count;
        });
        MigrateOne("projects", LegacyPath("ProjectManager", "projects.json"), (c, tx) =>
        {
            var projects = ReadJson<List<ProjectEntry>>(LegacyPath("ProjectManager", "projects.json"));
            InsertProjects(c, tx, projects);
            return projects.Count;
        });
        MigrateOne("notes", LegacyPath("Notes", "notes.json"), (c, tx) =>
        {
            var notes = ReadJson<List<NoteEntry>>(LegacyPath("Notes", "notes.json"));
            InsertNotes(c, tx, notes);
            return notes.Count;
        });
        MigrateOne("tracker", LegacyPath("GameTracker", "games.json"), (c, tx) =>
        {
            var games = ReadJson<List<TrackedGame>>(LegacyPath("GameTracker", "games.json"));
            InsertTracker(c, tx, games);
            return games.Count;
        });
    }

    private void MigrateOne(string source, string jsonPath,
        Func<SqliteConnection, SqliteTransaction, int> import)
    {
        lock (_gate)
        {
            using var connection = Open();
            using (var check = connection.CreateCommand())
            {
                check.CommandText = "SELECT COUNT(*) FROM migration_state WHERE source=$s;";
                check.Parameters.AddWithValue("$s", source);
                if ((long)(check.ExecuteScalar() ?? 0L) > 0) return;
            }
            if (!File.Exists(jsonPath))
            {
                // Rien à migrer : on marque la source comme traitée pour
                // ne pas réimporter un JSON créé plus tard par une vieille version.
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "INSERT INTO migration_state(source,migrated_at,item_count) VALUES($s,$t,0);";
                cmd.Parameters.AddWithValue("$s", source);
                cmd.Parameters.AddWithValue("$t", Format(DateTime.UtcNow));
                cmd.ExecuteNonQuery();
                return;
            }

            // Copie de secours avant tout, jamais supprimée.
            File.Copy(jsonPath, jsonPath + ".bak", overwrite: true);

            using var tx = connection.BeginTransaction();
            int count = import(connection, tx);
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO migration_state(source,migrated_at,item_count) VALUES($s,$t,$n);";
                cmd.Parameters.AddWithValue("$s", source);
                cmd.Parameters.AddWithValue("$t", Format(DateTime.UtcNow));
                cmd.Parameters.AddWithValue("$n", count);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    private static T ReadJson<T>(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidDataException($"Fichier {Path.GetFileName(path)} vide ou invalide, conservé tel quel.");
        }
        catch (JsonException ex)
        {
            // Repli sur la sauvegarde .bak historique si elle est lisible.
            string bak = path + ".bak";
            if (File.Exists(bak))
            {
                try
                {
                    return JsonSerializer.Deserialize<T>(File.ReadAllText(bak), JsonOptions)
                        ?? throw new InvalidDataException("Sauvegarde vide.");
                }
                catch { /* on relance l'erreur d'origine ci-dessous */ }
            }
            throw new InvalidDataException(
                $"Fichier {Path.GetFileName(path)} illisible, conservé tel quel, migration interrompue.", ex);
        }
    }

    // ---------- Bibliothèque de jeux ----------

    public GameLibraryData LoadLibrary()
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            var data = new GameLibraryData();
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT * FROM games ORDER BY sort_order, name;";
                using var r = cmd.ExecuteReader();
                while (r.Read()) data.Games.Add(ReadGame(r));
            }
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT executable_path, decision FROM game_decisions ORDER BY executable_path;";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r.GetString(1) == "ignored") data.IgnoredApplications.Add(r.GetString(0));
                    else data.DeferredApplications.Add(r.GetString(0));
                }
            }
            return data;
        }
    }

    public void SaveLibrary(GameLibraryData data)
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            Exec(c, tx, "DELETE FROM games; DELETE FROM game_decisions;");
            InsertLibrary(c, tx, data);
            tx.Commit();
        }
    }

    private static void InsertLibrary(SqliteConnection c, SqliteTransaction tx, GameLibraryData data)
    {
        for (int i = 0; i < data.Games.Count; i++) InsertGame(c, tx, data.Games[i], i);
        foreach (string path in data.IgnoredApplications)
            InsertDecision(c, tx, path, "ignored");
        foreach (string path in data.DeferredApplications)
            InsertDecision(c, tx, path, "deferred");
    }

    private static void InsertDecision(SqliteConnection c, SqliteTransaction tx, string path, string decision)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR IGNORE INTO game_decisions(executable_path,decision) VALUES($p,$d);";
        cmd.Parameters.AddWithValue("$p", path);
        cmd.Parameters.AddWithValue("$d", decision);
        cmd.ExecuteNonQuery();
    }

    private static void InsertGame(SqliteConnection c, SqliteTransaction tx, GameEntry g, int order)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT OR REPLACE INTO games(id,name,executable_path,install_path,executable_name,is_installed,
              installed_publisher,installed_display_version,description,developer,publisher,genres,
              release_date,release_year,community_rating,community_rating_count,max_players,release_type,
              esrb,video_url,website_url,cover_image_path,cover_image_url,platform,platform_game_id,
              verification_source,metadata_last_updated,last_played,play_time_ticks,sort_order)
            VALUES($id,$name,$exe,$install,$exename,$installed,$ipub,$iver,$desc,$dev,$pub,$genres,
              $rdate,$ryear,$rating,$rcount,$players,$rtype,$esrb,$video,$web,$coverp,$coveru,$platform,
              $pgid,$vsrc,$meta,$last,$play,$order);
            """;
        void P(string n, object? v) => cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        P("$id", string.IsNullOrWhiteSpace(g.Id) ? Guid.NewGuid().ToString() : g.Id);
        P("$name", g.Name); P("$exe", g.ExecutablePath); P("$install", g.InstallPath);
        P("$exename", g.ExecutableName); P("$installed", g.IsInstalled ? 1 : 0);
        P("$ipub", g.InstalledPublisher); P("$iver", g.InstalledDisplayVersion);
        P("$desc", g.Description); P("$dev", g.Developer); P("$pub", g.Publisher);
        P("$genres", JsonSerializer.Serialize(g.Genres ?? new List<string>()));
        P("$rdate", Format(g.ReleaseDate)); P("$ryear", g.ReleaseYear);
        P("$rating", g.CommunityRating); P("$rcount", g.CommunityRatingCount);
        P("$players", g.MaxPlayers); P("$rtype", g.ReleaseType); P("$esrb", g.ESRB);
        P("$video", g.VideoUrl); P("$web", g.WebsiteUrl);
        P("$coverp", g.CoverImagePath); P("$coveru", g.CoverImageUrl);
        P("$platform", g.Platform); P("$pgid", g.PlatformGameId);
        P("$vsrc", g.VerificationSource); P("$meta", Format(g.MetadataLastUpdated));
        P("$last", Format(g.LastPlayed)); P("$play", g.PlayTime.Ticks); P("$order", order);
        cmd.ExecuteNonQuery();
    }

    private static GameEntry ReadGame(SqliteDataReader r)
    {
        string? S(string col) => r[col] is DBNull ? null : (string)r[col];
        int? I(string col) => r[col] is DBNull ? null : Convert.ToInt32(r[col], CultureInfo.InvariantCulture);
        double? D(string col) => r[col] is DBNull ? null : Convert.ToDouble(r[col], CultureInfo.InvariantCulture);
        return new GameEntry
        {
            Id = S("id") ?? Guid.NewGuid().ToString(),
            Name = S("name") ?? string.Empty,
            ExecutablePath = S("executable_path") ?? string.Empty,
            InstallPath = S("install_path") ?? string.Empty,
            ExecutableName = S("executable_name"),
            IsInstalled = Convert.ToInt64(r["is_installed"], CultureInfo.InvariantCulture) != 0,
            InstalledPublisher = S("installed_publisher"),
            InstalledDisplayVersion = S("installed_display_version"),
            Description = S("description"), Developer = S("developer"), Publisher = S("publisher"),
            Genres = JsonSerializer.Deserialize<List<string>>(S("genres") ?? "[]") ?? new(),
            ReleaseDate = Parse(S("release_date")), ReleaseYear = I("release_year"),
            CommunityRating = D("community_rating"), CommunityRatingCount = I("community_rating_count"),
            MaxPlayers = I("max_players"), ReleaseType = S("release_type"), ESRB = S("esrb"),
            VideoUrl = S("video_url"), WebsiteUrl = S("website_url"),
            CoverImagePath = S("cover_image_path"), CoverImageUrl = S("cover_image_url"),
            Platform = S("platform"), PlatformGameId = S("platform_game_id"),
            VerificationSource = S("verification_source"),
            MetadataLastUpdated = Parse(S("metadata_last_updated")),
            LastPlayed = Parse(S("last_played")),
            PlayTime = TimeSpan.FromTicks(Convert.ToInt64(r["play_time_ticks"], CultureInfo.InvariantCulture))
        };
    }

    // ---------- Projets ----------

    public List<ProjectEntry> LoadProjects()
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            var projects = new List<ProjectEntry>();
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT * FROM projects ORDER BY sort_order;";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    projects.Add(new ProjectEntry
                    {
                        Id = (string)r["id"], Name = (string)r["name"],
                        Description = (string)r["description"], Notes = (string)r["notes"],
                        Status = Enum.TryParse<ProjectStatus>((string)r["status"], out var s) ? s : ProjectStatus.InProgress,
                        CreatedAt = Parse((string)r["created_at"]) ?? DateTime.Now,
                        UpdatedAt = Parse((string)r["updated_at"]) ?? DateTime.Now
                    });
                }
            }
            foreach (var project in projects)
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT id,title,is_completed FROM project_steps WHERE project_id=$p ORDER BY sort_order;";
                cmd.Parameters.AddWithValue("$p", project.Id);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    project.Steps.Add(new ProjectStep
                    {
                        Id = r.GetString(0), Title = r.GetString(1), IsCompleted = r.GetInt64(2) != 0
                    });
            }
            return projects;
        }
    }

    public void SaveProjects(IEnumerable<ProjectEntry> projects)
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            Exec(c, tx, "DELETE FROM project_steps; DELETE FROM projects;");
            InsertProjects(c, tx, projects.ToList());
            tx.Commit();
        }
    }

    private static void InsertProjects(SqliteConnection c, SqliteTransaction tx, List<ProjectEntry> projects)
    {
        for (int i = 0; i < projects.Count; i++)
        {
            var p = projects[i];
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT OR REPLACE INTO projects(id,name,description,notes,status,created_at,updated_at,sort_order)
                    VALUES($id,$name,$desc,$notes,$status,$created,$updated,$order);
                    """;
                cmd.Parameters.AddWithValue("$id", string.IsNullOrWhiteSpace(p.Id) ? Guid.NewGuid().ToString("N") : p.Id);
                cmd.Parameters.AddWithValue("$name", p.Name ?? string.Empty);
                cmd.Parameters.AddWithValue("$desc", p.Description ?? string.Empty);
                cmd.Parameters.AddWithValue("$notes", p.Notes ?? string.Empty);
                cmd.Parameters.AddWithValue("$status", p.Status.ToString());
                cmd.Parameters.AddWithValue("$created", Format(p.CreatedAt));
                cmd.Parameters.AddWithValue("$updated", Format(p.UpdatedAt));
                cmd.Parameters.AddWithValue("$order", i);
                cmd.ExecuteNonQuery();
            }
            int j = 0;
            foreach (var step in p.Steps)
            {
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT OR REPLACE INTO project_steps(id,project_id,title,is_completed,sort_order)
                    VALUES($id,$project,$title,$done,$order);
                    """;
                cmd.Parameters.AddWithValue("$id", string.IsNullOrWhiteSpace(step.Id) ? Guid.NewGuid().ToString("N") : step.Id);
                cmd.Parameters.AddWithValue("$project", p.Id);
                cmd.Parameters.AddWithValue("$title", step.Title ?? string.Empty);
                cmd.Parameters.AddWithValue("$done", step.IsCompleted ? 1 : 0);
                cmd.Parameters.AddWithValue("$order", j++);
                cmd.ExecuteNonQuery();
            }
        }
    }

    // ---------- Notes ----------

    public List<NoteEntry> LoadNotes()
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT * FROM notes ORDER BY sort_order;";
            using var r = cmd.ExecuteReader();
            var notes = new List<NoteEntry>();
            while (r.Read())
                notes.Add(new NoteEntry
                {
                    Id = (string)r["id"], Title = (string)r["title"], Content = (string)r["content"],
                    CreatedAt = Parse((string)r["created_at"]) ?? DateTime.Now,
                    ModifiedAt = Parse((string)r["modified_at"]) ?? DateTime.Now
                });
            return notes;
        }
    }

    public void SaveNotes(IEnumerable<NoteEntry> notes)
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            Exec(c, tx, "DELETE FROM notes;");
            InsertNotes(c, tx, notes.ToList());
            tx.Commit();
        }
    }

    private static void InsertNotes(SqliteConnection c, SqliteTransaction tx, List<NoteEntry> notes)
    {
        for (int i = 0; i < notes.Count; i++)
        {
            var n = notes[i];
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR REPLACE INTO notes(id,title,content,created_at,modified_at,sort_order)
                VALUES($id,$title,$content,$created,$modified,$order);
                """;
            cmd.Parameters.AddWithValue("$id", string.IsNullOrWhiteSpace(n.Id) ? Guid.NewGuid().ToString("N") : n.Id);
            cmd.Parameters.AddWithValue("$title", n.Title ?? string.Empty);
            cmd.Parameters.AddWithValue("$content", n.Content ?? string.Empty);
            cmd.Parameters.AddWithValue("$created", Format(n.CreatedAt));
            cmd.Parameters.AddWithValue("$modified", Format(n.ModifiedAt));
            cmd.Parameters.AddWithValue("$order", i);
            cmd.ExecuteNonQuery();
        }
    }

    // ---------- Game Tracker ----------

    public List<TrackedGame> LoadTracker()
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT * FROM tracker_entries ORDER BY sort_order;";
            using var r = cmd.ExecuteReader();
            var games = new List<TrackedGame>();
            while (r.Read())
                games.Add(new TrackedGame
                {
                    Id = (string)r["id"], Title = (string)r["title"],
                    Status = Enum.TryParse<GameProgressStatus>((string)r["status"], out var s) ? s : GameProgressStatus.ToDiscover,
                    Notes = (string)r["notes"],
                    AddedAt = Parse((string)r["added_at"]) ?? DateTime.Now,
                    UpdatedAt = Parse((string)r["updated_at"]) ?? DateTime.Now
                });
            return games;
        }
    }

    public void SaveTracker(IEnumerable<TrackedGame> games)
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            Exec(c, tx, "DELETE FROM tracker_entries;");
            InsertTracker(c, tx, games.ToList());
            tx.Commit();
        }
    }

    private static void InsertTracker(SqliteConnection c, SqliteTransaction tx, List<TrackedGame> games)
    {
        for (int i = 0; i < games.Count; i++)
        {
            var g = games[i];
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR REPLACE INTO tracker_entries(id,title,status,notes,added_at,updated_at,sort_order)
                VALUES($id,$title,$status,$notes,$added,$updated,$order);
                """;
            cmd.Parameters.AddWithValue("$id", string.IsNullOrWhiteSpace(g.Id) ? Guid.NewGuid().ToString("N") : g.Id);
            cmd.Parameters.AddWithValue("$title", g.Title ?? string.Empty);
            cmd.Parameters.AddWithValue("$status", g.Status.ToString());
            cmd.Parameters.AddWithValue("$notes", g.Notes ?? string.Empty);
            cmd.Parameters.AddWithValue("$added", Format(g.AddedAt));
            cmd.Parameters.AddWithValue("$updated", Format(g.UpdatedAt));
            cmd.Parameters.AddWithValue("$order", i);
            cmd.ExecuteNonQuery();
        }
    }

    // ---------- Réglages et notifications ----------

    public string? GetSetting(string key)
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT value FROM settings WHERE key=$k;";
            cmd.Parameters.AddWithValue("$k", key);
            return cmd.ExecuteScalar() as string;
        }
    }

    public void SetSetting(string key, string? value)
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v;";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", (object?)value ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }

    public bool GetBoolSetting(string key, bool defaultValue)
    {
        string? raw = GetSetting(key);
        if (raw is null) return defaultValue;
        return raw.Equals("true", StringComparison.OrdinalIgnoreCase) || raw == "1";
    }

    public void SetBoolSetting(string key, bool value) =>
        SetSetting(key, value ? "true" : "false");

    /// <summary>
    /// Persiste une notification. Avec une clé anti-doublon, un doublon est
    /// écarté silencieusement. L'historique est borné aux 100 plus récentes.
    /// </summary>
    /// <returns>true si la notification a été insérée, false si doublon.</returns>
    public bool AddNotification(string title, string message, string? dedupeKey = null)
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            int inserted;
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText =
                    "INSERT OR IGNORE INTO notifications(title,message,created_at,dedupe_key) VALUES($t,$m,$c,$d);";
                cmd.Parameters.AddWithValue("$t", title ?? string.Empty);
                cmd.Parameters.AddWithValue("$m", message ?? string.Empty);
                cmd.Parameters.AddWithValue("$c", Format(DateTime.UtcNow));
                cmd.Parameters.AddWithValue("$d", (object?)dedupeKey ?? DBNull.Value);
                inserted = cmd.ExecuteNonQuery();
            }
            if (inserted > 0)
            {
                using var prune = c.CreateCommand();
                prune.CommandText =
                    "DELETE FROM notifications WHERE id NOT IN " +
                    "(SELECT id FROM notifications ORDER BY id DESC LIMIT 100);";
                prune.ExecuteNonQuery();
            }
            return inserted > 0;
        }
    }

    /// <summary>Id de la notification portant cette clé anti-doublon, ou de la plus récente si null.</summary>
    public long LastNotificationId(string? dedupeKey = null)
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = dedupeKey is null
                ? "SELECT COALESCE(MAX(id),0) FROM notifications;"
                : "SELECT COALESCE(MAX(id),0) FROM notifications WHERE dedupe_key=$d;";
            if (dedupeKey is not null) cmd.Parameters.AddWithValue("$d", dedupeKey);
            return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L, CultureInfo.InvariantCulture);
        }
    }

    public List<(long Id, string Title, string Message, DateTime CreatedAt, bool IsRead, string? DedupeKey)>
        LoadNotifications()
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText =
                "SELECT id,title,message,created_at,is_read,dedupe_key FROM notifications ORDER BY id DESC;";
            using var r = cmd.ExecuteReader();
            var list = new List<(long, string, string, DateTime, bool, string?)>();
            while (r.Read())
                list.Add((r.GetInt64(0), r.GetString(1), r.GetString(2),
                    (Parse(r.GetString(3)) ?? DateTime.UtcNow).ToLocalTime(),
                    r.GetInt64(4) != 0,
                    r.IsDBNull(5) ? null : r.GetString(5)));
            return list;
        }
    }

    public void MarkNotificationRead(long id)
    {
        if (id <= 0) return;
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE notifications SET is_read=1 WHERE id=$id;";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    public void ClearNotifications()
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM notifications;";
            cmd.ExecuteNonQuery();
        }
    }

    // ---------- Utilitaires ----------

    private static void Exec(SqliteConnection c, SqliteTransaction tx, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static string? Format(DateTime? value) =>
        value?.ToString("o", CultureInfo.InvariantCulture);

    private static string Format(DateTime value) =>
        value.ToString("o", CultureInfo.InvariantCulture);

    private static DateTime? Parse(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
