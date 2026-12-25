using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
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
    public const int CurrentSchemaVersion = 8;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _rootDirectory;
    private readonly object _gate = new();

    public string DatabasePath { get; }

    /// <summary>
    /// Dossier racine des données de la saveur compilée (v0.9.0) :
    /// Liam = %LocalAppData%\Laboratoire Lumiz\Lumiz Launcher,
    /// public = %LocalAppData%\Launcher. Voir AppIdentity.
    /// </summary>
    public static string DefaultRootDirectory =>
        LumizLauncher.Core.Services.AppIdentity.DefaultDataDirectory;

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
        DatabasePath = Path.Combine(rootDirectory,
            LumizLauncher.Core.Services.AppIdentity.DatabaseFileName);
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
            if (version < 4) CreateSchemaV4(connection, tx);
            if (version < 5) CreateSchemaV5(connection, tx);
            if (version < 6) CreateSchemaV6(connection, tx);
            if (version < 7) CreateSchemaV7(connection, tx);
            if (version < 8) CreateSchemaV8(connection, tx);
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

    private static void CreateSchemaV4(SqliteConnection c, SqliteTransaction tx)
    {
        // v0.5.0 — modèle incrémental durable :
        // 1) game_decisions connaît les 4 réponses (confirmed = oui ou
        //    reconnaissance certaine, rejected = non, ignored, deferred =
        //    reporter) avec date, nom affiché et chemin normalisé.
        //    Migration depuis v3 sans perte : les décisions ignored/deferred
        //    existantes sont recopiées telles quelles (date = migration).
        // 2) notification_dedupe_keys : clés anti-doublon des notifications
        //    déjà signalées, dans une table séparée que ClearNotifications
        //    et la purge de l'historique n'effacent jamais. Une notification
        //    traitée ou effacée n'est donc jamais re-signalée.
        string now = Format(DateTime.UtcNow);
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                CREATE TABLE game_decisions_v4(
                  executable_path TEXT PRIMARY KEY COLLATE NOCASE,
                  decision TEXT NOT NULL
                    CHECK(decision IN ('confirmed','rejected','ignored','deferred')),
                  decided_at TEXT,
                  display_name TEXT,
                  normalized_path TEXT NOT NULL DEFAULT '');
                """;
            cmd.ExecuteNonQuery();
        }
        // Recopie des décisions v3 (normalized_path calculé en C# : SQLite
        // ne connaît ni les antislashs ni la casse Windows).
        var existing = new List<(string Path, string Decision)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT executable_path, decision FROM game_decisions;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                existing.Add((reader.GetString(0), reader.GetString(1)));
        }
        foreach (var (path, decision) in existing)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR IGNORE INTO game_decisions_v4
                  (executable_path,decision,decided_at,display_name,normalized_path)
                VALUES($p,$d,$t,NULL,$n);
                """;
            cmd.Parameters.AddWithValue("$p", path);
            cmd.Parameters.AddWithValue("$d", decision);
            cmd.Parameters.AddWithValue("$t", now);
            cmd.Parameters.AddWithValue("$n", NormalizePath(path));
            cmd.ExecuteNonQuery();
        }
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                DROP TABLE game_decisions;
                ALTER TABLE game_decisions_v4 RENAME TO game_decisions;
                CREATE INDEX IF NOT EXISTS ix_game_decisions_normalized
                  ON game_decisions(normalized_path);
                CREATE TABLE IF NOT EXISTS notification_dedupe_keys(
                  dedupe_key TEXT PRIMARY KEY,
                  first_seen_at TEXT NOT NULL);
                INSERT OR IGNORE INTO notification_dedupe_keys(dedupe_key,first_seen_at)
                  SELECT dedupe_key, $now FROM notifications WHERE dedupe_key IS NOT NULL;
                """;
            cmd.Parameters.AddWithValue("$now", now);
            cmd.ExecuteNonQuery();
        }
    }

    private static void CreateSchemaV5(SqliteConnection c, SqliteTransaction tx)
    {
        // v0.8.4 — ajout manuel : un jeu ajouté par Liam depuis les
        // Paramètres est marqué et n'est jamais retiré par un scan ou
        // un nettoyage. Colonne ajoutée sans perte pour les bases v4.
        bool hasColumn = false;
        using (var check = c.CreateCommand())
        {
            check.Transaction = tx;
            // Base partielle ancienne sans table games : rien à migrer,
            // le schéma v1 la crée sur une base neuve.
            check.CommandText =
                "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='games';";
            if (Convert.ToInt64(check.ExecuteScalar() ?? 0L,
                    CultureInfo.InvariantCulture) == 0)
                return;
            check.CommandText = "PRAGMA table_info(games);";
            using var reader = check.ExecuteReader();
            while (reader.Read())
                if (reader.GetString(1) == "is_manually_added") hasColumn = true;
        }
        if (hasColumn) return;
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "ALTER TABLE games ADD COLUMN is_manually_added INTEGER NOT NULL DEFAULT 0;";
        cmd.ExecuteNonQuery();
    }

    private static void CreateSchemaV6(SqliteConnection c, SqliteTransaction tx)
    {
        // v1.0 modifiée — épinglage des plaquettes : colonne ajoutée
        // sans perte, jeux existants non épinglés par défaut.
        bool hasGames = false;
        bool hasColumn = false;
        using (var check = c.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText =
                "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='games';";
            hasGames = Convert.ToInt64(check.ExecuteScalar() ?? 0L,
                CultureInfo.InvariantCulture) > 0;
            if (!hasGames) return;
            check.CommandText = "PRAGMA table_info(games);";
            using var reader = check.ExecuteReader();
            while (reader.Read())
                if (reader.GetString(1) == "is_pinned") hasColumn = true;
        }
        if (hasColumn) return;
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "ALTER TABLE games ADD COLUMN is_pinned INTEGER NOT NULL DEFAULT 0;";
        cmd.ExecuteNonQuery();
    }

    private static void CreateSchemaV7(SqliteConnection c, SqliteTransaction tx)
    {
        // v1.1 — déduplication générale : l'identifiant IGDB obtient
        // sa propre colonne, séparée de l'identifiant boutique
        // (appid Steam, AppName Epic…). Migration sans perte ; les
        // anciennes valeurs ambiguës de platform_game_id sont
        // conservées telles quelles et interprétées prudemment par
        // DuplicateGameRules.
        bool hasGames = false;
        bool hasColumn = false;
        using (var check = c.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText =
                "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='games';";
            hasGames = Convert.ToInt64(check.ExecuteScalar() ?? 0L,
                CultureInfo.InvariantCulture) > 0;
            if (!hasGames) return;
            check.CommandText = "PRAGMA table_info(games);";
            using var reader = check.ExecuteReader();
            while (reader.Read())
                if (reader.GetString(1) == "igdb_game_id") hasColumn = true;
        }
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText =
                (hasColumn ? "" : "ALTER TABLE games ADD COLUMN igdb_game_id TEXT;") +
                """
                CREATE TABLE IF NOT EXISTS seen_game_registry(
                  normalized_path TEXT PRIMARY KEY,
                  canonical_title TEXT NOT NULL,
                  executable_path TEXT NOT NULL,
                  display_name TEXT,
                  kept_executable_path TEXT,
                  state TEXT NOT NULL DEFAULT 'present'
                    CHECK(state IN ('present','duplicate','removed')),
                  install_path TEXT, publisher TEXT, developer TEXT,
                  installed_publisher TEXT, release_year INTEGER,
                  platform TEXT, platform_game_id TEXT, igdb_game_id TEXT,
                  cover_image_url TEXT,
                  is_manually_added INTEGER NOT NULL DEFAULT 0,
                  first_seen_at TEXT, last_seen_at TEXT);
                CREATE INDEX IF NOT EXISTS ix_seen_game_registry_title
                  ON seen_game_registry(canonical_title);
                """;
            cmd.ExecuteNonQuery();
        }
    }

    private static void CreateSchemaV8(SqliteConnection c, SqliteTransaction tx)
    {
        // v1.1 corrigée (retour réel 25/12 22 h 08) : le registre
        // caché garde aussi jaquette locale, épinglage et source de
        // découverte, pour restaurer fidèlement une plaquette
        // disparue par une fusion fautive — exactement une, sans
        // ressusciter un retrait explicite (state='removed').
        bool hasTable = false;
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var check = c.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText =
                "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='seen_game_registry';";
            hasTable = Convert.ToInt64(check.ExecuteScalar() ?? 0L,
                CultureInfo.InvariantCulture) > 0;
            if (!hasTable) return;
            check.CommandText = "PRAGMA table_info(seen_game_registry);";
            using var reader = check.ExecuteReader();
            while (reader.Read()) columns.Add(reader.GetString(1));
        }
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        var sql = new System.Text.StringBuilder();
        if (!columns.Contains("cover_image_path"))
            sql.Append("ALTER TABLE seen_game_registry ADD COLUMN cover_image_path TEXT;");
        if (!columns.Contains("is_pinned"))
            sql.Append("ALTER TABLE seen_game_registry ADD COLUMN is_pinned INTEGER NOT NULL DEFAULT 0;");
        if (!columns.Contains("discovery_source"))
            sql.Append("ALTER TABLE seen_game_registry ADD COLUMN discovery_source TEXT;");
        if (sql.Length == 0) return;
        cmd.CommandText = sql.ToString();
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Chemin normalisé pour comparer les exécutables : barres obliques
    /// converties, barres finales retirées, casse ignorée (Windows).
    /// </summary>
    public static string NormalizePath(string? path) =>
        string.IsNullOrWhiteSpace(path)
            ? string.Empty
            : path.Trim().Replace('/', '\\').TrimEnd('\\').ToLowerInvariant();

    private static string DecisionToText(GameDecisionKind decision) => decision switch
    {
        GameDecisionKind.Confirmed => "confirmed",
        GameDecisionKind.Rejected => "rejected",
        GameDecisionKind.Ignored => "ignored",
        _ => "deferred"
    };

    private static GameDecisionKind DecisionFromText(string text) => text switch
    {
        "confirmed" => GameDecisionKind.Confirmed,
        "rejected" => GameDecisionKind.Rejected,
        "ignored" => GameDecisionKind.Ignored,
        _ => GameDecisionKind.Deferred
    };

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

    /// <summary>
    /// Supprime les réponses négatives en cache d'un fournisseur
    /// (v0.9.8, changement/test de clé réussi) et retourne leur
    /// nombre. Positifs conservés.
    /// </summary>
    public int ClearNegativeMetadataCache(string provider)
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText =
                "DELETE FROM metadata_cache WHERE provider=$p " +
                "AND TRIM(payload_json) IN ('[]','{}');";
            cmd.Parameters.AddWithValue("$p", provider);
            return cmd.ExecuteNonQuery();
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
        // Game Tracker supprimé en v0.7.0 (demande de Liam) : la table
        // tracker_entries et ses données sont conservées telles quelles
        // dans la base, sans usage ni interface. La migration du JSON
        // historique reste assurée pour ne rien perdre chez les anciens
        // utilisateurs qui ne l'auraient pas encore migré.
        MigrateOne("tracker", LegacyPath("GameTracker", "games.json"), (c, tx) =>
        {
            var games = ReadJson<List<LegacyTrackedGame>>(LegacyPath("GameTracker", "games.json"));
            InsertLegacyTracker(c, tx, games);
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
                cmd.CommandText = "SELECT * FROM games ORDER BY is_pinned DESC, sort_order, name;";
                using var r = cmd.ExecuteReader();
                while (r.Read()) data.Games.Add(ReadGame(r));
            }
            data.Decisions = LoadDecisions(c, null);
            data.SeenGames = LoadSeenGames(c, null);
            foreach (var decision in data.Decisions)
            {
                switch (decision.Decision)
                {
                    case GameDecisionKind.Ignored:
                        data.IgnoredApplications.Add(decision.ExecutablePath);
                        break;
                    case GameDecisionKind.Deferred:
                        data.DeferredApplications.Add(decision.ExecutablePath);
                        break;
                    case GameDecisionKind.Rejected:
                        data.RejectedApplications.Add(decision.ExecutablePath);
                        break;
                }
            }
            return data;
        }
    }

    private static List<GameDecisionRecord> LoadDecisions(
        SqliteConnection c, SqliteTransaction? tx)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "SELECT executable_path,decision,decided_at,display_name " +
            "FROM game_decisions ORDER BY executable_path;";
        using var r = cmd.ExecuteReader();
        var list = new List<GameDecisionRecord>();
        while (r.Read())
            list.Add(new GameDecisionRecord
            {
                ExecutablePath = r.GetString(0),
                Decision = DecisionFromText(r.GetString(1)),
                DecidedAt = r.IsDBNull(2) ? null : Parse(r.GetString(2)),
                DisplayName = r.IsDBNull(3) ? null : r.GetString(3)
            });
        return list;
    }


    /// <summary>Registre caché des titres vus (v1.1), jamais affiché.</summary>
    private static List<SeenGameRecord> LoadSeenGames(
        SqliteConnection c, SqliteTransaction? tx)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT * FROM seen_game_registry ORDER BY canonical_title, executable_path;";
        using var r = cmd.ExecuteReader();
        string? S(string col) => r[col] is DBNull ? null : (string)r[col];
        var list = new List<SeenGameRecord>();
        while (r.Read())
            list.Add(new SeenGameRecord
            {
                CanonicalTitle = S("canonical_title") ?? string.Empty,
                ExecutablePath = S("executable_path") ?? string.Empty,
                DisplayName = S("display_name"),
                KeptExecutablePath = S("kept_executable_path"),
                State = S("state") ?? "present",
                InstallPath = S("install_path"),
                Publisher = S("publisher"),
                Developer = S("developer"),
                InstalledPublisher = S("installed_publisher"),
                ReleaseYear = r["release_year"] is DBNull ? null
                    : Convert.ToInt32(r["release_year"], CultureInfo.InvariantCulture),
                Platform = S("platform"),
                PlatformGameId = S("platform_game_id"),
                IgdbGameId = S("igdb_game_id"),
                CoverImageUrl = S("cover_image_url"),
                CoverImagePath = S("cover_image_path"),
                IsManuallyAdded = r["is_manually_added"] is not DBNull &&
                    Convert.ToInt64(r["is_manually_added"], CultureInfo.InvariantCulture) != 0,
                IsPinned = r["is_pinned"] is not DBNull &&
                    Convert.ToInt64(r["is_pinned"], CultureInfo.InvariantCulture) != 0,
                DiscoverySource = S("discovery_source")
            });
        return list;
    }

    /// <summary>
    /// Note un titre/accès vu dans le registre caché (v1.1). Une ligne
    /// par chemin d'accès ; l'état present/duplicate/removed dit si
    /// c'est la plaquette gardée, une copie écartée ou un retrait
    /// explicite de l'utilisateur.
    /// </summary>
    public void UpsertSeenGame(SeenGameRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (string.IsNullOrWhiteSpace(record.ExecutablePath) ||
            string.IsNullOrWhiteSpace(record.CanonicalTitle))
            return;
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            string now = Format(DateTime.UtcNow);
            cmd.CommandText = """
                INSERT INTO seen_game_registry(
                  normalized_path,canonical_title,executable_path,display_name,
                  kept_executable_path,state,install_path,publisher,developer,
                  installed_publisher,release_year,platform,platform_game_id,
                  igdb_game_id,cover_image_url,is_manually_added,
                  cover_image_path,is_pinned,discovery_source,
                  first_seen_at,last_seen_at)
                VALUES($norm,$title,$exe,$name,$kept,$state,$install,$pub,$dev,
                  $ipub,$year,$platform,$pgid,$igdbid,$cover,$manual,
                  $coverpath,$pinned,$source,$now,$now)
                ON CONFLICT(normalized_path) DO UPDATE SET
                  canonical_title=excluded.canonical_title,
                  executable_path=excluded.executable_path,
                  display_name=COALESCE(excluded.display_name, display_name),
                  kept_executable_path=excluded.kept_executable_path,
                  state=excluded.state,
                  install_path=COALESCE(excluded.install_path, install_path),
                  publisher=COALESCE(excluded.publisher, publisher),
                  developer=COALESCE(excluded.developer, developer),
                  installed_publisher=COALESCE(excluded.installed_publisher, installed_publisher),
                  release_year=COALESCE(excluded.release_year, release_year),
                  platform=COALESCE(excluded.platform, platform),
                  platform_game_id=COALESCE(excluded.platform_game_id, platform_game_id),
                  igdb_game_id=COALESCE(excluded.igdb_game_id, igdb_game_id),
                  cover_image_url=COALESCE(excluded.cover_image_url, cover_image_url),
                  is_manually_added=MAX(is_manually_added, excluded.is_manually_added),
                  cover_image_path=COALESCE(excluded.cover_image_path, cover_image_path),
                  is_pinned=MAX(is_pinned, excluded.is_pinned),
                  discovery_source=COALESCE(excluded.discovery_source, discovery_source),
                  last_seen_at=excluded.last_seen_at;
                """;
            void P(string n, object? v) => cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
            P("$norm", NormalizePath(record.ExecutablePath));
            P("$title", record.CanonicalTitle);
            P("$exe", record.ExecutablePath.Trim());
            P("$name", record.DisplayName);
            P("$kept", record.KeptExecutablePath);
            P("$state", record.State);
            P("$install", record.InstallPath);
            P("$pub", record.Publisher);
            P("$dev", record.Developer);
            P("$ipub", record.InstalledPublisher);
            P("$year", record.ReleaseYear);
            P("$platform", record.Platform);
            P("$pgid", record.PlatformGameId);
            P("$igdbid", record.IgdbGameId);
            P("$cover", record.CoverImageUrl);
            P("$manual", record.IsManuallyAdded ? 1 : 0);
            P("$coverpath", record.CoverImagePath);
            P("$pinned", record.IsPinned ? 1 : 0);
            P("$source", record.DiscoverySource);
            P("$now", now);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Toutes les décisions durables enregistrées.</summary>
    public List<GameDecisionRecord> LoadGameDecisions()
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            return LoadDecisions(c, null);
        }
    }

    /// <summary>Décision durable pour ce chemin, ou null si jamais tranché.</summary>
    public GameDecisionRecord? GetGameDecision(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return null;
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText =
                "SELECT executable_path,decision,decided_at,display_name FROM game_decisions " +
                "WHERE normalized_path=$n OR executable_path=$p COLLATE NOCASE LIMIT 1;";
            cmd.Parameters.AddWithValue("$n", NormalizePath(executablePath));
            cmd.Parameters.AddWithValue("$p", executablePath.Trim());
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            return new GameDecisionRecord
            {
                ExecutablePath = r.GetString(0),
                Decision = DecisionFromText(r.GetString(1)),
                DecidedAt = r.IsDBNull(2) ? null : Parse(r.GetString(2)),
                DisplayName = r.IsDBNull(3) ? null : r.GetString(3)
            };
        }
    }

    /// <summary>
    /// Enregistre (ou remplace) la décision durable pour un exécutable :
    /// oui/non/ignorer/reporter. Écriture immédiate en base ; la même
    /// question n'est jamais reposée automatiquement ensuite.
    /// </summary>
    public void RecordGameDecision(
        string executablePath, GameDecisionKind decision, string? displayName = null)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            throw new ArgumentException("Le chemin ne peut pas être vide.", nameof(executablePath));
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            UpsertDecision(c, tx, executablePath.Trim(), decision, displayName,
                Format(DateTime.UtcNow));
            tx.Commit();
        }
    }

    /// <summary>Efface explicitement une décision (seul moyen de la reposer).</summary>
    public void ClearGameDecision(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return;
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText =
                "DELETE FROM game_decisions WHERE normalized_path=$n " +
                "OR executable_path=$p COLLATE NOCASE;";
            cmd.Parameters.AddWithValue("$n", NormalizePath(executablePath));
            cmd.Parameters.AddWithValue("$p", executablePath.Trim());
            cmd.ExecuteNonQuery();
        }
    }

    private static void UpsertDecision(
        SqliteConnection c, SqliteTransaction tx, string path,
        GameDecisionKind decision, string? displayName, string decidedAt)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        // Même décision ré-enregistrée : la date d'origine est conservée.
        cmd.CommandText = """
            INSERT INTO game_decisions
              (executable_path,decision,decided_at,display_name,normalized_path)
            VALUES($p,$d,$t,$name,$n)
            ON CONFLICT(executable_path) DO UPDATE SET
              decision=$d,
              decided_at=CASE WHEN game_decisions.decision=$d
                              THEN game_decisions.decided_at ELSE $t END,
              display_name=COALESCE($name, game_decisions.display_name),
              normalized_path=$n;
            """;
        cmd.Parameters.AddWithValue("$p", path.Trim());
        cmd.Parameters.AddWithValue("$d", DecisionToText(decision));
        cmd.Parameters.AddWithValue("$t", decidedAt);
        cmd.Parameters.AddWithValue("$name", (object?)displayName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$n", NormalizePath(path));
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Sauvegarde complète assumée de la bibliothèque : upsert de chaque jeu
    /// présent, suppression ciblée des seuls jeux absents de la liste
    /// (jamais de DELETE global + réinsertion). Les décisions ne sont
    /// jamais effacées ici : elles ne changent que via RecordGameDecision /
    /// ClearGameDecision, pour qu'un état mémoire partiel ne puisse pas
    /// faire reposer une question déjà tranchée.
    /// </summary>
    public void SaveLibrary(GameLibraryData data)
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            var ids = new List<string>();
            for (int i = 0; i < data.Games.Count; i++)
            {
                InsertGame(c, tx, data.Games[i], i);
                ids.Add(data.Games[i].Id);
            }
            DeleteAbsent(c, tx, "games", "id", ids);
            string now = Format(DateTime.UtcNow);
            foreach (string path in data.IgnoredApplications)
                UpsertDecision(c, tx, path, GameDecisionKind.Ignored, null, now);
            foreach (string path in data.DeferredApplications)
                UpsertDecision(c, tx, path, GameDecisionKind.Deferred, null, now);
            foreach (string path in data.RejectedApplications)
                UpsertDecision(c, tx, path, GameDecisionKind.Rejected, null, now);
            tx.Commit();
        }
    }

    /// <summary>Upsert incrémental d'un seul jeu (ajout ou mise à jour).</summary>
    public void UpsertGame(GameEntry game)
    {
        ArgumentNullException.ThrowIfNull(game);
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            int order;
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText =
                    "SELECT COALESCE((SELECT sort_order FROM games WHERE id=$id)," +
                    " (SELECT COALESCE(MAX(sort_order),-1)+1 FROM games));";
                cmd.Parameters.AddWithValue("$id", game.Id ?? string.Empty);
                order = Convert.ToInt32(cmd.ExecuteScalar() ?? 0, CultureInfo.InvariantCulture);
            }
            InsertGame(c, tx, game, order);
            tx.Commit();
        }
    }

    /// <summary>Suppression ciblée d'un jeu (sa décision durable est conservée).</summary>
    public void DeleteGame(string gameId)
    {
        if (string.IsNullOrWhiteSpace(gameId)) return;
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM games WHERE id=$id;";
            cmd.Parameters.AddWithValue("$id", gameId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Résultat d'une purge de réindexation complète (v0.9.5).</summary>
    public sealed record FullReindexPurgeResult(
        int IndexedGamesRemoved, int DecisionsRemoved,
        int MetadataCacheEntriesRemoved, int ManualGamesKept);

    /// <summary>
    /// Réindexation complète explicite (v0.9.5, demande de Liam) :
    /// supprime la base des jeux indexés automatiquement, leurs
    /// décisions « confirmed »/« deferred » (pour qu'ils soient
    /// ré-analysés depuis zéro), le cache de métadonnées IGDB/
    /// SteamGridDB et les clés anti-doublon des notifications de jeux.
    /// Préservés : jeux ajoutés manuellement (leur chemin de jaquette
    /// locale est effacé car les covers sont supprimées, l'URL reste
    /// pour retélécharger), réponses « non »/« ignorer » (jamais
    /// reposées), réglages, projets, notes et notifications.
    /// Les fichiers Covers sont supprimés par GameLibraryService.
    /// </summary>
    public FullReindexPurgeResult ClearIndexedGamesForFullReindex()
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            int Exec(string sql)
            {
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                return cmd.ExecuteNonQuery();
            }
            int Scalar(string sql)
            {
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                return Convert.ToInt32(cmd.ExecuteScalar() ?? 0,
                    CultureInfo.InvariantCulture);
            }
            int manualKept = Scalar(
                "SELECT COUNT(*) FROM games WHERE is_manually_added<>0;");
            // Décisions confirmed/deferred des jeux non manuels : effacées
            // pour une ré-analyse depuis zéro. Non/ignorer intouchées.
            int decisions = Exec("""
                DELETE FROM game_decisions
                WHERE decision IN ('confirmed','deferred')
                  AND normalized_path NOT IN (
                    SELECT lower(replace(executable_path,'/','\'))
                    FROM games WHERE is_manually_added<>0);
                """);
            int games = Exec(
                "DELETE FROM games WHERE is_manually_added=0;");
            Exec("UPDATE games SET cover_image_path=NULL " +
                 "WHERE is_manually_added<>0;");
            int cache = Exec("DELETE FROM metadata_cache;");
            // Registre caché des titres vus : les lignes des jeux
            // indexés purgés partent avec eux (réindexation depuis
            // zéro), celles des jeux manuels et les retraits
            // explicites de l'utilisateur restent.
            Exec("""
                DELETE FROM seen_game_registry
                WHERE state <> 'removed' AND is_manually_added = 0;
                """);
            Exec("DELETE FROM notification_dedupe_keys " +
                 "WHERE dedupe_key LIKE 'game-review:%' " +
                 "OR dedupe_key LIKE 'game-added:%';");
            tx.Commit();
            return new FullReindexPurgeResult(games, decisions, cache, manualKept);
        }
    }

    /// <summary>
    /// Marque un jeu connu installé ou disparu (is_installed) sans le
    /// supprimer ni reposer de question. Retourne true si un jeu a changé.
    /// </summary>
    public bool SetGameInstalled(string executablePath, bool installed)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return false;
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText =
                "UPDATE games SET is_installed=$v WHERE is_installed<>$v AND (" +
                "executable_path=$p COLLATE NOCASE);";
            cmd.Parameters.AddWithValue("$v", installed ? 1 : 0);
            cmd.Parameters.AddWithValue("$p", executablePath.Trim());
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    private static void InsertLibrary(SqliteConnection c, SqliteTransaction tx, GameLibraryData data)
    {
        // Migration JSON historique uniquement (premier lancement).
        for (int i = 0; i < data.Games.Count; i++) InsertGame(c, tx, data.Games[i], i);
        string now = Format(DateTime.UtcNow);
        foreach (string path in data.IgnoredApplications)
            UpsertDecision(c, tx, path, GameDecisionKind.Ignored, null, now);
        foreach (string path in data.DeferredApplications)
            UpsertDecision(c, tx, path, GameDecisionKind.Deferred, null, now);
    }

    /// <summary>
    /// Suppression ciblée des lignes dont l'id n'est plus dans la liste
    /// fournie (sauvegarde complète assumée), dans la même transaction.
    /// </summary>
    private static void DeleteAbsent(
        SqliteConnection c, SqliteTransaction tx, string table, string idColumn,
        IReadOnlyCollection<string> keepIds, string? scopeColumn = null, string? scopeValue = null)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        var sql = new System.Text.StringBuilder($"DELETE FROM {table} WHERE ");
        if (scopeColumn is not null)
        {
            sql.Append($"{scopeColumn}=$scope AND ");
            cmd.Parameters.AddWithValue("$scope", scopeValue);
        }
        if (keepIds.Count == 0)
        {
            sql.Append("1=1;");
        }
        else
        {
            var names = new List<string>();
            int i = 0;
            foreach (string id in keepIds)
            {
                string name = "$keep" + i++;
                names.Add(name);
                cmd.Parameters.AddWithValue(name, id);
            }
            sql.Append($"{idColumn} NOT IN ({string.Join(",", names)});");
        }
        cmd.CommandText = sql.ToString();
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
              verification_source,metadata_last_updated,last_played,play_time_ticks,sort_order,is_manually_added,is_pinned,igdb_game_id)
            VALUES($id,$name,$exe,$install,$exename,$installed,$ipub,$iver,$desc,$dev,$pub,$genres,
              $rdate,$ryear,$rating,$rcount,$players,$rtype,$esrb,$video,$web,$coverp,$coveru,$platform,
              $pgid,$vsrc,$meta,$last,$play,$order,$manual,$pinned,$igdbid);
            """;
        if (string.IsNullOrWhiteSpace(g.Id)) g.Id = Guid.NewGuid().ToString();
        void P(string n, object? v) => cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        P("$id", g.Id);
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
        P("$manual", g.IsManuallyAdded ? 1 : 0);
        P("$pinned", g.IsPinned ? 1 : 0);
        P("$igdbid", g.IgdbGameId);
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
            IgdbGameId = S("igdb_game_id"),
            VerificationSource = S("verification_source"),
            MetadataLastUpdated = Parse(S("metadata_last_updated")),
            LastPlayed = Parse(S("last_played")),
            PlayTime = TimeSpan.FromTicks(Convert.ToInt64(r["play_time_ticks"], CultureInfo.InvariantCulture)),
            IsManuallyAdded = r["is_manually_added"] is not DBNull &&
                Convert.ToInt64(r["is_manually_added"], CultureInfo.InvariantCulture) != 0,
            IsPinned = r["is_pinned"] is not DBNull &&
                Convert.ToInt64(r["is_pinned"], CultureInfo.InvariantCulture) != 0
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

    /// <summary>
    /// Sauvegarde complète assumée : upsert de chaque projet et de ses
    /// étapes, suppression ciblée des seuls projets/étapes absents.
    /// Jamais de DELETE global + réinsertion.
    /// </summary>
    public void SaveProjects(IEnumerable<ProjectEntry> projects)
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            var list = projects.ToList();
            InsertProjects(c, tx, list);
            DeleteAbsent(c, tx, "projects", "id", list.Select(p => p.Id).ToList());
            tx.Commit();
        }
    }

    /// <summary>Upsert incrémental d'un seul projet (et de ses étapes).</summary>
    public void UpsertProject(ProjectEntry project)
    {
        ArgumentNullException.ThrowIfNull(project);
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            InsertProjects(c, tx, new List<ProjectEntry> { project },
                preserveOrderOfExisting: true);
            tx.Commit();
        }
    }

    /// <summary>Suppression ciblée d'un projet (étapes en cascade).</summary>
    public void DeleteProject(string projectId)
    {
        if (string.IsNullOrWhiteSpace(projectId)) return;
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM projects WHERE id=$id;";
            cmd.Parameters.AddWithValue("$id", projectId);
            cmd.ExecuteNonQuery();
        }
    }

    private static void InsertProjects(
        SqliteConnection c, SqliteTransaction tx, List<ProjectEntry> projects,
        bool preserveOrderOfExisting = false)
    {
        for (int i = 0; i < projects.Count; i++)
        {
            var p = projects[i];
            if (string.IsNullOrWhiteSpace(p.Id)) p.Id = Guid.NewGuid().ToString("N");
            int order = i;
            if (preserveOrderOfExisting)
            {
                using var existing = c.CreateCommand();
                existing.Transaction = tx;
                existing.CommandText =
                    "SELECT COALESCE((SELECT sort_order FROM projects WHERE id=$id)," +
                    " (SELECT COALESCE(MAX(sort_order),-1)+1 FROM projects));";
                existing.Parameters.AddWithValue("$id", p.Id);
                order = Convert.ToInt32(existing.ExecuteScalar() ?? 0,
                    CultureInfo.InvariantCulture);
            }
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO projects(id,name,description,notes,status,created_at,updated_at,sort_order)
                    VALUES($id,$name,$desc,$notes,$status,$created,$updated,$order)
                    ON CONFLICT(id) DO UPDATE SET name=$name, description=$desc,
                      notes=$notes, status=$status, created_at=$created,
                      updated_at=$updated, sort_order=$order;
                    """;
                cmd.Parameters.AddWithValue("$id", p.Id);
                cmd.Parameters.AddWithValue("$name", p.Name ?? string.Empty);
                cmd.Parameters.AddWithValue("$desc", p.Description ?? string.Empty);
                cmd.Parameters.AddWithValue("$notes", p.Notes ?? string.Empty);
                cmd.Parameters.AddWithValue("$status", p.Status.ToString());
                cmd.Parameters.AddWithValue("$created", Format(p.CreatedAt));
                cmd.Parameters.AddWithValue("$updated", Format(p.UpdatedAt));
                cmd.Parameters.AddWithValue("$order", order);
                cmd.ExecuteNonQuery();
            }
            var stepIds = new List<string>();
            int j = 0;
            foreach (var step in p.Steps)
            {
                if (string.IsNullOrWhiteSpace(step.Id))
                    step.Id = Guid.NewGuid().ToString("N");
                stepIds.Add(step.Id);
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO project_steps(id,project_id,title,is_completed,sort_order)
                    VALUES($id,$project,$title,$done,$order)
                    ON CONFLICT(id) DO UPDATE SET project_id=$project, title=$title,
                      is_completed=$done, sort_order=$order;
                    """;
                cmd.Parameters.AddWithValue("$id", step.Id);
                cmd.Parameters.AddWithValue("$project", p.Id);
                cmd.Parameters.AddWithValue("$title", step.Title ?? string.Empty);
                cmd.Parameters.AddWithValue("$done", step.IsCompleted ? 1 : 0);
                cmd.Parameters.AddWithValue("$order", j++);
                cmd.ExecuteNonQuery();
            }
            DeleteAbsent(c, tx, "project_steps", "id", stepIds,
                scopeColumn: "project_id", scopeValue: p.Id);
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

    /// <summary>Sauvegarde complète assumée : upserts + suppression ciblée des absentes.</summary>
    public void SaveNotes(IEnumerable<NoteEntry> notes)
    {
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            var list = notes.ToList();
            InsertNotes(c, tx, list);
            DeleteAbsent(c, tx, "notes", "id", list.Select(n => n.Id).ToList());
            tx.Commit();
        }
    }

    /// <summary>Upsert incrémental d'une seule note.</summary>
    public void UpsertNote(NoteEntry note)
    {
        ArgumentNullException.ThrowIfNull(note);
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            InsertNotes(c, tx, new List<NoteEntry> { note }, preserveOrderOfExisting: true);
            tx.Commit();
        }
    }

    /// <summary>Suppression ciblée d'une note.</summary>
    public void DeleteNote(string noteId)
    {
        if (string.IsNullOrWhiteSpace(noteId)) return;
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM notes WHERE id=$id;";
            cmd.Parameters.AddWithValue("$id", noteId);
            cmd.ExecuteNonQuery();
        }
    }

    private static void InsertNotes(
        SqliteConnection c, SqliteTransaction tx, List<NoteEntry> notes,
        bool preserveOrderOfExisting = false)
    {
        for (int i = 0; i < notes.Count; i++)
        {
            var n = notes[i];
            if (string.IsNullOrWhiteSpace(n.Id)) n.Id = Guid.NewGuid().ToString("N");
            int order = i;
            if (preserveOrderOfExisting)
            {
                using var existing = c.CreateCommand();
                existing.Transaction = tx;
                existing.CommandText =
                    "SELECT COALESCE((SELECT sort_order FROM notes WHERE id=$id)," +
                    " (SELECT COALESCE(MAX(sort_order),-1)+1 FROM notes));";
                existing.Parameters.AddWithValue("$id", n.Id);
                order = Convert.ToInt32(existing.ExecuteScalar() ?? 0,
                    CultureInfo.InvariantCulture);
            }
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO notes(id,title,content,created_at,modified_at,sort_order)
                VALUES($id,$title,$content,$created,$modified,$order)
                ON CONFLICT(id) DO UPDATE SET title=$title, content=$content,
                  created_at=$created, modified_at=$modified, sort_order=$order;
                """;
            cmd.Parameters.AddWithValue("$id", n.Id);
            cmd.Parameters.AddWithValue("$title", n.Title ?? string.Empty);
            cmd.Parameters.AddWithValue("$content", n.Content ?? string.Empty);
            cmd.Parameters.AddWithValue("$created", Format(n.CreatedAt));
            cmd.Parameters.AddWithValue("$modified", Format(n.ModifiedAt));
            cmd.Parameters.AddWithValue("$order", order);
            cmd.ExecuteNonQuery();
        }
    }

    // ---------- Game Tracker (supprimé en v0.7.0) ----------
    // Module, vues et API retirés à la demande de Liam. Choix documenté :
    // la table tracker_entries reste en place avec ses données, sans
    // usage, pour ne casser aucune base existante ni perdre l'historique.
    // Seule la migration du JSON historique écrit encore dedans.

    private sealed class LegacyTrackedGame
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Title { get; set; } = string.Empty;
        // Ancien JSON : statut en nombre (enum) ou en texte selon les versions.
        public JsonElement Status { get; set; }
        public string Notes { get; set; } = string.Empty;
        public DateTime AddedAt { get; set; } = DateTime.Now;
        public DateTime UpdatedAt { get; set; } = DateTime.Now;
    }

    private static string LegacyStatusText(JsonElement status) => status.ValueKind switch
    {
        JsonValueKind.Number when status.TryGetInt32(out var n) => n switch
        {
            1 => "InProgress",
            2 => "Completed",
            _ => "ToDiscover"
        },
        JsonValueKind.String when !string.IsNullOrWhiteSpace(status.GetString())
            => status.GetString()!,
        _ => "ToDiscover"
    };

    private static void InsertLegacyTracker(
        SqliteConnection c, SqliteTransaction tx, List<LegacyTrackedGame> games)
    {
        for (int i = 0; i < games.Count; i++)
        {
            var g = games[i];
            if (string.IsNullOrWhiteSpace(g.Id)) g.Id = Guid.NewGuid().ToString("N");
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO tracker_entries(id,title,status,notes,added_at,updated_at,sort_order)
                VALUES($id,$title,$status,$notes,$added,$updated,$order)
                ON CONFLICT(id) DO UPDATE SET title=$title, status=$status,
                  notes=$notes, added_at=$added, updated_at=$updated, sort_order=$order;
                """;
            cmd.Parameters.AddWithValue("$id", g.Id);
            cmd.Parameters.AddWithValue("$title", g.Title ?? string.Empty);
            cmd.Parameters.AddWithValue("$status", LegacyStatusText(g.Status));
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
    /// Persiste une notification. Avec une clé anti-doublon, la clé est
    /// d'abord enregistrée durablement (notification_dedupe_keys, jamais
    /// effacée) : si elle existait déjà — même après effacement de
    /// l'historique, purge ou redémarrage — la notification est écartée
    /// et jamais re-signalée. L'historique est borné aux 100 plus récentes.
    /// </summary>
    /// <returns>true si la notification a été insérée, false si doublon.</returns>
    public bool AddNotification(string title, string message, string? dedupeKey = null) =>
        TryAddNotification(title, message, dedupeKey, out _);

    /// <summary>
    /// Comme <see cref="AddNotification"/>, en rendant l'id exact de la
    /// ligne insérée (v0.8.1). L'ancien chemin relisait « le plus grand
    /// id » après coup : deux publications rapprochées sans clé
    /// anti-doublon pouvaient recevoir le même id à l'écran, et
    /// « marquer comme lu » visait alors la mauvaise carte.
    /// </summary>
    /// <returns>true si la notification a été insérée, false si doublon.</returns>
    public bool TryAddNotification(
        string title, string message, string? dedupeKey, out long id)
    {
        id = 0;
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            if (!string.IsNullOrWhiteSpace(dedupeKey))
            {
                using var keyCmd = c.CreateCommand();
                keyCmd.Transaction = tx;
                keyCmd.CommandText =
                    "INSERT OR IGNORE INTO notification_dedupe_keys(dedupe_key,first_seen_at) " +
                    "VALUES($d,$c);";
                keyCmd.Parameters.AddWithValue("$d", dedupeKey);
                keyCmd.Parameters.AddWithValue("$c", Format(DateTime.UtcNow));
                if (keyCmd.ExecuteNonQuery() == 0)
                {
                    tx.Commit();
                    return false; // déjà signalée un jour : jamais re-signalée
                }
            }
            int inserted;
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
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
                using (var idCmd = c.CreateCommand())
                {
                    idCmd.Transaction = tx;
                    idCmd.CommandText = "SELECT last_insert_rowid();";
                    id = Convert.ToInt64(idCmd.ExecuteScalar() ?? 0L,
                        CultureInfo.InvariantCulture);
                }
                using var prune = c.CreateCommand();
                prune.Transaction = tx;
                prune.CommandText =
                    "DELETE FROM notifications WHERE id NOT IN " +
                    "(SELECT id FROM notifications ORDER BY id DESC LIMIT 100);";
                prune.ExecuteNonQuery();
            }
            tx.Commit();
            return inserted > 0;
        }
    }

    /// <summary>Cette clé anti-doublon a-t-elle déjà été signalée un jour ?</summary>
    public bool HasNotificationDedupeKey(string dedupeKey)
    {
        if (string.IsNullOrWhiteSpace(dedupeKey)) return false;
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText =
                "SELECT COUNT(*) FROM notification_dedupe_keys WHERE dedupe_key=$d;";
            cmd.Parameters.AddWithValue("$d", dedupeKey);
            return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L,
                CultureInfo.InvariantCulture) > 0;
        }
    }

    /// <summary>
    /// Message de bienvenue, une seule fois dans la vie de la base
    /// (v0.8.1, bug signalé par Liam le 21/12 : le message de session
    /// revenait à chaque lancement après lecture ou effacement).
    /// Base neuve : la bienvenue est persistée comme une vraie
    /// notification anti-doublon ; lue ou effacée, sa clé durable
    /// empêche tout retour, redémarrage compris. Base déjà utilisée
    /// par une version précédente (réglages, jeux, décisions, projets,
    /// notes ou notifications présents) : Liam a déjà vu ce message,
    /// on enregistre seulement la clé, sans le réafficher une fois de
    /// plus à la mise à jour.
    /// </summary>
    /// <returns>true si la bienvenue vient d'être insérée.</returns>
    public bool EnsureWelcomeNotification(string title, string message, string dedupeKey)
    {
        if (string.IsNullOrWhiteSpace(dedupeKey)) return false;
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            using (var keyCmd = c.CreateCommand())
            {
                keyCmd.Transaction = tx;
                keyCmd.CommandText =
                    "INSERT OR IGNORE INTO notification_dedupe_keys(dedupe_key,first_seen_at) " +
                    "VALUES($d,$c);";
                keyCmd.Parameters.AddWithValue("$d", dedupeKey);
                keyCmd.Parameters.AddWithValue("$c", Format(DateTime.UtcNow));
                if (keyCmd.ExecuteNonQuery() == 0)
                {
                    tx.Commit();
                    return false; // déjà semée, lue ou effacée : jamais de retour
                }
            }
            bool alreadyUsed;
            using (var check = c.CreateCommand())
            {
                check.Transaction = tx;
                // migration_state est exclue : elle est écrite dès le
                // premier lancement, même sans aucune donnée à migrer.
                check.CommandText =
                    "SELECT EXISTS(SELECT 1 FROM settings) " +
                    "OR EXISTS(SELECT 1 FROM notifications) " +
                    "OR EXISTS(SELECT 1 FROM notification_dedupe_keys WHERE dedupe_key <> $d) " +
                    "OR EXISTS(SELECT 1 FROM games) " +
                    "OR EXISTS(SELECT 1 FROM game_decisions) " +
                    "OR EXISTS(SELECT 1 FROM projects) " +
                    "OR EXISTS(SELECT 1 FROM notes);";
                check.Parameters.AddWithValue("$d", dedupeKey);
                alreadyUsed = Convert.ToInt64(check.ExecuteScalar() ?? 0L,
                    CultureInfo.InvariantCulture) != 0;
            }
            if (alreadyUsed)
            {
                tx.Commit();
                return false;
            }
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText =
                    "INSERT OR IGNORE INTO notifications(title,message,created_at,dedupe_key) VALUES($t,$m,$c,$d);";
                cmd.Parameters.AddWithValue("$t", title ?? string.Empty);
                cmd.Parameters.AddWithValue("$m", message ?? string.Empty);
                cmd.Parameters.AddWithValue("$c", Format(DateTime.UtcNow));
                cmd.Parameters.AddWithValue("$d", dedupeKey);
                int inserted = cmd.ExecuteNonQuery();
                tx.Commit();
                return inserted > 0;
            }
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

    /// <summary>
    /// « Marquer comme lu » (v0.8.1, demande de Liam : la carte doit
    /// disparaître immédiatement, comme sur WhatsApp, et ne jamais
    /// revenir). La ligne affichée est supprimée ; la clé anti-doublon
    /// éventuelle reste dans notification_dedupe_keys, donc la réponse
    /// est enregistrée durablement et la même question n'est jamais
    /// reposée, redémarrage et effacement d'historique compris.
    /// </summary>
    public void DismissNotification(long id)
    {
        if (id <= 0) return;
        Initialize();
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM notifications WHERE id=$id;";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Efface l'historique affiché uniquement. Les clés anti-doublon
    /// (notification_dedupe_keys) sont conservées : une notification
    /// traitée puis effacée n'est jamais re-signalée.
    /// </summary>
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

    private static string? Format(DateTime? value) =>
        value?.ToString("o", CultureInfo.InvariantCulture);

    private static string Format(DateTime value) =>
        value.ToString("o", CultureInfo.InvariantCulture);

    private static DateTime? Parse(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
