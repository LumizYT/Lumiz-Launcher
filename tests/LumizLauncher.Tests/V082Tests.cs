using System.Net;
using System.Text;
using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using LumizLauncher.Modules.GamingHub.Services.Metadata;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v0.8.2, premier test IGDB réel de Liam le 23/12 au soir : 65
/// « À vérifier » (7-Zip, Android Studio, 3uTools…), Steam ajouté
/// comme jeu, scan n'ayant pas inspecté toutes les applications.
/// Règle de Liam : inspecter chaque application installée, chercher
/// chaque nom dans IGDB, certain = ajout, rien = skip silencieux,
/// doute réel seulement = question, réponse jamais reposée.
/// </summary>
public sealed class V082Tests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v082-tests-" + Guid.NewGuid().ToString("N"));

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

    /// <summary>IGDB simulé : répond selon le nom cherché dans le corps.</summary>
    private sealed class FakeIgdbHandler : HttpMessageHandler
    {
        public int GameCalls;
        public List<string> Searched = new();
        public bool FailGames;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.ToString();
            if (url.Contains("twitch"))
                return Json("""{"access_token":"fake-token","expires_in":3600}""");
            GameCalls++;
            string body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            Searched.Add(body);
            if (FailGames)
                return new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("boom", Encoding.UTF8, "text/plain")
                };
            // Jeux connus du faux IGDB ; tout le reste = aucun résultat.
            if (body.Contains("Minecraft"))
                return Json("""
                    [{"id":1942,"name":"Minecraft",
                      "involved_companies":[{"company":{"name":"Mojang"},"publisher":true,"developer":false}],
                      "cover":{"url":"//images.igdb.com/t_thumb/x.jpg"}}]
                    """);
            if (body.Contains("Steam"))
                return Json("""
                    [{"id":999,"name":"Steam",
                      "involved_companies":[{"company":{"name":"Valve"},"publisher":true,"developer":false}]}]
                    """);
            if (body.Contains("Jeu Mystere"))
                return Json("""
                    [{"id":555,"name":"Jeu Mystere Deluxe",
                      "involved_companies":[{"company":{"name":"Autre Studio"},"publisher":true,"developer":false}]}]
                    """);
            return Json("[]");
        }

        private static HttpResponseMessage Json(string payload) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
    }

    private static GameRecognitionService Recognition(
        FakeIgdbHandler handler, IMetadataCache? cache = null) =>
        new(new IgdbApiService(
            new IgdbOptions("fake-client-id-0001", "fake-client-secret-0001"),
            new HttpClient(handler), cache));

    private static GameEntry App(string name, string exe, string? publisher = null) => new()
    {
        Name = name,
        ExecutablePath = exe,
        InstallPath = Path.GetDirectoryName(exe) ?? string.Empty,
        InstalledPublisher = publisher
    };

    [Fact]
    public async Task Steam_exclu_sans_requete_igdb()
    {
        var handler = new FakeIgdbHandler();
        var results = await Recognition(handler).RecognizeApplicationsAsync(new[]
        {
            App("Steam", @"C:\Program Files (x86)\Steam\steam.exe", "Valve"),
            App("Epic Games Launcher", @"C:\Program Files (x86)\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe")
        });
        Assert.All(results, r =>
            Assert.Equal(GameRecognitionDecision.NotGame, r.Recognition.Decision));
        Assert.Equal(0, handler.GameCalls); // aucune requête pour un lanceur
        Assert.True(PlatformLauncherRules.IsPlatformLauncher("Steam", @"C:\Steam\steam.exe"));
        Assert.False(PlatformLauncherRules.IsPlatformLauncher(
            "Minecraft", @"C:\Steam\steamapps\common\Minecraft\mc.exe"));
    }

    [Fact]
    public async Task Outils_sans_resultat_igdb_skip_sans_question()
    {
        var handler = new FakeIgdbHandler();
        var apps = new[]
        {
            App("7-Zip 26.06 (x64)", @"C:\Program Files\7-Zip\7zFM.exe", "Igor Pavlov"),
            App("Android Studio", @"C:\Program Files\Android\Android Studio\bin\studio64.exe", "Google"),
            App("3uTools", @"C:\Program Files\3uTools\3uTools.exe"),
            App("3uMediaPlayer", @"C:\Program Files\3uTools\extratools\3uMediaPlayer\3uMediaPlayer.exe")
        };
        var results = await Recognition(handler).RecognizeApplicationsAsync(apps);
        Assert.All(results, r =>
            Assert.Equal(GameRecognitionDecision.NotGame, r.Recognition.Decision));
        // Le nom cherché est nettoyé de la version/architecture.
        Assert.Contains(handler.Searched, b => b.Contains("search \"7-Zip\""));
    }

    [Fact]
    public async Task Jeu_certain_ajoute_et_doute_reel_demande_une_fois()
    {
        var db = NewDatabase();
        var library = new GameLibraryService(db);
        library.Load();
        var handler = new FakeIgdbHandler();
        var apps = new[]
        {
            App("Minecraft", @"C:\Jeux\Minecraft\mc.exe", "Mojang"),
            App("Jeu Mystere", @"C:\Jeux\Mystere\mystere.exe", "Studio Liam")
        };
        var results = await Recognition(handler).RecognizeApplicationsAsync(apps);
        Assert.Equal(GameRecognitionDecision.Game, results[0].Recognition.Decision);
        Assert.Equal(GameRecognitionDecision.NeedsReview, results[1].Recognition.Decision);

        int reviews = 0;
        var counters = GameScanService.ApplyResults(
            library, results, inspected: 2,
            notifyReview: (_, _) => reviews++);
        Assert.Equal(1, counters.Added);
        Assert.Equal(1, counters.Uncertain);
        Assert.Equal(1, reviews);
        Assert.Single(library.Data.Games);
        Assert.Single(library.DeferredReviews);

        // Deuxième scan : le doute déjà signalé n'est jamais re-notifié,
        // le jeu certain n'est pas ré-ajouté.
        var again = GameScanService.ApplyResults(
            library, results, inspected: 2,
            notifyReview: (_, _) => reviews++);
        Assert.Equal(0, again.Added);
        Assert.Equal(1, reviews);
    }

    [Fact]
    public async Task Resultat_negatif_en_cache_non_reinterroge()
    {
        var db = NewDatabase();
        var handler = new FakeIgdbHandler();
        var recognition = Recognition(handler, new DatabaseMetadataCache(db));
        var apps = new[] { App("7-Zip 26.06 (x64)", @"C:\Program Files\7-Zip\7zFM.exe") };

        var first = await recognition.RecognizeApplicationsAsync(apps);
        Assert.Equal(GameRecognitionDecision.NotGame, first[0].Recognition.Decision);
        int calls = handler.GameCalls;
        Assert.True(calls > 0);

        // Même après redémarrage (nouveau service, même base) : cache négatif.
        var restarted = Recognition(handler, new DatabaseMetadataCache(NewDatabase()));
        var second = await restarted.RecognizeApplicationsAsync(apps);
        Assert.Equal(GameRecognitionDecision.NotGame, second[0].Recognition.Decision);
        Assert.Equal(calls, handler.GameCalls);
    }

    [Fact]
    public async Task Igdb_injoignable_aucune_decision_aucune_question()
    {
        var db = NewDatabase();
        var library = new GameLibraryService(db);
        library.Load();
        var handler = new FakeIgdbHandler { FailGames = true };
        var apps = new[] { App("Minecraft", @"C:\Jeux\Minecraft\mc.exe", "Mojang") };
        var results = await Recognition(handler).RecognizeApplicationsAsync(apps);
        Assert.Equal(GameRecognitionDecision.Unavailable, results[0].Recognition.Decision);

        int reviews = 0;
        var counters = GameScanService.ApplyResults(
            library, results, inspected: 1, notifyReview: (_, _) => reviews++);
        Assert.Equal(1, counters.Unavailable);
        Assert.Equal(0, reviews);
        Assert.Empty(library.Data.Decisions); // rien d'enregistré, on retentera
        Assert.Empty(library.DeferredReviews);
    }

    [Fact]
    public void Decouverte_inspecte_toutes_les_entrees_registre()
    {
        // Simulation des 4 vues registre (HKLM/HKCU × 64/32 bits) :
        // doublons entre vues, entrée sans DisplayIcon, icône .ico,
        // désinstallateur comme icône, composant système, mise à jour.
        var entries = new[]
        {
            new RegistryApplicationEntry("Minecraft", @"C:\Jeux\Minecraft\mc.exe,0",
                @"C:\Jeux\Minecraft", "Mojang", "1.0", null),
            // Même app vue en 32 bits : dédupliquée.
            new RegistryApplicationEntry("Minecraft", @"C:\Jeux\Minecraft\mc.exe",
                @"C:\Jeux\Minecraft", "Mojang", "1.0", null),
            // Sans DisplayIcon : exe retrouvé dans le dossier d'installation.
            new RegistryApplicationEntry("Stumble Guys", null,
                @"C:\Jeux\StumbleGuys", null, null, null),
            // DisplayIcon = .ico : exe retrouvé dans le dossier.
            new RegistryApplicationEntry("Aniimo", @"C:\Jeux\Aniimo\aniimo.ico",
                @"C:\Jeux\Aniimo", null, null, null),
            // DisplayIcon = désinstallateur : vrai exe du dossier préféré.
            new RegistryApplicationEntry("Meccha Chameleon", @"C:\Jeux\Meccha\unins000.exe",
                @"C:\Jeux\Meccha", null, null, @"C:\Jeux\Meccha\unins000.exe"),
            // Outil ordinaire : inspecté, IGDB tranchera (pas de liste).
            new RegistryApplicationEntry("7-Zip 26.06 (x64)", @"C:\Program Files\7-Zip\7zFM.exe",
                @"C:\Program Files\7-Zip", "Igor Pavlov", "26.06", null),
            // Composant système et mise à jour enfant : pas des applications.
            new RegistryApplicationEntry("KB5000000", @"C:\Windows\kb.exe",
                @"C:\Windows", "Microsoft", null, null, SystemComponent: true),
            new RegistryApplicationEntry("Update for Windows", @"C:\Windows\upd.exe",
                @"C:\Windows", "Microsoft", null, null,
                ReleaseType: "Security Update", ParentKeyName: "KB1"),
            // Aucun exe réel : inspectée mais non proposable.
            new RegistryApplicationEntry("Fantome", @"C:\NullePart\fantome.exe",
                @"C:\NullePart", null, null, null)
        };
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"C:\Jeux\Minecraft\mc.exe",
            @"C:\Program Files\7-Zip\7zFM.exe"
        };
        var folders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            [@"C:\Jeux\StumbleGuys"] = new[] { @"C:\Jeux\StumbleGuys\StumbleGuys.exe", @"C:\Jeux\StumbleGuys\unins000.exe" },
            [@"C:\Jeux\Aniimo"] = new[] { @"C:\Jeux\Aniimo\Aniimo.exe" },
            [@"C:\Jeux\Meccha"] = new[] { @"C:\Jeux\Meccha\MecchaChameleon.exe", @"C:\Jeux\Meccha\unins000.exe" }
        };
        var apps = ApplicationDiscoveryRules.BuildApplications(
            entries,
            existing.Contains,
            folder => folders.TryGetValue(folder, out var list) ? list : Array.Empty<string>());

        Assert.Equal(
            new[] { "Minecraft", "Stumble Guys", "Aniimo", "Meccha Chameleon", "7-Zip 26.06 (x64)" },
            apps.Select(a => a.Name));
        Assert.Equal(@"C:\Jeux\StumbleGuys\StumbleGuys.exe", apps[1].ExecutablePath);
        Assert.Equal(@"C:\Jeux\Meccha\MecchaChameleon.exe", apps[3].ExecutablePath);
    }

    [Fact]
    public async Task Reclassification_des_anciens_a_verifier()
    {
        var db = NewDatabase();
        var library = new GameLibraryService(db);
        library.Load();
        // État laissé par la v0.8.1 : outils et jeu reportés, Steam en
        // bibliothèque, un non et un ignorer déjà répondus.
        library.DeferApplication(@"C:\Program Files\7-Zip\7zFM.exe", "7-Zip 26.06 (x64)");
        library.DeferApplication(@"C:\Program Files\Android\Android Studio\bin\studio64.exe", "Android Studio");
        library.DeferApplication(@"C:\Jeux\Minecraft\mc.exe", "Minecraft");
        library.DeferApplication(@"C:\Jeux\Mystere\mystere.exe", "Jeu Mystere");
        library.RejectApplication(@"C:\Jeux\Non\non.exe", "Non");
        library.IgnoreApplication(@"C:\Jeux\Ignore\ignore.exe", "Ignoré");
        library.AddGame(App("Steam", @"C:\Program Files (x86)\Steam\steam.exe", "Valve"));

        // Premier scan v0.8.2 : Steam retiré, reportés reclassés.
        Assert.Equal(1, GameScanService.RemoveLaunchersFromLibrary(library));
        Assert.DoesNotContain(library.Data.Games, g => g.Name == "Steam");
        Assert.True(library.IsIgnored(@"C:\Program Files (x86)\Steam\steam.exe"));

        var discovered = new[]
        {
            App("7-Zip 26.06 (x64)", @"C:\Program Files\7-Zip\7zFM.exe", "Igor Pavlov"),
            App("Minecraft", @"C:\Jeux\Minecraft\mc.exe", "Mojang"),
            App("Non", @"C:\Jeux\Non\non.exe"),
            App("Ignoré", @"C:\Jeux\Ignore\ignore.exe")
        };
        var candidates = GameScanService.BuildCandidates(
            discovered, library, reclassifyDeferred: true);
        // Reportés inclus (même Android Studio et Mystère, non redécouverts),
        // non/ignorer jamais reproposés.
        Assert.Equal(4, candidates.Count);
        Assert.DoesNotContain(candidates, c => c.Name is "Non" or "Ignoré");

        var handler = new FakeIgdbHandler();
        var results = await Recognition(handler).RecognizeApplicationsAsync(candidates);
        var counters = GameScanService.ApplyResults(library, results, discovered.Length);

        Assert.Equal(1, counters.Added);      // Minecraft certain
        Assert.Equal(2, counters.Skipped);    // 7-Zip + Android Studio, sans question
        Assert.Equal(1, counters.Uncertain);  // seul le doute réel reste
        var remaining = Assert.Single(library.DeferredReviews);
        Assert.Equal("Jeu Mystere", remaining.DisplayLabel);
        Assert.Contains(library.Data.Games, g => g.Name == "Minecraft");
        // Réponses déjà données intactes.
        Assert.True(library.IsRejected(@"C:\Jeux\Non\non.exe"));
        Assert.True(library.IsIgnored(@"C:\Jeux\Ignore\ignore.exe"));
    }

    [Fact]
    public void Lancer_stumble_guys_icone_repare_vers_exe()
    {
        // Bug réel 23/12 : « Lancer » ouvrait la visionneuse sur un .ico
        // hashé, DisplayIcon registre stocké comme chemin de lancement.
        var game = new GameEntry
        {
            Name = "Stumble Guys",
            ExecutablePath = @"C:\Jeux\StumbleGuys\a1b2c3.ico",
            InstallPath = @"C:\Jeux\StumbleGuys"
        };
        Assert.False(GameLaunchRules.IsLaunchablePath(game.ExecutablePath));
        Assert.False(GameLaunchRules.IsLaunchablePath(@"C:\Jeux\cover.png"));
        Assert.True(GameLaunchRules.IsLaunchablePath(@"C:\Jeux\jeu.exe"));

        string resolved = GameLaunchRules.ResolveLaunchPath(
            game,
            fileExists: _ => false,
            listExecutables: folder => folder == @"C:\Jeux\StumbleGuys"
                ? new[] { @"C:\Jeux\StumbleGuys\StumbleGuys.exe", @"C:\Jeux\StumbleGuys\unins000.exe" }
                : Array.Empty<string>());
        Assert.Equal(@"C:\Jeux\StumbleGuys\StumbleGuys.exe", resolved);
    }

    [Fact]
    public void Reparation_entrees_existantes_chemin_icone()
    {
        var db = NewDatabase();
        var library = new GameLibraryService(db);
        library.Load();
        library.AddGame(new GameEntry
        {
            Name = "Stumble Guys",
            ExecutablePath = @"C:\Jeux\StumbleGuys\a1b2c3.ico",
            InstallPath = @"C:\Jeux\StumbleGuys",
            IsInstalled = true
        });

        int repaired = GameScanService.RepairLaunchPaths(
            library,
            fileExists: _ => false,
            listExecutables: _ => new[] { @"C:\Jeux\StumbleGuys\StumbleGuys.exe" });
        Assert.Equal(1, repaired);
        var game = Assert.Single(library.Data.Games);
        Assert.Equal(@"C:\Jeux\StumbleGuys\StumbleGuys.exe", game.ExecutablePath);
        Assert.True(library.IsConfirmed(@"C:\Jeux\StumbleGuys\StumbleGuys.exe"));
        Assert.True(library.IsIgnored(@"C:\Jeux\StumbleGuys\a1b2c3.ico"));

        // Persisté après redémarrage, et plus rien à réparer.
        var library2 = new GameLibraryService(NewDatabase());
        library2.Load();
        Assert.Equal(@"C:\Jeux\StumbleGuys\StumbleGuys.exe",
            Assert.Single(library2.Data.Games).ExecutablePath);
        Assert.Equal(0, GameScanService.RepairLaunchPaths(
            library2, _ => false, _ => Array.Empty<string>()));
    }

    [Fact]
    public async Task Reclassification_ancien_a_verifier_icone_ajoute_exe()
    {
        var db = NewDatabase();
        var library = new GameLibraryService(db);
        library.Load();
        library.DeferApplication(@"C:\Jeux\Minecraft\mc.ico", "Minecraft");
        var candidates = GameScanService.BuildCandidates(
            Array.Empty<GameEntry>(), library, reclassifyDeferred: true);
        var handler = new FakeIgdbHandler();
        var results = await Recognition(handler).RecognizeApplicationsAsync(candidates);
        var counters = GameScanService.ApplyResults(
            library, results, inspected: 0,
            fileExists: _ => false,
            listExecutables: _ => new[] { @"C:\Jeux\Minecraft\Minecraft.exe" });
        Assert.Equal(1, counters.Added);
        Assert.Equal(@"C:\Jeux\Minecraft\Minecraft.exe",
            Assert.Single(library.Data.Games).ExecutablePath);
        Assert.Empty(library.DeferredReviews);
    }

    [Fact]
    public void Nettoyage_nom_recherche_igdb()
    {
        Assert.Equal("7-Zip", GameRecognitionService.CleanSearchName("7-Zip 26.06 (x64)"));
        Assert.Equal("Minecraft", GameRecognitionService.CleanSearchName("Minecraft"));
        Assert.Equal("Portal 2", GameRecognitionService.CleanSearchName("Portal 2"));
        Assert.Equal("Forza Horizon 6", GameRecognitionService.CleanSearchName("Forza Horizon 6"));
    }

    [Fact]
    public void Version_082_partout()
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
        // Découverte complète : vues registre explicites, lecture seule.
        string discovery = File.ReadAllText(Path.Combine(root,
            "LumizLauncher/Modules/GamingHub/Services/ApplicationDiscoveryService.cs"));
        Assert.Contains("RegistryView.Registry64", discovery);
        Assert.Contains("RegistryView.Registry32", discovery);
        Assert.Contains("RegistryHive.LocalMachine", discovery);
        Assert.Contains("RegistryHive.CurrentUser", discovery);
        Assert.DoesNotContain("SetValue", discovery);
        Assert.DoesNotContain("CreateSubKey", discovery);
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
