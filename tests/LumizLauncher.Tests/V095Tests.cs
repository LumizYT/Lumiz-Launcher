using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// Régression v0.9.5 — « Réindexer complètement » supprime la base des
/// jeux indexés et les covers, puis réindexe depuis zéro. Préservés :
/// jeux manuels, réponses non/ignorer, réglages. Aucune donnée hors
/// index/covers n'est touchée.
/// </summary>
public sealed class V095Tests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v095-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static GameEntry App(string name, string path, bool manual = false) => new()
    {
        Name = name,
        ExecutablePath = path,
        InstallPath = Path.GetDirectoryName(path) ?? string.Empty,
        ExecutableName = Path.GetFileName(path),
        IsInstalled = true,
        IsManuallyAdded = manual,
        CoverImagePath = @"C:\Covers\" + name + ".jpg",
        CoverImageUrl = "https://example.invalid/" + name + ".jpg",
        PlayTime = TimeSpan.FromHours(3)
    };

    [Fact]
    public void Reindexation_complete_supprime_base_indexee_et_covers_puis_reindexe()
    {
        Directory.CreateDirectory(_root);
        var db = new LumizDatabase(_root);
        db.Initialize();
        var library = new GameLibraryService(db);
        library.Load();
        library.AddGame(App("Indexe", @"C:\Jeux\indexe.exe"));
        library.AddGame(App("Manuel", @"C:\Jeux\manuel.exe", manual: true));
        library.DeferApplication(@"C:\Jeux\reporte.exe", "Reporté");
        library.RejectApplication(@"C:\Jeux\non.exe", "Non");
        library.IgnoreApplication(@"C:\Jeux\ignore.exe", "Ignoré");
        db.SetSetting("interval", "30");
        db.SetMetadataCache("igdb", "search:indexe", "{}", TimeSpan.FromDays(1));

        string covers = Path.Combine(_root, "GamingHub", "Covers");
        Directory.CreateDirectory(covers);
        File.WriteAllText(Path.Combine(covers, "indexe.jpg"), "x");
        File.WriteAllText(Path.Combine(covers, "manuel.jpg"), "x");

        var result = library.ClearIndexedGamesAndCovers(covers);

        Assert.Equal(1, result.IndexedGamesRemoved);
        Assert.Equal(1, result.ManualGamesKept);
        Assert.Equal(2, result.CoverFilesRemoved);
        Assert.Equal(0, result.CoverFilesLocked);
        Assert.Empty(Directory.EnumerateFiles(covers));

        // Base relue après redémarrage simulé : seul le manuel reste,
        // jaquette locale effacée, URL gardée pour retélécharger.
        var reloaded = new GameLibraryService(new LumizDatabase(_root));
        reloaded.Load();
        var manual = Assert.Single(reloaded.Data.Games);
        Assert.Equal("Manuel", manual.Name);
        Assert.True(manual.IsManuallyAdded);
        Assert.Null(manual.CoverImagePath);
        Assert.NotNull(manual.CoverImageUrl);

        // Réponses : non/ignorer préservées, confirmed indexé et
        // deferred effacés (ré-analyse depuis zéro).
        Assert.True(reloaded.IsRejected(@"C:\Jeux\non.exe"));
        Assert.True(reloaded.IsIgnored(@"C:\Jeux\ignore.exe"));
        Assert.Null(reloaded.GetDecision(@"C:\Jeux\indexe.exe"));
        Assert.Null(reloaded.GetDecision(@"C:\Jeux\reporte.exe"));
        Assert.True(reloaded.IsConfirmed(@"C:\Jeux\manuel.exe"));

        // Réglages et cache : réglages intacts, cache métadonnées vidé.
        Assert.Equal("30", db.GetSetting("interval"));
        Assert.Null(db.GetMetadataCache("igdb", "search:indexe"));

        // Réindexation depuis zéro : l'ancien jeu indexé redevient
        // candidat, non/ignorer toujours exclus, puis ré-ajouté.
        var apps = new[]
        {
            App("Indexe", @"C:\Jeux\indexe.exe"),
            App("Non", @"C:\Jeux\non.exe"),
            App("Ignoré", @"C:\Jeux\ignore.exe")
        };
        var candidates = GameScanPlanner.SelectCandidates(
            apps, reloaded, fullReindex: true);
        Assert.Equal(new[] { @"C:\Jeux\indexe.exe" },
            candidates.Select(a => a.ExecutablePath));
        Assert.True(reloaded.AddGame(candidates[0]));
        Assert.Equal(2, reloaded.Data.Games.Count);
    }

    [Fact]
    public void Purge_refuse_un_dossier_qui_n_est_pas_covers()
    {
        Directory.CreateDirectory(_root);
        var db = new LumizDatabase(_root);
        db.Initialize();
        var library = new GameLibraryService(db);
        library.Load();
        Assert.Throws<ArgumentException>(() =>
            library.ClearIndexedGamesAndCovers(_root));
    }
}
