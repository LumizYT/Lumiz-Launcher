using System.IO;
using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services;

/// <summary>
/// Bibliothèque de jeux, stockée dans la base SQLite unique (lumiz.db),
/// source de vérité. Modèle incrémental (v0.5.0), comme Lumiz Search :
/// une fois un jeu enregistré (reconnaissance certaine ou réponse « oui »)
/// ou une réponse donnée (non/ignorer/reporter), tout est gardé en base et
/// jamais réindexé ni reposé. Chaque modification est écrite immédiatement
/// en upsert ciblé, sans rechargement destructeur de la bibliothèque.
/// </summary>
public class GameLibraryService
{
    private readonly LumizDatabase _database;

    public GameLibraryData Data { get; private set; } = new();

    public string FilePath => _database.DatabasePath;

    public GameLibraryService() : this(LumizDatabase.Shared) { }

    public GameLibraryService(LumizDatabase database) => _database = database;

    /// <summary>Restaure l'état depuis la base (aucune réindexation).</summary>
    public void Load() => Data = _database.LoadLibrary();

    /// <summary>
    /// Sauvegarde complète assumée (upserts + suppression ciblée des jeux
    /// absents). Les décisions durables ne sont jamais effacées par ce biais.
    /// </summary>
    public void Save()
    {
        Data.LastSaved = DateTime.Now;
        _database.SaveLibrary(Data);
    }

    /// <summary>
    /// Ajoute un jeu reconnu certain ou confirmé par l'utilisateur et
    /// enregistre la décision « confirmed » : il ne sera plus jamais
    /// réindexé ni reposé. Retourne false s'il était déjà en bibliothèque.
    /// </summary>
    public bool AddGame(GameEntry game)
    {
        ArgumentNullException.ThrowIfNull(game);

        bool exists = Data.Games.Any(existing =>
            existing.Id == game.Id ||
            SamePath(existing.ExecutablePath, game.ExecutablePath));

        if (exists)
            return false;

        // Doublon d'accès (v0.9.9 : Minecraft Store + Minecraft
        // Launcher) : un seul jeu reste, l'entrée au lancement le
        // plus fiable est gardée, jaquette et épinglage fusionnés,
        // et le chemin écarté est ignoré pour ne jamais revenir.
        var duplicate = Data.Games.FirstOrDefault(existing =>
            DuplicateGameRules.AreDuplicates(existing, game));
        if (duplicate is not null)
        {
            var kept = DuplicateGameRules.Preferred(duplicate, game);
            var dropped = ReferenceEquals(kept, duplicate) ? game : duplicate;
            DuplicateGameRules.MergeInto(kept, dropped);
            if (ReferenceEquals(kept, game))
            {
                // Le nouvel accès lance mieux : il remplace l'ancien
                // en gardant son Id (épinglage déjà fusionné).
                game.Id = duplicate.Id;
                int index = Data.Games.IndexOf(duplicate);
                Data.Games[index] = game;
                _database.UpsertGame(game);
                if (!string.IsNullOrWhiteSpace(duplicate.ExecutablePath) &&
                    !SamePath(duplicate.ExecutablePath, game.ExecutablePath))
                    IgnoreApplication(duplicate.ExecutablePath, duplicate.Name);
            }
            else
            {
                _database.UpsertGame(duplicate);
                if (!string.IsNullOrWhiteSpace(game.ExecutablePath))
                    IgnoreApplication(game.ExecutablePath, game.Name);
            }
            if (!string.IsNullOrWhiteSpace(kept.ExecutablePath))
                RecordDecision(kept.ExecutablePath, GameDecisionKind.Confirmed, kept.Name);
            Data.LastSaved = DateTime.Now;
            return false;
        }

        Data.Games.Add(game);
        _database.UpsertGame(game);
        if (!string.IsNullOrWhiteSpace(game.ExecutablePath))
            RecordDecision(game.ExecutablePath, GameDecisionKind.Confirmed, game.Name);
        Data.LastSaved = DateTime.Now;
        return true;
    }

    /// <summary>
    /// Réindexation complète : met à jour un jeu déjà connu avec les
    /// métadonnées fraîches (en préservant Id et épinglage), ou l'ajoute s'il est nouveau.
    /// </summary>
    /// <returns>true si le jeu vient d'être ajouté.</returns>
    public bool AddOrUpdateGame(GameEntry game)
    {
        ArgumentNullException.ThrowIfNull(game);
        var existing = Data.Games.FirstOrDefault(g =>
            g.Id == game.Id || SamePath(g.ExecutablePath, game.ExecutablePath));
        if (existing is null)
            return AddGame(game);

        game.Id = existing.Id;
        // Un ajout manuel le reste, même après réindexation (v0.8.4).
        game.IsManuallyAdded = game.IsManuallyAdded || existing.IsManuallyAdded;
        game.IsPinned = game.IsPinned || existing.IsPinned;
        // Champs historiques préservés tels quels, plus alimentés.
        game.PlayTime = existing.PlayTime;
        game.LastPlayed = existing.LastPlayed;
        // Une réindexation ne doit jamais effacer une jaquette déjà là.
        if (string.IsNullOrWhiteSpace(game.CoverImagePath))
            game.CoverImagePath = existing.CoverImagePath;
        if (string.IsNullOrWhiteSpace(game.CoverImageUrl))
            game.CoverImageUrl = existing.CoverImageUrl;
        int index = Data.Games.IndexOf(existing);
        Data.Games[index] = game;
        _database.UpsertGame(game);
        if (!string.IsNullOrWhiteSpace(game.ExecutablePath))
            RecordDecision(game.ExecutablePath, GameDecisionKind.Confirmed, game.Name);
        Data.LastSaved = DateTime.Now;
        return false;
    }

    /// <summary>Résultat purge + covers (v0.9.5).</summary>
    public sealed record FullReindexClearResult(
        int IndexedGamesRemoved, int DecisionsRemoved,
        int MetadataCacheEntriesRemoved, int ManualGamesKept,
        int CoverFilesRemoved, int CoverFilesLocked);

    /// <summary>
    /// Réindexation complète (v0.9.5) : supprime la base des jeux
    /// indexés et tous les fichiers du dossier Covers, puis recharge
    /// l'état (jeux manuels seuls). Le scan qui suit réindexe depuis
    /// zéro. Sécurité : seul un dossier nommé « Covers » est vidé,
    /// fichier par fichier ; un fichier verrouillé (jaquette affichée)
    /// est compté, jamais forcé.
    /// </summary>
    public FullReindexClearResult ClearIndexedGamesAndCovers(
        string coversDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(coversDirectory);
        string full = Path.GetFullPath(coversDirectory);
        if (!string.Equals(Path.GetFileName(
                full.TrimEnd(Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar)),
                "Covers", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(
                "Seul le dossier Covers peut être vidé.", nameof(coversDirectory));

        var purge = _database.ClearIndexedGamesForFullReindex();
        Load();

        int removed = 0, locked = 0;
        if (Directory.Exists(full))
        {
            foreach (string file in Directory.EnumerateFiles(
                         full, "*", SearchOption.AllDirectories))
            {
                try { File.Delete(file); removed++; }
                catch (IOException) { locked++; }
                catch (UnauthorizedAccessException) { locked++; }
            }
        }
        Data.LastSaved = DateTime.Now;
        return new FullReindexClearResult(
            purge.IndexedGamesRemoved, purge.DecisionsRemoved,
            purge.MetadataCacheEntriesRemoved, purge.ManualGamesKept,
            removed, locked);
    }

    public bool RemoveGame(string gameId)
    {
        var game = Data.Games.FirstOrDefault(g => g.Id == gameId);

        if (game == null)
            return false;

        Data.Games.Remove(game);
        _database.DeleteGame(game.Id);
        Data.LastSaved = DateTime.Now;

        return true;
    }

    /// <summary>
    /// Nettoyage des doublons déjà en bibliothèque (v0.9.9 :
    /// Minecraft Microsoft Store + Minecraft Launcher comptés deux
    /// fois chez Liam). Pour chaque famille doublon, l'entrée au
    /// lancement le plus fiable est gardée, l'autre est fusionnée
    /// (jaquette, épinglage) puis retirée et ignorée pour ne
    /// jamais revenir au scan. Un doublon ajouté manuellement n'est
    /// fusionné que dans l'entrée gardée (son statut manuel suit),
    /// jamais perdu silencieusement. Retourne le nombre retiré.
    /// </summary>
    public int MergeDuplicateGames()
    {
        int removed = 0;
        foreach (var group in Data.Games
                     .GroupBy(g => DuplicateGameRules.DuplicateFamilyKey(g))
                     .Where(g => g.Key is not null && g.Count() > 1)
                     .ToList())
        {
            var ordered = group
                .OrderByDescending(DuplicateGameRules.LaunchPreferenceScore)
                .ToList();
            var kept = ordered[0];
            foreach (var duplicate in ordered.Skip(1))
            {
                DuplicateGameRules.MergeInto(kept, duplicate);
                if (RemoveGame(duplicate.Id))
                    removed++;
                if (!string.IsNullOrWhiteSpace(duplicate.ExecutablePath) &&
                    !SamePath(duplicate.ExecutablePath, kept.ExecutablePath))
                    IgnoreApplication(duplicate.ExecutablePath, duplicate.Name);
            }
            _database.UpsertGame(kept);
            if (!string.IsNullOrWhiteSpace(kept.ExecutablePath))
                RecordDecision(kept.ExecutablePath, GameDecisionKind.Confirmed, kept.Name);
        }
        if (removed > 0)
            Data.LastSaved = DateTime.Now;
        return removed;
    }

    /// <summary>
    /// Épingle/désépingle un jeu (v10.0) et persiste immédiatement.
    /// Retourne le nouvel état, ou null si le jeu est introuvable.
    /// </summary>
    public bool? TogglePinned(string gameId)
    {
        var game = Data.Games.FirstOrDefault(g => g.Id == gameId);
        if (game is null) return null;
        game.IsPinned = !game.IsPinned;
        _database.UpsertGame(game);
        Data.LastSaved = DateTime.Now;
        return game.IsPinned;
    }

    /// <summary>Ordre d'affichage : épinglés en haut, puis ordre enregistré.</summary>
    public IReadOnlyList<GameEntry> GamesForDisplay() =>
        Data.Games
            .Select((game, index) => (game, index))
            .OrderByDescending(item => item.game.IsPinned)
            .ThenBy(item => item.index)
            .Select(item => item.game)
            .ToList();

    public void UpdateGame(GameEntry updatedGame)
    {
        ArgumentNullException.ThrowIfNull(updatedGame);

        int index = Data.Games.FindIndex(g => g.Id == updatedGame.Id);

        if (index < 0)
            throw new InvalidOperationException("Jeu introuvable.");

        Data.Games[index] = updatedGame;
        _database.UpsertGame(updatedGame);
        Data.LastSaved = DateTime.Now;
    }

    /// <summary>Réponse « oui » depuis « À vérifier » : ajoute et confirme.</summary>
    public bool ConfirmApplication(GameDecisionRecord review)
    {
        ArgumentNullException.ThrowIfNull(review);
        var game = new GameEntry
        {
            Name = review.DisplayLabel,
            ExecutablePath = review.ExecutablePath,
            InstallPath = Path.GetDirectoryName(review.ExecutablePath) ?? string.Empty,
            IsInstalled = true
        };
        // Un ancien « À vérifier » keyé sur une icône (v0.8.1) donne un
        // jeu lançable : chemin réparé vers l'exe réel, jamais l'icône.
        if (!GameLaunchRules.IsLaunchablePath(game.ExecutablePath))
        {
            string resolved = GameLaunchRules.ResolveLaunchPath(game);
            if (resolved.Length > 0)
            {
                game.ExecutablePath = resolved;
                game.ExecutableName = Path.GetFileName(resolved);
            }
        }
        if (AddGame(game))
            return true;
        // Déjà en bibliothèque : la décision passe quand même à confirmed.
        RecordDecision(review.ExecutablePath, GameDecisionKind.Confirmed, review.DisplayName);
        return false;
    }

    /// <summary>Réponse « non » : refusé définitivement, jamais reproposé.</summary>
    public void RejectApplication(string executablePath, string? displayName = null)
    {
        ValidatePath(executablePath);
        RecordDecision(executablePath, GameDecisionKind.Rejected, displayName);
    }

    public void IgnoreApplication(string executablePath, string? displayName = null)
    {
        ValidatePath(executablePath);
        RecordDecision(executablePath, GameDecisionKind.Ignored, displayName);
    }

    /// <summary>
    /// Reporter : jamais re-notifié automatiquement, reste répondable
    /// dans « À vérifier » du Gaming Hub. Un refus/ignorer déjà enregistré
    /// n'est jamais écrasé par un report.
    /// </summary>
    public void DeferApplication(string executablePath, string? displayName = null)
    {
        ValidatePath(executablePath);

        var current = GetDecision(executablePath);
        if (current is GameDecisionKind.Ignored or GameDecisionKind.Rejected
            or GameDecisionKind.Confirmed)
            return;

        RecordDecision(executablePath, GameDecisionKind.Deferred, displayName);
    }

    /// <summary>Décision durable en mémoire (chargée depuis la base), ou null.</summary>
    public GameDecisionKind? GetDecision(string executablePath) =>
        Data.Decisions.FirstOrDefault(d => SamePath(d.ExecutablePath, executablePath))
            ?.Decision;

    public bool IsIgnored(string executablePath) =>
        GetDecision(executablePath) == GameDecisionKind.Ignored;

    public bool IsDeferred(string executablePath) =>
        GetDecision(executablePath) == GameDecisionKind.Deferred;

    public bool IsRejected(string executablePath) =>
        GetDecision(executablePath) == GameDecisionKind.Rejected;

    public bool IsConfirmed(string executablePath) =>
        GetDecision(executablePath) == GameDecisionKind.Confirmed;

    /// <summary>
    /// Déjà connu : en bibliothèque ou décision déjà prise (oui/non/
    /// ignorer/reporter). Un candidat connu n'est jamais réindexé ni reposé.
    /// </summary>
    public bool IsKnown(string executablePath) =>
        Data.Games.Any(g => SamePath(g.ExecutablePath, executablePath)) ||
        GetDecision(executablePath) is not null;

    /// <summary>Applications reportées, répondables dans « À vérifier ».</summary>
    public IReadOnlyList<GameDecisionRecord> DeferredReviews =>
        Data.Decisions
            .Where(d => d.Decision == GameDecisionKind.Deferred)
            .OrderBy(d => d.DisplayLabel, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// Marque un jeu connu disparu (is_installed=0) ou revenu, sans le
    /// supprimer ni reposer de question. Retourne true si l'état a changé.
    /// </summary>
    public bool SetInstalled(string executablePath, bool installed)
    {
        var game = Data.Games.FirstOrDefault(g => SamePath(g.ExecutablePath, executablePath));
        if (game is null || game.IsInstalled == installed)
            return false;
        game.IsInstalled = installed;
        _database.SetGameInstalled(game.ExecutablePath, installed);
        return true;
    }

    /// <summary>Efface explicitement une décision (seul moyen de la reposer).</summary>
    public void RemoveApplicationDecision(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            return;

        _database.ClearGameDecision(executablePath);
        Data.Decisions.RemoveAll(d => SamePath(d.ExecutablePath, executablePath));
        SyncDecisionLists();
    }

    private void RecordDecision(
        string executablePath, GameDecisionKind decision, string? displayName)
    {
        _database.RecordGameDecision(executablePath, decision, displayName);
        var existing = Data.Decisions.FirstOrDefault(
            d => SamePath(d.ExecutablePath, executablePath));
        if (existing is null)
        {
            Data.Decisions.Add(new GameDecisionRecord
            {
                ExecutablePath = executablePath.Trim(),
                Decision = decision,
                DecidedAt = DateTime.UtcNow,
                DisplayName = displayName
            });
        }
        else
        {
            if (existing.Decision != decision)
                existing.DecidedAt = DateTime.UtcNow;
            existing.Decision = decision;
            if (!string.IsNullOrWhiteSpace(displayName))
                existing.DisplayName = displayName;
        }
        SyncDecisionLists();
        Data.LastSaved = DateTime.Now;
    }

    private void SyncDecisionLists()
    {
        Data.IgnoredApplications = PathsOf(GameDecisionKind.Ignored);
        Data.DeferredApplications = PathsOf(GameDecisionKind.Deferred);
        Data.RejectedApplications = PathsOf(GameDecisionKind.Rejected);
    }

    private List<string> PathsOf(GameDecisionKind kind) => Data.Decisions
        .Where(d => d.Decision == kind)
        .Select(d => d.ExecutablePath)
        .ToList();

    private static bool SamePath(string first, string second)
    {
        if (string.IsNullOrWhiteSpace(first) ||
            string.IsNullOrWhiteSpace(second))
            return false;

        return string.Equals(
            LumizDatabase.NormalizePath(first),
            LumizDatabase.NormalizePath(second),
            StringComparison.Ordinal);
    }

    private static void ValidatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Le chemin ne peut pas être vide.", nameof(path));
    }
}
