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
    public void Load()
    {
        Data = _database.LoadLibrary();
        // Auto-réparation v1.1 corrigée : une plaquette confirmée
        // disparue par une fusion fautive (retour réel 25/12 22 h 08,
        // Aniimo/Meccha/Petit Planet/Among Us absents) est restaurée
        // depuis le registre caché, exactement une fois. Un retrait
        // explicite (removed/ignoré/refusé) n'est jamais ressuscité.
        RestoreMissingSeenGames();
        // Registre caché des titres vus (v1.1) : les jeux déjà en
        // bibliothèque y sont notés, pour reconnaître une deuxième
        // copie du même titre dès le prochain scan, même si elle
        // arrive par une autre source avec un autre exe.
        foreach (var game in Data.Games)
            RegisterSeenGame(game, "present", game.ExecutablePath);
    }

    /// <summary>Note un jeu/accès dans le registre caché des titres vus.</summary>
    public void RegisterSeenGame(GameEntry game, string state, string? keptPath)
    {
        if (string.IsNullOrWhiteSpace(game.ExecutablePath))
            return;
        string title = DuplicateGameRules.CanonicalTitle(game);
        if (title.Length == 0)
            return;
        // Un retrait explicite ne se dégrade jamais en simple
        // doublon : sinon une autre copie pourrait restaurer le jeu
        // retiré par Liam au scan suivant.
        var prior = Data.SeenGames.FirstOrDefault(r =>
            SamePath(r.ExecutablePath, game.ExecutablePath));
        if (prior is { State: "removed" } && state == "duplicate")
        {
            state = "removed";
            keptPath = null;
        }
        var record = new SeenGameRecord
        {
            CanonicalTitle = title,
            ExecutablePath = game.ExecutablePath,
            DisplayName = game.Name,
            KeptExecutablePath = keptPath,
            State = state,
            InstallPath = game.InstallPath,
            Publisher = game.Publisher,
            Developer = game.Developer,
            InstalledPublisher = game.InstalledPublisher,
            ReleaseYear = game.ReleaseYear,
            Platform = game.Platform,
            PlatformGameId = game.PlatformGameId,
            IgdbGameId = game.IgdbGameId,
            CoverImageUrl = game.CoverImageUrl,
            CoverImagePath = game.CoverImagePath,
            IsManuallyAdded = game.IsManuallyAdded,
            IsPinned = game.IsPinned,
            DiscoverySource = game.DiscoverySource
        };
        _database.UpsertSeenGame(record);
        var existing = Data.SeenGames.FirstOrDefault(r =>
            SamePath(r.ExecutablePath, record.ExecutablePath));
        if (existing is null)
            Data.SeenGames.Add(record);
        else
        {
            existing.CanonicalTitle = record.CanonicalTitle;
            existing.DisplayName = record.DisplayName ?? existing.DisplayName;
            existing.KeptExecutablePath = record.KeptExecutablePath;
            existing.State = record.State;
            existing.Publisher ??= record.Publisher;
            existing.Developer ??= record.Developer;
            existing.ReleaseYear ??= record.ReleaseYear;
            existing.Platform ??= record.Platform;
            existing.PlatformGameId ??= record.PlatformGameId;
            existing.IgdbGameId ??= record.IgdbGameId;
            existing.CoverImageUrl ??= record.CoverImageUrl;
            existing.CoverImagePath ??= record.CoverImagePath;
            existing.IsManuallyAdded |= record.IsManuallyAdded;
            existing.IsPinned |= record.IsPinned;
            existing.DiscoverySource ??= record.DiscoverySource;
            existing.InstallPath ??= record.InstallPath;
            existing.InstalledPublisher ??= record.InstalledPublisher;
        }
    }

    /// <summary>
    /// Restaure les plaquettes confirmées disparues alors que le
    /// registre caché les note encore « present » (fusion fautive
    /// v1.1, retour réel 25/12 22 h 08). Exactement une plaquette
    /// par jeu : si un doublon du titre est déjà en bibliothèque, ou
    /// si un retrait explicite existe (removed, ou décision
    /// ignoré/refusé sur l'accès gardé), rien n'est restauré.
    /// Lanceurs, fausse application et faux positifs établis ne
    /// reviennent pas non plus. Retourne le nombre restauré.
    /// </summary>
    public int RestoreMissingSeenGames()
    {
        int restored = 0;
        var present = Data.SeenGames
            .Where(r => r.State == "present")
            .OrderByDescending(r =>
                DuplicateGameRules.LaunchPreferenceScore(r.ToGameEntry()))
            .ToList();
        foreach (var record in present)
        {
            var entry = record.ToGameEntry();
            if (string.IsNullOrWhiteSpace(entry.ExecutablePath) ||
                string.IsNullOrWhiteSpace(entry.Name))
                continue;
            if (Data.Games.Any(g =>
                    DuplicateGameRules.AreDuplicates(g, entry)))
                continue; // déjà une plaquette pour ce jeu
            if (HasRemovedTombstone(entry))
                continue; // retrait explicite de Liam : jamais ressuscité
            if (GetDecision(entry.ExecutablePath) is
                    GameDecisionKind.Ignored or GameDecisionKind.Rejected)
                continue; // nettoyage/choix durable sur cet accès
            if (PlatformLauncherRules.IsPlatformLauncher(entry) ||
                SelfApplicationRules.IsSelfApplication(entry) ||
                NonGameSignalRules.IsEstablishedNonGame(entry))
                continue;
            // Fusionner les autres accès connus du même jeu
            // (jaquette locale, épinglage, manuel, ids) dans la
            // plaquette restaurée, sans créer de deuxième copie.
            foreach (var other in Data.SeenGames.Where(r =>
                         !SamePath(r.ExecutablePath, entry.ExecutablePath) &&
                         r.State != "removed" &&
                         DuplicateGameRules.AreDuplicates(r.ToGameEntry(), entry)))
                DuplicateGameRules.MergeInto(entry, other.ToGameEntry());
            entry.Id = Guid.NewGuid().ToString();
            entry.IsInstalled = true;
            if (string.IsNullOrWhiteSpace(entry.ExecutableName))
                entry.ExecutableName =
                    GameLibraryDiscoveryRules.WinFileName(entry.ExecutablePath);
            Data.Games.Add(entry);
            _database.UpsertGame(entry);
            RecordDecision(entry.ExecutablePath,
                GameDecisionKind.Confirmed, entry.Name);
            RegisterSeenGame(entry, "present", entry.ExecutablePath);
            restored++;
        }
        if (restored > 0)
            Data.LastSaved = DateTime.Now;
        return restored;
    }

    /// <summary>Retrait explicite durable pour ce titre/jeu.</summary>
    public bool HasRemovedTombstone(GameEntry candidate) =>
        Data.SeenGames.Any(r => r.State == "removed" &&
            DuplicateGameRules.AreDuplicates(r.ToGameEntry(), candidate));

    /// <summary>
    /// Le jeu est de nouveau présent (ajout manuel explicite ou
    /// plaquette déjà là) : les anciens tombstones « removed » du
    /// même titre deviennent de simples copies écartées, pour ne
    /// pas empoisonner les scans suivants.
    /// </summary>
    private void ClearRemovedTombstones(GameEntry kept)
    {
        foreach (var record in Data.SeenGames.Where(r =>
                     r.State == "removed" &&
                     DuplicateGameRules.AreDuplicates(r.ToGameEntry(), kept)))
        {
            record.State = "duplicate";
            record.KeptExecutablePath = kept.ExecutablePath;
            _database.UpsertSeenGame(record);
        }
    }

    /// <summary>
    /// Candidat de scan pour un jeu disparu : le registre note une
    /// copie present/duplicate, mais aucune plaquette n'est en
    /// bibliothèque et aucun retrait explicite n'existe. Ce n'est
    /// pas un doublon à écarter, c'est le jeu manquant à restaurer
    /// (et à compter ajouté). Prépare le candidat en levant la
    /// décision « ignoré » posée par l'ancienne suppression de
    /// doublon ; un refus explicite reste toujours respecté.
    /// </summary>
    public bool PrepareMissingSeenGameCandidate(GameEntry candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate.ExecutablePath))
            return false;
        if (GetDecision(candidate.ExecutablePath) == GameDecisionKind.Rejected)
            return false;
        if (Data.Games.Any(g =>
                DuplicateGameRules.AreDuplicates(g, candidate)))
            return false; // déjà une plaquette : vrai doublon
        if (HasRemovedTombstone(candidate))
            return false; // retrait explicite : jamais restauré tout seul
        var staleSeen = Data.SeenGames.Where(r =>
            r.State is "present" or "duplicate" &&
            DuplicateGameRules.AreDuplicates(r.ToGameEntry(), candidate)).ToList();
        if (staleSeen.Count == 0)
            return false;
        // Décision « ignoré » sur cet accès exact : levée seulement
        // si le registre prouve qu'elle vient d'une suppression de
        // doublon (state=duplicate). Un ignorer explicite sur
        // l'accès gardé (present) ou sur un accès inconnu reste
        // durable et ne restaure rien.
        if (GetDecision(candidate.ExecutablePath) == GameDecisionKind.Ignored &&
            !staleSeen.Any(r => r.State == "duplicate" &&
                SamePath(r.ExecutablePath, candidate.ExecutablePath)))
            return false;
        if (PlatformLauncherRules.IsPlatformLauncher(candidate) ||
            SelfApplicationRules.IsSelfApplication(candidate) ||
            NonGameSignalRules.IsEstablishedNonGame(candidate))
            return false;
        if (GetDecision(candidate.ExecutablePath) == GameDecisionKind.Ignored)
            RemoveApplicationDecision(candidate.ExecutablePath);
        return true;
    }

    /// <summary>
    /// Vrai si ce candidat est une deuxième copie d'un jeu déjà vu :
    /// en bibliothèque ou dans le registre caché (copie écartée ou
    /// jeu retiré par l'utilisateur). Homonymes/éditions distinctes
    /// ne sont pas des doublons (DuplicateGameRules).
    /// </summary>
    public bool IsDuplicateOfKnown(GameEntry candidate, out GameEntry? known)
    {
        known = Data.Games.FirstOrDefault(existing =>
            DuplicateGameRules.AreDuplicates(existing, candidate));
        if (known is not null)
            return true;
        foreach (var seen in Data.SeenGames)
        {
            var seenEntry = seen.ToGameEntry();
            if (!DuplicateGameRules.AreDuplicates(seenEntry, candidate))
                continue;
            // Retrait explicite : bloque toujours.
            if (seen.State == "removed")
            {
                known = seenEntry;
                return true;
            }
            // Copie écartée/present : bloque seulement si la
            // plaquette gardée est réellement en bibliothèque.
            // Registre orphelin (gardée disparue par le bug v1.1) :
            // le candidat est le jeu manquant à restaurer, pas un
            // doublon à supprimer une deuxième fois.
            bool keptInLibrary =
                (!string.IsNullOrWhiteSpace(seen.KeptExecutablePath) &&
                 Data.Games.Any(g => SamePath(
                     g.ExecutablePath, seen.KeptExecutablePath))) ||
                Data.Games.Any(g => SamePath(
                    g.ExecutablePath, seen.ExecutablePath));
            if (keptInLibrary)
            {
                known = seenEntry;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Écarte durablement une deuxième copie : chemin ignoré pour ne
    /// jamais revenir, accès noté « duplicate » (ou « removed » si le
    /// jeu gardé avait été retiré par l'utilisateur) dans le
    /// registre caché. Retourne true si c'était bien un doublon.
    /// </summary>
    public bool SuppressDuplicateCandidate(GameEntry candidate)
    {
        if (!IsDuplicateOfKnown(candidate, out var known) || known is null)
            return false;
        // Fusionner jaquette/épinglage/manuel dans la plaquette gardée.
        var kept = Data.Games.FirstOrDefault(g =>
            DuplicateGameRules.AreDuplicates(g, candidate));
        if (kept is not null)
        {
            DuplicateGameRules.MergeInto(kept, candidate);
            _database.UpsertGame(kept);
            RegisterSeenGame(kept, "present", kept.ExecutablePath);
        }
        if (kept is null && !HasRemovedTombstone(candidate))
            return false; // registre orphelin : jeu manquant, pas un doublon
        if (!string.IsNullOrWhiteSpace(candidate.ExecutablePath) &&
            (kept is null || !SamePath(candidate.ExecutablePath, kept.ExecutablePath)))
        {
            IgnoreApplication(candidate.ExecutablePath, candidate.Name);
            bool removed = kept is null;
            RegisterSeenGame(candidate, removed ? "removed" : "duplicate",
                kept?.ExecutablePath ?? known.ExecutablePath);
        }
        Data.LastSaved = DateTime.Now;
        return true;
    }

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

        // Même chemin déjà en bibliothèque : fusionner les
        // métadonnées/jaquette/manuel/épinglé, jamais un doublon.
        var samePath = Data.Games.FirstOrDefault(existing =>
            existing.Id == game.Id ||
            SamePath(existing.ExecutablePath, game.ExecutablePath));
        if (samePath is not null)
        {
            DuplicateGameRules.MergeInto(samePath, game);
            _database.UpsertGame(samePath);
            RegisterSeenGame(samePath, "present", samePath.ExecutablePath);
            if (!string.IsNullOrWhiteSpace(samePath.ExecutablePath))
                RecordDecision(samePath.ExecutablePath,
                    GameDecisionKind.Confirmed, samePath.Name);
            Data.LastSaved = DateTime.Now;
            return false;
        }

        // Deuxième copie du même jeu (v1.1, toutes sources) : un
        // seul jeu reste, l'accès le plus fiable est gardé,
        // jaquette/épinglage/manuel fusionnés, copie écartée ignorée
        // et notée dans le registre caché pour ne jamais revenir.
        var duplicate = Data.Games.FirstOrDefault(existing =>
            DuplicateGameRules.AreDuplicates(existing, game));
        if (duplicate is not null)
        {
            var kept = DuplicateGameRules.Preferred(duplicate, game);
            var dropped = ReferenceEquals(kept, duplicate) ? game : duplicate;
            DuplicateGameRules.MergeInto(kept, dropped);
            if (ReferenceEquals(kept, game))
            {
                game.Id = duplicate.Id;
                int index = Data.Games.IndexOf(duplicate);
                Data.Games[index] = game;
                _database.UpsertGame(game);
            }
            else
            {
                _database.UpsertGame(duplicate);
            }
            RegisterSeenGame(kept, "present", kept.ExecutablePath);
            // Plaquette présente : un ancien tombstone du même titre
            // est périmé, il ne doit pas supprimer la gardée ensuite.
            ClearRemovedTombstones(kept);
            if (!string.IsNullOrWhiteSpace(dropped.ExecutablePath) &&
                !SamePath(dropped.ExecutablePath, kept.ExecutablePath))
            {
                IgnoreApplication(dropped.ExecutablePath, dropped.Name);
                RegisterSeenGame(dropped, "duplicate", kept.ExecutablePath);
            }
            if (!string.IsNullOrWhiteSpace(kept.ExecutablePath))
                RecordDecision(kept.ExecutablePath, GameDecisionKind.Confirmed, kept.Name);
            Data.LastSaved = DateTime.Now;
            return false;
        }

        // Jeu retiré explicitement par l'utilisateur : une autre
        // copie du même titre ne le ré-ajoute pas toute seule. Un
        // ajout manuel explicite, lui, fait foi et réactive le jeu.
        if (!game.IsManuallyAdded && HasRemovedTombstone(game))
        {
            SuppressDuplicateCandidate(game);
            return false;
        }

        Data.Games.Add(game);
        _database.UpsertGame(game);
        RegisterSeenGame(game, "present", game.ExecutablePath);
        if (game.IsManuallyAdded)
            ClearRemovedTombstones(game);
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
        // Identités et métadonnées déjà connues jamais effacées.
        game.IgdbGameId ??= existing.IgdbGameId;
        game.PlatformGameId ??= existing.PlatformGameId;
        game.Platform ??= existing.Platform;
        game.Publisher ??= existing.Publisher;
        game.Developer ??= existing.Developer;
        game.ReleaseYear ??= existing.ReleaseYear;
        int index = Data.Games.IndexOf(existing);
        Data.Games[index] = game;
        _database.UpsertGame(game);
        RegisterSeenGame(game, "present", game.ExecutablePath);
        if (!string.IsNullOrWhiteSpace(game.ExecutablePath))
            RecordDecision(game.ExecutablePath, GameDecisionKind.Confirmed, game.Name);
        // La mise à jour peut révéler un doublon déjà présent
        // (même titre/identité par une autre source) : fusion.
        MergeDuplicateGames();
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
    /// Retire cette occurrence exacte de la bibliothèque. La ligne
    /// base n'est supprimée que si aucune autre plaquette ne porte
    /// le même Id (collision héritée entre copies) : la plaquette
    /// gardée d'une fusion ne peut pas être tuée par l'Id du doublon.
    /// </summary>
    private bool RemoveExactGame(GameEntry game)
    {
        int index = Data.Games.FindIndex(g => ReferenceEquals(g, game));
        if (index < 0)
            return false;
        Data.Games.RemoveAt(index);
        if (!Data.Games.Any(g => g.Id == game.Id))
            _database.DeleteGame(game.Id);
        Data.LastSaved = DateTime.Now;
        return true;
    }

    /// <summary>
    /// Retrait explicite par l'utilisateur (Paramètres) : la
    /// plaquette part, son chemin est ignoré durablement et le
    /// registre caché note le titre « removed » pour qu'une autre
    /// copie du même jeu ne le ré-ajoute pas toute seule. Un ajout
    /// manuel explicite reste possible et réactive le jeu.
    /// </summary>
    public bool RemoveGameAndSuppress(string gameId)
    {
        var game = Data.Games.FirstOrDefault(g => g.Id == gameId);
        if (game is null)
            return false;
        if (!RemoveGame(gameId))
            return false;
        if (!string.IsNullOrWhiteSpace(game.ExecutablePath))
        {
            IgnoreApplication(game.ExecutablePath, game.Name);
            RegisterSeenGame(game, "removed", null);
        }
        return true;
    }

    /// <summary>
    /// Nettoyage des doublons déjà en bibliothèque (v1.1, tous les
    /// jeux et toutes les sources ; avant : Minecraft seulement).
    /// Chaque grappe de doublons devient une seule plaquette :
    /// l'accès au lancement le plus fiable est gardé à la place de
    /// la première copie, les autres sont fusionnées
    /// (jaquette/épinglage/manuel/ids), retirées, ignorées et
    /// notées « duplicate » dans le registre caché des titres vus
    /// pour ne jamais revenir au scan. Homonymes et éditions
    /// distinctes ne sont pas fusionnés. Retourne le nombre retiré.
    /// </summary>
    public int MergeDuplicateGames()
    {
        int removed = 0;
        foreach (var group in DuplicateGameRules
                     .GroupDuplicates(Data.Games.ToList())
                     .Where(g => g.Count > 1))
        {
            var ordered = group
                .OrderByDescending(DuplicateGameRules.LaunchPreferenceScore)
                .ToList();
            var kept = ordered[0];
            int firstIndex = group.Min(g => Data.Games.IndexOf(g));
            foreach (var duplicate in ordered.Skip(1))
            {
                DuplicateGameRules.MergeInto(kept, duplicate);
                // Suppression de l'objet exact, jamais par Id seul :
                // une collision d'id héritée entre copies faisait
                // supprimer la plaquette gardée (ou laissait les
                // deux). La gardée survit toujours à la fusion.
                if (RemoveExactGame(duplicate))
                    removed++;
                if (!string.IsNullOrWhiteSpace(duplicate.ExecutablePath) &&
                    !SamePath(duplicate.ExecutablePath, kept.ExecutablePath))
                {
                    IgnoreApplication(duplicate.ExecutablePath, duplicate.Name);
                    RegisterSeenGame(duplicate, "duplicate", kept.ExecutablePath);
                }
            }
            // La plaquette gardée prend la place de la première copie
            // et est réécrite en base : exactement une plaquette par
            // grappe, jamais zéro, jamais deux.
            Data.Games.Remove(kept);
            Data.Games.Insert(Math.Min(firstIndex, Data.Games.Count), kept);
            _database.UpsertGame(kept);
            RegisterSeenGame(kept, "present", kept.ExecutablePath);
            ClearRemovedTombstones(kept);
            if (!string.IsNullOrWhiteSpace(kept.ExecutablePath))
                RecordDecision(kept.ExecutablePath, GameDecisionKind.Confirmed, kept.Name);
        }
        if (removed > 0)
            Data.LastSaved = DateTime.Now;
        return removed;
    }

    /// <summary>
    /// Épingle/désépingle un jeu (v1.0) et persiste immédiatement.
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
