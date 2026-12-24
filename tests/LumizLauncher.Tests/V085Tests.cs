using System.Net;
using System.Text;
using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using LumizLauncher.Modules.GamingHub.Services.Metadata;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v0.8.5, retour réel de Liam le 23/12 23 h 36 : popup d'erreur
/// « La syntaxe du nom de fichier… est incorrecte » sur
/// Covers\what-the-golf?.jpg.tmp. Cause : le nom cache jaquette
/// venait de NormalizeKey (minuscules seulement), le « ? » du titre
/// IGDB « what the golf? » passait dans le chemin, interdit sous
/// Windows, et l'IOException SteamGridDB remontait jusqu'à la popup
/// du scan. Correctifs : assainissement partagé des noms cache
/// (interdits, réservés, longueur, collisions par hash), échec
/// jaquette toujours silencieux (placeholder, retry au scan).
/// </summary>
public sealed class V085Tests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v085-tests-" + Guid.NewGuid().ToString("N"));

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

    private sealed class ImageHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(new byte[] { 1, 2, 3, 4 })
            });
    }

    /// <summary>SteamGridDB simulé : trouve le jeu, l'image échoue en IOException.</summary>
    private sealed class FailingSteamGridHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.ToString();
            if (url.Contains("cdn.example"))
                throw new IOException(
                    "La syntaxe du nom de fichier est incorrecte (simulé).");
            string payload = url.Contains("search/autocomplete")
                ? """{"success":true,"data":[{"id":42,"name":"what the golf?"}]}"""
                : """{"success":true,"data":[{"url":"https://cdn.example.test/golf.jpg"}]}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            });
        }
    }

    [Fact]
    public void What_the_golf_nom_cache_sur()
    {
        string name = SafeCacheFileName.ForTitle("what the golf?", ".jpg");
        Assert.DoesNotContain("?", name);
        Assert.StartsWith("what-the-golf-", name);
        Assert.EndsWith(".jpg", name);
        Assert.Equal(name, SafeCacheFileName.ForTitle("what the golf?", ".jpg"));
    }

    [Fact]
    public void Tous_caracteres_interdits_windows_assainis()
    {
        string name = SafeCacheFileName.ForTitle(
            "A<B>C:D\"E/F\\G|H?I*J\u0001K", ".png");
        foreach (char forbidden in "<>:\"/\\|?*")
            Assert.DoesNotContain(forbidden.ToString(), name);
        Assert.EndsWith(".png", name);
        // Points et espaces de fin interdits sous Windows.
        Assert.DoesNotContain("..", SafeCacheFileName.ForTitle("Jeu... ", ".jpg"));
        Assert.False(SafeCacheFileName.BaseForTitle("Jeu. ")
            .EndsWith('.'));
        // Titre sans aucun caractère utilisable : jamais vide.
        Assert.StartsWith("jaquette-",
            SafeCacheFileName.ForTitle("???", ".jpg"));
        Assert.StartsWith("jaquette",
            SafeCacheFileName.ForTitle(null, ".jpg"));
        // Extension non image ou piégée : repli .jpg.
        Assert.EndsWith(".jpg",
            SafeCacheFileName.ForTitle("Genshin Impact", ".exe?x"));
    }

    [Fact]
    public void Noms_reserves_windows_neutralises()
    {
        foreach (string reserved in new[]
                 { "CON", "PRN", "AUX", "NUL", "COM1", "COM9", "LPT1", "LPT9", "con.txt" })
        {
            string name = SafeCacheFileName.ForTitle(reserved, ".jpg");
            string baseName = name[..^4];
            Assert.NotEqual(reserved.ToLowerInvariant(), baseName);
            Assert.Contains("-", baseName);
        }
    }

    [Fact]
    public void Collisions_assainissement_distinctes_titre_propre_inchange()
    {
        string question = SafeCacheFileName.ForTitle("what the golf?", ".jpg");
        string bang = SafeCacheFileName.ForTitle("what the golf!", ".jpg");
        string plain = SafeCacheFileName.ForTitle("what the golf", ".jpg");
        Assert.NotEqual(question, bang);
        Assert.NotEqual(question, plain);
        Assert.NotEqual(bang, plain);
        // Titre propre : nom historique conservé, pas de re-téléchargement.
        Assert.Equal("genshin-impact.jpg",
            SafeCacheFileName.ForTitle("Genshin Impact", ".jpg"));
        // Titre très long : borné, hash de distinction.
        string longName = SafeCacheFileName.ForTitle(
            new string('a', 300) + "?", ".jpg");
        Assert.True(longName.Length <= 80 + 1 + 8 + 4);
    }

    [Fact]
    public async Task Jaquette_igdb_what_the_golf_telechargee_nom_sur()
    {
        string coversDir = Path.Combine(_root, "Covers");
        var covers = new CoverCacheService(coversDir,
            http: new HttpClient(new ImageHandler()));
        var game = new GameEntry
        {
            Name = "what the golf?",
            CoverImageUrl = "//images.igdb.com/t_thumb/golf.jpg"
        };
        string? path = await covers.EnsureCoverAsync(game);
        Assert.NotNull(path);
        Assert.True(File.Exists(path));
        Assert.DoesNotContain("?", Path.GetFileName(path));
        Assert.StartsWith("what-the-golf-", Path.GetFileName(path));
        // Aucun temporaire abandonné.
        Assert.Empty(Directory.GetFiles(coversDir, "*.tmp"));
    }

    [Fact]
    public async Task Echec_jaquette_silencieux_placeholder_sans_exception()
    {
        string coversDir = Path.Combine(_root, "Covers");
        var sgdb = new SteamGridDbApiService(
            new SteamGridDbOptions("fake-key"), coversDir,
            new HttpClient(new FailingSteamGridHandler()));
        // L'IOException simulée ne remonte plus : null, placeholder.
        Assert.Null(await sgdb.DownloadCoverAsync("what the golf?"));

        var covers = new CoverCacheService(coversDir, sgdb,
            new HttpClient(new FailingSteamGridHandler()));
        var game = new GameEntry { Name = "what the golf?" };
        Assert.Null(await covers.EnsureCoverAsync(game));
        Assert.False(game.HasCover);
    }

    [Fact]
    public async Task Entree_what_the_golf_existante_reparee_au_scan()
    {
        var db = NewDatabase();
        var library = new GameLibraryService(db);
        library.Load();
        // État laissé par la v0.8.4 chez Liam : chemin jaquette
        // invalide sous Windows, fichier jamais écrit.
        library.AddGame(new GameEntry
        {
            Name = "what the golf?",
            ExecutablePath = @"D:\SteamLibrary\steamapps\common\WhatTheGolf\golf.exe",
            CoverImagePath = Path.Combine(_root, "Covers", "what-the-golf?.jpg"),
            CoverImageUrl = "//images.igdb.com/t_thumb/golf.jpg",
            IsInstalled = true
        });
        var covers = new CoverCacheService(
            Path.Combine(_root, "Covers"),
            http: new HttpClient(new ImageHandler()));
        var recognition = new GameRecognitionService(
            new IgdbApiService(new IgdbOptions("fake-id", "fake-secret"),
                new HttpClient(new ImageHandler())),
            covers: covers);
        int repaired = await recognition.RepairMissingCoversAsync(library);
        Assert.Equal(1, repaired);
        var game = Assert.Single(library.Data.Games);
        Assert.NotNull(game.CoverImagePath);
        Assert.True(File.Exists(game.CoverImagePath));
        Assert.DoesNotContain("?", Path.GetFileName(game.CoverImagePath));
        // Persisté après redémarrage.
        var library2 = new GameLibraryService(NewDatabase());
        library2.Load();
        Assert.Equal(game.CoverImagePath,
            Assert.Single(library2.Data.Games).CoverImagePath);
    }

    [Fact]
    public void Temporaire_atomique_meme_dossier_nom_sur()
    {
        string path = Path.Combine(_root, "Covers",
            SafeCacheFileName.ForTitle("what the golf?", ".jpg"));
        string temp = SafeCacheFileName.TempPathFor(path);
        Assert.Equal(Path.GetDirectoryName(path), Path.GetDirectoryName(temp));
        Assert.EndsWith(".tmp", temp);
        Assert.DoesNotContain("?", Path.GetFileName(temp));
        Assert.NotEqual(temp, SafeCacheFileName.TempPathFor(path));
    }

    [Fact]
    public void Version_085()
    {
        string repoRoot = FindRepoRoot();
        foreach (string relative in new[]
                 {
                     "LumizLauncher/LumizLauncher.csproj",
                     "LumizLauncher.Uninstall/LumizLauncher.Uninstall.csproj"
                 })
        {
            string text = File.ReadAllText(Path.Combine(repoRoot, relative));
            Assert.Contains("<Version>0.8.5</Version>", text);
            Assert.Contains("<AssemblyVersion>0.8.5.0</AssemblyVersion>", text);
            Assert.Contains("<FileVersion>0.8.5.0</FileVersion>", text);
        }
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
                 { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null &&
                   !File.Exists(Path.Combine(dir.FullName,
                       "LumizLauncher", "LumizLauncher.csproj")))
                dir = dir.Parent;
            if (dir is not null) return dir.FullName;
        }
        throw new InvalidOperationException("Racine du dépôt introuvable.");
    }
}
