using System.Net;
using System.Text;
using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using LumizLauncher.Modules.GamingHub.Services.Metadata;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v0.8.3, retour réel de Liam le 23/12 21 h 50 : analyse 59
/// inspectées, 5 ajoutés, 53 ignorées, 1 doute — mais Photos
/// (application Windows) et Windhawk (outil barre des tâches, pris
/// pour le jeu Windhawk 2010) ajoutés comme jeux, miniatures
/// Photos/Genshin Impact noires, et des jeux manquants, exemple
/// réel Petit Planet absent. Correctifs : signaux convergents
/// exigés (nom identique seul insuffisant), découverte multi-sources
/// (Steam/Epic/GOG/HoYoPlay/dossiers/raccourcis), jaquette IGDB
/// d'abord puis SteamGridDB, placeholder propre, nettoyage unique
/// des faux positifs sans toucher aux jeux joués/confirmés.
/// </summary>
public sealed class V083Tests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v083-tests-" + Guid.NewGuid().ToString("N"));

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

    /// <summary>IGDB simulé avec plateformes, comme le vrai retour du 23/12.</summary>
    private sealed class FakeIgdbHandler : HttpMessageHandler
    {
        public int GameCalls;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.ToString();
            if (url.Contains("twitch"))
                return Json("""{"access_token":"fake-token","expires_in":3600}""");
            if (url.Contains("images.igdb.com") || url.Contains("cdn.example"))
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(new byte[] { 1, 2, 3, 4 })
                };
            GameCalls++;
            string body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            if (body.Contains("Photos"))
                return Json("""
                    [{"id":111,"name":"Photos","category":0,
                      "platforms":[{"name":"PC (Microsoft Windows)"}],
                      "cover":{"url":"//images.igdb.com/t_thumb/photos.jpg"}}]
                    """);
            if (body.Contains("Windhawk"))
                return Json("""
                    [{"id":222,"name":"Windhawk","category":0,
                      "involved_companies":[{"company":{"name":"Armor Games"},"publisher":true,"developer":false}],
                      "platforms":[{"name":"Web browser"}],
                      "cover":{"url":"//images.igdb.com/t_thumb/windhawk.jpg"}}]
                    """);
            if (body.Contains("Petit Planet"))
                return Json("""
                    [{"id":333,"name":"Petit Planet","category":0,
                      "involved_companies":[{"company":{"name":"COGNOSPHERE PTE. LTD."},"publisher":true,"developer":true}],
                      "platforms":[{"name":"PC (Microsoft Windows)"}],
                      "cover":{"url":"//images.igdb.com/t_thumb/petit.jpg"}}]
                    """);
            if (body.Contains("Genshin Impact"))
                return Json("""
                    [{"id":444,"name":"Genshin Impact","category":0,
                      "involved_companies":[{"company":{"name":"COGNOSPHERE PTE. LTD."},"publisher":true,"developer":true}],
                      "platforms":[{"name":"PC (Microsoft Windows)"}],
                      "cover":{"url":"//images.igdb.com/t_thumb/genshin.jpg"}}]
                    """);
            if (body.Contains("Aniimo"))
                return Json("""
                    [{"id":555,"name":"Aniimo","category":0,
                      "platforms":[{"name":"PC (Microsoft Windows)"}],
                      "cover":{"url":"//images.igdb.com/t_thumb/aniimo.jpg"}}]
                    """);
            if (body.Contains("Hades"))
                return Json("""
                    [{"id":666,"name":"Hades","category":0,
                      "involved_companies":[{"company":{"name":"Supergiant Games"},"publisher":true,"developer":true}],
                      "platforms":[{"name":"PC (Microsoft Windows)"}],
                      "cover":{"url":"//images.igdb.com/t_thumb/hades.jpg"}}]
                    """);
            return Json("[]");
        }

        private static HttpResponseMessage Json(string payload) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
    }

    private static GameRecognitionService Recognition(
        FakeIgdbHandler handler, CoverCacheService? covers = null) =>
        new(new IgdbApiService(
                new IgdbOptions("fake-client-id-0001", "fake-client-secret-0001"),
                new HttpClient(handler)),
            covers: covers);

    private static GameEntry App(
        string name, string exe, string? publisher = null, string? source = "Registre") => new()
    {
        Name = name,
        ExecutablePath = exe,
        InstallPath = Path.GetDirectoryName(exe) ?? string.Empty,
        InstalledPublisher = publisher,
        DiscoverySource = source
    };

    [Fact]
    public async Task Photos_et_windhawk_skip_sans_requete()
    {
        var handler = new FakeIgdbHandler();
        var apps = new[]
        {
            // Photos : application Windows, éditeur Microsoft.
            App("Photos",
                @"C:\Program Files\WindowsApps\Microsoft.Windows.Photos_1.0_x64__8wekyb3d8bbwe\Microsoft.Photos.exe",
                "Microsoft Corporation"),
            // Windhawk : outil barre des tâches, éditeur inconnu au registre.
            App("Windhawk", @"C:\Program Files\Windhawk\windhawk.exe")
        };
        var results = await Recognition(handler).RecognizeApplicationsAsync(apps);
        Assert.All(results, r =>
            Assert.Equal(GameRecognitionDecision.NotGame, r.Recognition.Decision));
        Assert.Equal(0, handler.GameCalls); // signaux établis, aucune requête
        Assert.True(NonGameSignalRules.IsEstablishedNonGame(apps[0]));
        Assert.True(NonGameSignalRules.IsEstablishedNonGame(apps[1]));
    }

    [Fact]
    public async Task Nom_identique_seul_sans_signal_doute_pas_ajout()
    {
        // Homonyme navigateur sans version PC, éditeur inconnu, registre
        // seul : jamais certain. Et nom générique sans signal : doute.
        var handler = new FakeIgdbHandler();
        var results = await Recognition(handler).RecognizeApplicationsAsync(new[]
        {
            App("Windhawk", @"C:\Outils\AutreChose\outil.exe")
        });
        Assert.Equal(GameRecognitionDecision.NotGame, results[0].Recognition.Decision);
        Assert.Contains("sans version PC", results[0].Recognition.Reason);
    }

    [Fact]
    public async Task Jeu_pc_nom_distinctif_editeur_inconnu_certain()
    {
        // Aniimo était correctement ajouté en v0.8.2 : le durcissement
        // ne doit pas le transformer en question.
        var handler = new FakeIgdbHandler();
        var results = await Recognition(handler).RecognizeApplicationsAsync(new[]
        {
            App("Aniimo", @"C:\Program Files\Aniimo\Aniimo.exe")
        });
        Assert.Equal(GameRecognitionDecision.Game, results[0].Recognition.Decision);
    }

    [Fact]
    public void Petit_planet_decouvert_dossier_hoyoplay()
    {
        // Source réelle plausible : dossier HoYoPlay\games\Petit Planet,
        // sans entrée registre exploitable (le bug du 23/12).
        var folders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            [@"D:\HoYoPlay\games\Petit Planet"] = new[]
            {
                @"D:\HoYoPlay\games\Petit Planet\PetitPlanet.exe",
                @"D:\HoYoPlay\games\Petit Planet\unins000.exe"
            },
            [@"D:\HoYoPlay\games\Genshin Impact game"] = new[]
            {
                @"D:\HoYoPlay\games\Genshin Impact game\GenshinImpact.exe"
            },
            [@"D:\HoYoPlay\games\launcher"] = new[]
            {
                @"D:\HoYoPlay\games\launcher\launcher.exe"
            }
        };
        var games = GameLibraryDiscoveryRules.BuildFolderGames(
            @"D:\HoYoPlay\games", "HoYoPlay", folders.Keys,
            folder => folders.TryGetValue(folder, out var list)
                ? list : Array.Empty<string>());

        Assert.Equal(2, games.Count);
        var petit = Assert.Single(games, g => g.Name == "Petit Planet");
        Assert.Equal(@"D:\HoYoPlay\games\Petit Planet\PetitPlanet.exe",
            petit.ExecutablePath);
        Assert.Equal("HoYoPlay", petit.DiscoverySource);
        // « Genshin Impact game » nettoyé en « Genshin Impact ».
        Assert.Contains(games, g => g.Name == "Genshin Impact");
    }

    [Fact]
    public async Task Petit_planet_hoyoplay_reconnu_certain()
    {
        var handler = new FakeIgdbHandler();
        var petit = App("Petit Planet",
            @"D:\HoYoPlay\games\Petit Planet\PetitPlanet.exe",
            publisher: null, source: "HoYoPlay");
        var results = await Recognition(handler).RecognizeApplicationsAsync(new[] { petit });
        Assert.Equal(GameRecognitionDecision.Game, results[0].Recognition.Decision);
        Assert.Equal("HoYoPlay", results[0].Recognition.MatchedGame!.Platform);
        Assert.Equal(@"D:\HoYoPlay\games\Petit Planet\PetitPlanet.exe",
            results[0].Recognition.MatchedGame!.ExecutablePath);
    }

    [Fact]
    public void Bibliotheque_steam_manifest_jeu_exe_reel()
    {
        string vdf = """
            "libraryfolders"
            {
                "0" { "path" "C:\\Program Files (x86)\\Steam" }
                "1" { "path" "D:\\SteamLibrary" }
            }
            """;
        var libraries = GameLibraryDiscoveryRules.ParseSteamLibraryFolders(vdf);
        Assert.Equal(new[] { @"C:\Program Files (x86)\Steam", @"D:\SteamLibrary" },
            libraries);

        string acf = """
            "AppState"
            {
                "appid" "1145360"
                "name" "Hades"
                "installdir" "Hades"
            }
            """;
        var game = GameLibraryDiscoveryRules.BuildSteamGame(
            @"D:\SteamLibrary", acf,
            folder => folder == @"D:\SteamLibrary\steamapps\common\Hades"
                ? new[]
                {
                    @"D:\SteamLibrary\steamapps\common\Hades\Hades.exe",
                    @"D:\SteamLibrary\steamapps\common\Hades\CrashHandler.exe"
                }
                : Array.Empty<string>());
        Assert.NotNull(game);
        Assert.Equal("Hades", game!.Name);
        Assert.Equal(@"D:\SteamLibrary\steamapps\common\Hades\Hades.exe",
            game.ExecutablePath);
        Assert.Equal("Steam", game.DiscoverySource);
        Assert.Equal("1145360", game.PlatformGameId);

        // Outil Steam : jamais un candidat.
        string proton = acf.Replace("Hades", "Proton 9.0");
        Assert.Null(GameLibraryDiscoveryRules.BuildSteamGame(
            @"D:\SteamLibrary", proton, _ => Array.Empty<string>()));
    }

    [Fact]
    public void Manifest_epic_petit_planet()
    {
        // Autre route officielle de Petit Planet : Epic Games Store.
        string item = """
            {
              "DisplayName": "Petit Planet",
              "InstallLocation": "D:\\Epic Games\\PetitPlanet",
              "LaunchExecutable": "PetitPlanet.exe",
              "AppName": "PetitPlanet"
            }
            """;
        var game = GameLibraryDiscoveryRules.BuildEpicGame(
            item,
            path => path == @"D:\Epic Games\PetitPlanet\PetitPlanet.exe",
            _ => Array.Empty<string>());
        Assert.NotNull(game);
        Assert.Equal("Petit Planet", game!.Name);
        Assert.Equal("Epic Games", game.DiscoverySource);
        Assert.Equal(@"D:\Epic Games\PetitPlanet\PetitPlanet.exe",
            game.ExecutablePath);
    }

    [Fact]
    public void Raccourcis_et_fusion_sources()
    {
        var shortcuts = new[]
        {
            new ShortcutEntry("Petit Planet", @"D:\Jeux\PetitPlanet\PetitPlanet.exe"),
            new ShortcutEntry("Désinstaller Petit Planet", @"D:\Jeux\PetitPlanet\unins000.exe"),
            new ShortcutEntry("Aide", @"C:\Windows\hh.exe")
        };
        var games = GameLibraryDiscoveryRules.BuildShortcutGames(
            shortcuts, _ => true);
        var petit = Assert.Single(games);
        Assert.Equal("Raccourci", petit.DiscoverySource);

        // Même exe vu registre + Steam : la source boutique gagne,
        // l'éditeur registre complète.
        var merged = GameLibraryDiscoveryRules.MergeSources(new[]
        {
            App("Hades", @"D:\SteamLibrary\steamapps\common\Hades\Hades.exe",
                "Supergiant Games", "Registre"),
            App("Hades", @"D:\SteamLibrary\steamapps\common\Hades\Hades.exe",
                null, "Steam")
        });
        var hades = Assert.Single(merged);
        Assert.Equal("Steam", hades.DiscoverySource);
        Assert.Equal("Supergiant Games", hades.InstalledPublisher);
    }

    [Fact]
    public async Task Genshin_jaquette_igdb_telechargee_pas_carte_noire()
    {
        var handler = new FakeIgdbHandler();
        string coversDir = Path.Combine(_root, "Covers");
        var covers = new CoverCacheService(coversDir, http: new HttpClient(handler));
        var genshin = App("Genshin Impact",
            @"D:\HoYoPlay\games\Genshin Impact game\GenshinImpact.exe",
            "COGNOSPHERE PTE. LTD.", "HoYoPlay");

        var results = await Recognition(handler, covers)
            .RecognizeApplicationsAsync(new[] { genshin });
        var matched = results[0].Recognition.MatchedGame!;
        Assert.Equal(GameRecognitionDecision.Game, results[0].Recognition.Decision);
        // URL IGDB en t_cover_big, jamais t_thumb.
        Assert.Contains("t_cover_big", matched.CoverImageUrl);
        // Jaquette locale téléchargée et affichée.
        Assert.NotNull(matched.CoverImagePath);
        Assert.True(File.Exists(matched.CoverImagePath));
        Assert.Equal(matched.CoverImagePath, matched.DisplayCoverSource);
        Assert.True(matched.HasCover);
    }

    [Fact]
    public async Task Jaquette_repli_steamgriddb_et_placeholder()
    {
        // IGDB sans couverture : repli SteamGridDB.
        var handler = new FakeIgdbHandler();
        var sgdbHandler = new FakeSteamGridHandler();
        var sgdb = new SteamGridDbApiService(
            new SteamGridDbOptions("fake-steamgrid-key-0001"), Path.Combine(_root, "Covers"),
            new HttpClient(sgdbHandler));
        var covers = new CoverCacheService(
            Path.Combine(_root, "Covers"), sgdb, new HttpClient(handler));
        var game = new GameEntry { Name = "Genshin Impact", CoverImageUrl = null };
        string? path = await covers.EnsureCoverAsync(game);
        Assert.NotNull(path);
        Assert.True(File.Exists(path));

        // Aucune jaquette nulle part : placeholder propre, pas de noir.
        var bare = new GameEntry { Name = "Petit Planet" };
        Assert.False(bare.HasCover);
        Assert.Equal("P", bare.CoverInitial);
        // URL IGDB seule : affichée en repli, jamais carte noire.
        var urlOnly = new GameEntry
        {
            Name = "Genshin Impact",
            CoverImageUrl = "https://images.igdb.com/t_cover_big/genshin.jpg"
        };
        Assert.Equal(urlOnly.CoverImageUrl, urlOnly.DisplayCoverSource);
    }

    private sealed class FakeSteamGridHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.ToString();
            string payload = url.Contains("search/autocomplete")
                ? """{"success":true,"data":[{"id":42,"name":"Genshin Impact"}]}"""
                : url.Contains("grids/game")
                    ? """{"success":true,"data":[{"url":"https://cdn.example.test/genshin.png"}]}"""
                    : "fake-image";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            });
        }
    }

    [Fact]
    public async Task Reparation_jaquettes_bibliotheque_existante()
    {
        var db = NewDatabase();
        var library = new GameLibraryService(db);
        library.Load();
        library.AddGame(new GameEntry
        {
            Name = "Genshin Impact",
            ExecutablePath = @"D:\HoYoPlay\games\Genshin Impact game\GenshinImpact.exe",
            CoverImageUrl = "//images.igdb.com/t_thumb/genshin.jpg",
            IsInstalled = true
        });
        var handler = new FakeIgdbHandler();
        var covers = new CoverCacheService(
            Path.Combine(_root, "Covers"), http: new HttpClient(handler));
        int repaired = await Recognition(handler, covers)
            .RepairMissingCoversAsync(library);
        Assert.Equal(1, repaired);
        var game = Assert.Single(library.Data.Games);
        Assert.NotNull(game.CoverImagePath);
        Assert.True(File.Exists(game.CoverImagePath));
        // Persisté après redémarrage.
        var library2 = new GameLibraryService(NewDatabase());
        library2.Load();
        Assert.Equal(game.CoverImagePath,
            Assert.Single(library2.Data.Games).CoverImagePath);
    }

    [Fact]
    public void Nettoyage_faux_positifs_jeux_confirmes_intacts()
    {
        var db = NewDatabase();
        var library = new GameLibraryService(db);
        library.Load();
        // État laissé par la v0.8.2 chez Liam.
        library.AddGame(App("Photos",
            @"C:\Program Files\WindowsApps\Microsoft.Windows.Photos_1.0\Microsoft.Photos.exe",
            "Microsoft Corporation"));
        library.AddGame(App("Windhawk", @"C:\Program Files\Windhawk\windhawk.exe"));
        library.AddGame(App("Stumble Guys", @"C:\Jeux\StumbleGuys\StumbleGuys.exe"));
        library.AddGame(App("Genshin Impact",
            @"D:\HoYoPlay\games\Genshin Impact game\GenshinImpact.exe",
            "COGNOSPHERE PTE. LTD.", "HoYoPlay"));
        // Un jeu joué par Liam, même au nom suspect : intouchable.
        var played = App("Windhawk", @"C:\Jeux\Windhawk\windhawk.exe", "Armor Games");
        played.LastPlayed = DateTime.Now;
        played.PlayTime = TimeSpan.FromHours(2);
        library.AddGame(played);

        int removed = GameScanService.RemoveEstablishedFalsePositives(library);
        // v1.1 : la copie Windhawk non jouée a déjà fusionné dans le
        // Windhawk joué (même titre), il ne reste que Photos à retirer.
        Assert.Equal(1, removed);
        Assert.Equal(
            new[] { "Windhawk", "Stumble Guys", "Genshin Impact" },
            library.Data.Games.Select(g => g.Name));
        Assert.True(library.IsIgnored(
            @"C:\Program Files\WindowsApps\Microsoft.Windows.Photos_1.0\Microsoft.Photos.exe"));
        Assert.True(library.IsIgnored(@"C:\Program Files\Windhawk\windhawk.exe"));
        // Le Windhawk joué reste confirmé, jamais ignoré.
        Assert.True(library.IsConfirmed(@"C:\Jeux\Windhawk\windhawk.exe"));

        // Idempotent : plus rien à retirer ensuite.
        Assert.Equal(0, GameScanService.RemoveEstablishedFalsePositives(library));
    }

    [Fact]
    public void Compteurs_par_source()
    {
        var counters = new GameScanCounters(
            Inspected: 65, Added: 5, Skipped: 53, Uncertain: 1, Unavailable: 0,
            FalsePositivesRemoved: 2,
            InspectedBySource: GameScanService.CountBySource(new[]
            {
                App("A", @"C:\A\a.exe", source: "Registre"),
                App("B", @"C:\B\b.exe", source: "Registre"),
                App("Petit Planet", @"D:\HoYoPlay\games\Petit Planet\PetitPlanet.exe",
                    source: "HoYoPlay"),
                App("Hades", @"D:\SteamLibrary\steamapps\common\Hades\Hades.exe",
                    source: "Steam")
            }));
        Assert.Contains("Registre 2", counters.SourcesSummary);
        Assert.Contains("HoYoPlay 1", counters.SourcesSummary);
        Assert.Contains("Steam 1", counters.SourcesSummary);
        Assert.Equal(2, counters.FalsePositivesRemoved);
    }

    [Fact]
    public void Version_083_partout()
    {
        string root = FindRepoRoot();
        // Core uniquement : désinstallateur léger = autre chantier,
        // aligné en 0.9.0 à l'intégration finale.
        foreach (string csproj in new[]
        {
            "LumizLauncher/LumizLauncher.csproj"
        })
        {
            string text = File.ReadAllText(Path.Combine(root, csproj));
            Assert.Contains("<Version>1.1.0</Version>", text);
            Assert.Contains("<AssemblyVersion>1.1.0.0</AssemblyVersion>", text);
            Assert.Contains("<FileVersion>1.1.0.0</FileVersion>", text);
        }
        // Découverte multi-sources en lecture seule.
        string discovery = File.ReadAllText(Path.Combine(root,
            "LumizLauncher/Modules/GamingHub/Services/ApplicationDiscoveryService.cs"));
        Assert.Contains("libraryfolders.vdf", discovery);
        Assert.Contains("appmanifest_", discovery);
        Assert.Contains("EpicGamesLauncher", discovery);
        Assert.Contains("HoYoPlay", discovery);
        Assert.DoesNotContain("SetValue", discovery);
        Assert.DoesNotContain("CreateSubKey", discovery);
        // Jaquette : URL IGDB affichée en repli + placeholder, jamais noir.
        string xaml = File.ReadAllText(Path.Combine(root,
            "LumizLauncher/Modules/GamingHub/Views/GamingHubView.xaml"));
        Assert.Contains("DisplayCoverSource", xaml);
        Assert.Contains("CoverInitial", xaml);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null &&
                   !File.Exists(Path.Combine(dir.FullName, "LumizLauncher", "LumizLauncher.csproj")))
                dir = dir.Parent;
            if (dir is not null) return dir.FullName;
        }
        throw new InvalidOperationException("Racine du dépôt introuvable.");
    }
}
