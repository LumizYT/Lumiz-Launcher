using System.Net;
using System.Text;
using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using LumizLauncher.Modules.GamingHub.Services.Metadata;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v0.8.4, retour réel de Liam le 23/12 22 h 47 : « Sa marche dans
/// l'ensemble » mais jeux manquants dont Minecraft et Roblox, jeux
/// hors vrais stores absents. Demande : bouton « Ajouter un jeu »
/// caché dans les Paramètres ET vraie bonne détection, pas un
/// hardcode Minecraft/Roblox. Causes : suffixes Launcher/Player
/// sous le seuil IGDB, Bedrock Store dans WindowsApps sans entrée
/// Uninstall, Roblox dans %LocalAppData%\Roblox\Versions.
/// </summary>
public sealed class V084Tests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v084-tests-" + Guid.NewGuid().ToString("N"));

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

    private sealed class FakeIgdbHandler : HttpMessageHandler
    {
        public int GameCalls;
        public string LastBody = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.ToString();
            if (url.Contains("twitch"))
                return Json("""{"access_token":"fake-token","expires_in":3600}""");
            if (url.Contains("images.igdb.com"))
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(new byte[] { 1, 2, 3, 4 })
                };
            GameCalls++;
            LastBody = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            if (LastBody.Contains("Minecraft"))
                return Json("""
                    [{"id":777,"name":"Minecraft","category":0,
                      "involved_companies":[{"company":{"name":"Mojang"},"publisher":true,"developer":true}],
                      "platforms":[{"name":"PC (Microsoft Windows)"}],
                      "cover":{"url":"//images.igdb.com/t_thumb/minecraft.jpg"}}]
                    """);
            if (LastBody.Contains("Roblox"))
                return Json("""
                    [{"id":888,"name":"Roblox","category":0,
                      "involved_companies":[{"company":{"name":"Roblox Corporation"},"publisher":true,"developer":true}],
                      "platforms":[{"name":"PC (Microsoft Windows)"}],
                      "cover":{"url":"//images.igdb.com/t_thumb/roblox.jpg"}}]
                    """);
            if (LastBody.Contains("Jeu Pirate"))
                return Json("""
                    [{"id":999,"name":"Jeu Pirate","category":0,
                      "platforms":[{"name":"PC (Microsoft Windows)"}],
                      "cover":{"url":"//images.igdb.com/t_thumb/pirate.jpg"}}]
                    """);
            return Json("[]");
        }

        private static HttpResponseMessage Json(string payload) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
    }

    private static GameRecognitionService Recognition(FakeIgdbHandler handler) =>
        new(new IgdbApiService(
            new IgdbOptions("fake-client-id-0001", "fake-client-secret-0001"), new HttpClient(handler)));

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
    public async Task Minecraft_launcher_et_roblox_player_reconnus()
    {
        // Cause racine : « Minecraft Launcher » / « Roblox Player »
        // cherchés tels quels dans IGDB, similarité sous le seuil de
        // doute avec « Minecraft » / « Roblox », skip silencieux.
        Assert.Equal("Minecraft",
            GameRecognitionService.CleanSearchName("Minecraft Launcher"));
        Assert.Equal("Roblox",
            GameRecognitionService.CleanSearchName("Roblox Player"));

        var handler = new FakeIgdbHandler();
        var results = await Recognition(handler).RecognizeApplicationsAsync(new[]
        {
            App("Minecraft Launcher",
                @"C:\Program Files (x86)\Minecraft Launcher\MinecraftLauncher.exe",
                "Mojang"),
            App("Roblox Player",
                @"C:\Users\Liam\AppData\Local\Roblox\Versions\version-abc\RobloxPlayerBeta.exe",
                "Roblox Corporation")
        });
        Assert.All(results, r =>
            Assert.Equal(GameRecognitionDecision.Game, r.Recognition.Decision));
        Assert.Equal("Minecraft", results[0].Recognition.MatchedGame!.Name);
        Assert.Equal("Roblox", results[1].Recognition.MatchedGame!.Name);
    }

    [Fact]
    public void Minecraft_bedrock_store_et_photos_ecarte()
    {
        var packages = new[]
        {
            new StorePackageEntry(
                "Minecraft",
                "Microsoft.MinecraftUWP_8wekyb3d8bbwe",
                @"C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_1.21_x64__8wekyb3d8bbwe",
                "Microsoft Studios"),
            new StorePackageEntry(
                "Roblox",
                "ROBLOXCORPORATION.ROBLOX_55nm5eh3cm0pr",
                @"C:\Program Files\WindowsApps\ROBLOXCORPORATION.ROBLOX_1.0_x64__55nm5eh3cm0pr",
                "Roblox Corporation"),
            // Application Microsoft intégrée : jamais un candidat jeu.
            new StorePackageEntry(
                "Photos",
                "Microsoft.Windows.Photos_8wekyb3d8bbwe",
                @"C:\Program Files\WindowsApps\Microsoft.Windows.Photos_1.0_x64__8wekyb3d8bbwe",
                "Microsoft Corporation"),
            // Framework : jamais un candidat.
            new StorePackageEntry(
                "Microsoft.NET.Native.Framework.2.2",
                "Microsoft.NET.Native.Framework.2.2_8wekyb3d8bbwe",
                @"C:\Program Files\WindowsApps\Microsoft.NET.Native.Framework.2.2_1.0_x64__8wekyb3d8bbwe",
                "Microsoft Corporation",
                IsFramework: true)
        };
        var games = ExtendedDiscoveryRules.BuildStoreGames(packages);
        Assert.Equal(new[] { "Minecraft", "Roblox" },
            games.Select(g => g.Name));
        var minecraft = games[0];
        Assert.Equal(
            @"shell:AppsFolder\Microsoft.MinecraftUWP_8wekyb3d8bbwe!App",
            minecraft.ExecutablePath);
        Assert.Equal("Microsoft Store", minecraft.DiscoverySource);
        Assert.True(GameLaunchRules.IsLaunchablePath(minecraft.ExecutablePath));
        Assert.Equal(
            "Microsoft.MinecraftUWP_8wekyb3d8bbwe",
            ExtendedDiscoveryRules.PackageFamilyNameFromFullName(
                "Microsoft.MinecraftUWP_1.21.0.0_x64__8wekyb3d8bbwe"));
    }

    [Fact]
    public async Task Minecraft_store_reconnu_certain_pas_bloque_windowsapps()
    {
        var handler = new FakeIgdbHandler();
        var bedrock = new GameEntry
        {
            Name = "Minecraft",
            ExecutablePath =
                @"shell:AppsFolder\Microsoft.MinecraftUWP_8wekyb3d8bbwe!App",
            InstallPath =
                @"C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_1.21_x64__8wekyb3d8bbwe",
            InstalledPublisher = "Microsoft Studios",
            DiscoverySource = "Microsoft Store"
        };
        Assert.False(NonGameSignalRules.IsEstablishedNonGame(bedrock));
        var results = await Recognition(handler)
            .RecognizeApplicationsAsync(new[] { bedrock });
        Assert.Equal(GameRecognitionDecision.Game, results[0].Recognition.Decision);
        Assert.Equal(bedrock.ExecutablePath,
            results[0].Recognition.MatchedGame!.ExecutablePath);
    }

    [Fact]
    public void Roblox_versions_decouvert_studio_ecarte()
    {
        var game = ExtendedDiscoveryRules.BuildVersionedInstallGame(
            @"C:\Users\Liam\AppData\Local\Roblox",
            new[]
            {
                @"C:\Users\Liam\AppData\Local\Roblox\Versions\version-aaa\RobloxPlayerBeta.exe",
                @"C:\Users\Liam\AppData\Local\Roblox\Versions\version-bbb\RobloxPlayerBeta.exe",
                @"C:\Users\Liam\AppData\Local\Roblox\Versions\version-bbb\RobloxStudioBeta.exe"
            });
        Assert.NotNull(game);
        Assert.Equal("Roblox", game!.Name);
        Assert.Contains("RobloxPlayerBeta.exe", game.ExecutablePath);
        Assert.DoesNotContain("Studio", game.ExecutablePath);

        // Studio seul : outil de création, jamais candidat automatique.
        Assert.Null(ExtendedDiscoveryRules.BuildVersionedInstallGame(
            @"C:\Users\Liam\AppData\Local\Roblox",
            new[]
            {
                @"C:\Users\Liam\AppData\Local\Roblox\Versions\version-bbb\RobloxStudioBeta.exe"
            }));
        Assert.True(NonGameSignalRules.IsEstablishedNonGame(
            App("Roblox Studio",
                @"C:\Users\Liam\AppData\Local\Roblox\Versions\version-bbb\RobloxStudioBeta.exe")));
    }

    [Fact]
    public async Task Jeu_portable_hors_store_detecte_et_reconnu()
    {
        // Jeu hors vrais stores : dossier Program Files, exe + data.
        var portable = ExtendedDiscoveryRules.BuildPortableFolderGame(
            @"C:\Program Files\Jeu Pirate",
            new[]
            {
                @"C:\Program Files\Jeu Pirate\JeuPirate.exe",
                @"C:\Program Files\Jeu Pirate\unins000.exe"
            },
            new[] { "data", "saves" });
        Assert.NotNull(portable);
        Assert.Equal("Dossier portable", portable!.DiscoverySource);

        var handler = new FakeIgdbHandler();
        var results = await Recognition(handler)
            .RecognizeApplicationsAsync(new[] { portable });
        Assert.Equal(GameRecognitionDecision.Game, results[0].Recognition.Decision);

        // Dossier outil sans structure de jeu ni exe au nom du dossier :
        // pas un candidat portable.
        Assert.Null(ExtendedDiscoveryRules.BuildPortableFolderGame(
            @"C:\Program Files\OutilQuelconque",
            new[] { @"C:\Program Files\OutilQuelconque\autre.exe" },
            new[] { "locales" }));
    }

    [Fact]
    public async Task Boutique_etablie_sans_igdb_ajoute_store_igdb_tranche()
    {
        var handler = new FakeIgdbHandler();
        var results = await Recognition(handler).RecognizeApplicationsAsync(new[]
        {
            // Jeu Steam absent du catalogue IGDB : la boutique suffit.
            App("Jeu Regional Inconnu",
                @"D:\SteamLibrary\steamapps\common\JeuRegional\JeuRegional.exe",
                source: "Steam"),
            // Application Store inconnue d'IGDB : skip, le Store
            // contient surtout des applications.
            App("Application Inconnue",
                @"shell:AppsFolder\Contoso.App_abc!App",
                source: "Microsoft Store"),
            // Outil registre inconnu d'IGDB : skip sans question.
            App("7-Zip", @"C:\Program Files\7-Zip\7zFM.exe")
        });
        Assert.Equal(GameRecognitionDecision.Game, results[0].Recognition.Decision);
        Assert.Equal("Jeu Regional Inconnu",
            results[0].Recognition.MatchedGame!.Name);
        Assert.Equal(GameRecognitionDecision.NotGame, results[1].Recognition.Decision);
        Assert.Equal(GameRecognitionDecision.NotGame, results[2].Recognition.Decision);
    }

    [Fact]
    public void Raccourci_protocole_roblox_et_steam()
    {
        var games = GameLibraryDiscoveryRules.BuildShortcutGames(
            new[]
            {
                new ShortcutEntry("Roblox", "roblox-player:"),
                new ShortcutEntry("Minecraft", "minecraft:"),
                new ShortcutEntry("Hades", "steam://rungameid/1145360"),
                new ShortcutEntry("Aide", @"C:\Windows\hh.exe")
            },
            _ => true);
        Assert.Equal(new[] { "Roblox", "Minecraft", "Hades" },
            games.Select(g => g.Name));
        Assert.All(games, g =>
            Assert.True(GameLaunchRules.IsLaunchablePath(g.ExecutablePath)));
    }

    [Fact]
    public void Ajout_manuel_doublon_et_jamais_retire()
    {
        var db = NewDatabase();
        var library = new GameLibraryService(db);
        library.Load();

        var candidate = ManualGameAddService.BuildCandidate(
            @"D:\JeuxHorsStore\MonJeu\MonJeu.exe", "Mon Jeu",
            fileExists: _ => true);
        Assert.NotNull(candidate);
        Assert.True(candidate!.IsManuallyAdded);
        Assert.Equal(ManualAddOutcome.Added,
            ManualGameAddService.AddConfirmed(library, candidate));

        // Doublon : détecté, entrée existante non écrasée.
        var duplicate = ManualGameAddService.BuildCandidate(
            @"D:\JeuxHorsStore\MonJeu\MonJeu.exe", "Autre Nom",
            fileExists: _ => true)!;
        Assert.Equal(ManualAddOutcome.AlreadyInLibrary,
            ManualGameAddService.AddConfirmed(library, duplicate));
        Assert.Equal("Mon Jeu", Assert.Single(library.Data.Games).Name);

        // Persisté après redémarrage, marqueur manuel compris.
        var library2 = new GameLibraryService(NewDatabase());
        library2.Load();
        var persisted = Assert.Single(library2.Data.Games);
        Assert.True(persisted.IsManuallyAdded);
        Assert.True(library2.IsConfirmed(persisted.ExecutablePath));

        // Jamais retiré par les nettoyages, même au nom suspect :
        // un Windhawk ajouté à la main par Liam reste.
        var manualWindhawk = ManualGameAddService.BuildCandidate(
            @"C:\Program Files\Windhawk\windhawk.exe", "Windhawk",
            fileExists: _ => true)!;
        Assert.Equal(ManualAddOutcome.Added,
            ManualGameAddService.AddConfirmed(library2, manualWindhawk));
        Assert.Equal(0, GameScanService.RemoveEstablishedFalsePositives(library2));
        Assert.Equal(0, GameScanService.RemoveLaunchersFromLibrary(library2));
        Assert.Equal(2, library2.Data.Games.Count);
    }

    [Fact]
    public void Ajout_manuel_dossier_raccourci_et_nom_suggere()
    {
        Assert.Equal("Minecraft",
            ManualGameAddService.SuggestName(
                @"C:\Program Files (x86)\Minecraft Launcher\MinecraftLauncher.exe"));
        Assert.Equal("Mon Jeu",
            ManualGameAddService.SuggestName(@"D:\Jeux\Mon Jeu"));

        // Dossier choisi : exe réel résolu dedans.
        var fromFolder = ManualGameAddService.BuildCandidate(
            @"D:\Jeux\MonJeu", null,
            fileExists: _ => false,
            listExecutables: _ => new[]
            {
                @"D:\Jeux\MonJeu\MonJeu.exe",
                @"D:\Jeux\MonJeu\unins000.exe"
            });
        Assert.NotNull(fromFolder);
        Assert.Equal(@"D:\Jeux\MonJeu\MonJeu.exe", fromFolder!.ExecutablePath);

        // Raccourci .lnk résolu vers l'exe réel.
        var fromShortcut = ManualGameAddService.BuildCandidate(
            @"C:\Users\Liam\Desktop\Mon Jeu.lnk", "Mon Jeu",
            fileExists: _ => true,
            resolveShortcut: _ => @"D:\Jeux\MonJeu\MonJeu.exe");
        Assert.NotNull(fromShortcut);
        Assert.Equal(@"D:\Jeux\MonJeu\MonJeu.exe",
            fromShortcut!.ExecutablePath);

        // Dossier sans exe réel : aucun candidat, message clair côté UI.
        Assert.Null(ManualGameAddService.BuildCandidate(
            @"D:\Vide", null,
            fileExists: _ => false,
            listExecutables: _ => Array.Empty<string>()));
    }

    [Fact]
    public async Task Ajout_manuel_enrichi_igdb_jaquette()
    {
        var handler = new FakeIgdbHandler();
        var candidate = ManualGameAddService.BuildCandidate(
            @"D:\Jeux\Minecraft\Minecraft.exe", "Minecraft",
            fileExists: _ => true)!;
        var enriched = await Recognition(handler)
            .EnrichManualCandidateAsync(candidate);
        Assert.Equal("Minecraft", enriched.Name);
        Assert.Equal(@"D:\Jeux\Minecraft\Minecraft.exe", enriched.ExecutablePath);
        Assert.True(enriched.IsManuallyAdded);
        Assert.Contains("t_cover_big", enriched.CoverImageUrl);
    }

    [Fact]
    public void Compteurs_nouvelles_sources()
    {
        var counters = new GameScanCounters(
            Inspected: 4, Added: 3, Skipped: 1, Uncertain: 0, Unavailable: 0,
            InspectedBySource: GameScanService.CountBySource(new[]
            {
                App("Minecraft", @"shell:AppsFolder\Microsoft.MinecraftUWP_8wekyb3d8bbwe!App",
                    source: "Microsoft Store"),
                App("Roblox",
                    @"C:\Users\Liam\AppData\Local\Roblox\Versions\version-bbb\RobloxPlayerBeta.exe",
                    source: "Dossier portable"),
                App("Valorant", @"C:\Riot Games\VALORANT\live\VALORANT.exe",
                    source: "Riot"),
                App("7-Zip", @"C:\Program Files\7-Zip\7zFM.exe")
            }));
        Assert.Contains("Microsoft Store 1", counters.SourcesSummary);
        Assert.Contains("Dossier portable 1", counters.SourcesSummary);
        Assert.Contains("Riot 1", counters.SourcesSummary);
        Assert.Contains("Registre 1", counters.SourcesSummary);
    }

    [Fact]
    public void Version_084_partout_et_bouton_parametres()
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
            Assert.Contains("<Version>10.0.0</Version>", text);
            Assert.Contains("<AssemblyVersion>10.0.0.0</AssemblyVersion>", text);
            Assert.Contains("<FileVersion>10.0.0.0</FileVersion>", text);
        }
        // Bouton manuel caché dans Paramètres > Bibliothèque.
        string settings = File.ReadAllText(Path.Combine(root,
            "LumizLauncher/UI/Settings/SettingsView.xaml.cs"));
        Assert.Contains("Ajouter un jeu…", settings);
        Assert.Contains("Bibliothèque et reconnaissance", settings);
        Assert.Contains("ManualGameAddService", settings);
        // Découverte élargie en lecture seule.
        string discovery = File.ReadAllText(Path.Combine(root,
            "LumizLauncher/Modules/GamingHub/Services/ApplicationDiscoveryService.cs"));
        Assert.Contains("AppModel", discovery);
        Assert.Contains("Riot Games", discovery);
        Assert.Contains("itch", discovery);
        Assert.DoesNotContain("SetValue", discovery);
        Assert.DoesNotContain("CreateSubKey", discovery);
        // Cache IGDB re-versionné.
        string igdb = File.ReadAllText(Path.Combine(root,
            "LumizLauncher/Modules/GamingHub/Services/Metadata/IgdbApiService.cs"));
        Assert.Contains("search:v084:", igdb);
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
