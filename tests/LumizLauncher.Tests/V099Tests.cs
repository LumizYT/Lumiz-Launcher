using System.Net;
using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using LumizLauncher.Modules.GamingHub.Services.Metadata;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v0.9.9 (demande de Liam, 24/12 23 h 04) : bouton jaquette à côté
/// de « Ajouter un jeu » pour les jeux sans cover (image locale,
/// URL https, recherche IGDB/SteamGridDB), exclusion de Launcher
/// lui-même de la détection, et déduplication Minecraft Microsoft
/// Store + Minecraft Launcher en un seul jeu au lancement correct.
/// </summary>
public sealed class V099Tests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v099-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private GameLibraryService NewLibrary()
    {
        Directory.CreateDirectory(_root);
        var library = new GameLibraryService(
            new LumizDatabase(Path.Combine(_root, Guid.NewGuid() + ".db")));
        library.Load();
        return library;
    }

    private static readonly byte[] PngBytes =
        { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4 };
    private static readonly byte[] JpegBytes =
        { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4 };

    // ---------- Exclusion de soi ----------

    [Theory]
    [InlineData("Launcher", @"C:\Users\Liam\AppData\Local\Programs\Launcher\Launcher.exe")]
    [InlineData("Lumiz Launcher", @"C:\Users\Liam\AppData\Local\Programs\Lumiz Launcher\LumizLauncher.exe")]
    [InlineData("Install Launcher", @"C:\Users\Liam\Downloads\Install Launcher.exe")]
    [InlineData("Uninstaller", @"C:\Users\Liam\AppData\Local\Programs\Launcher\Uninstaller.exe")]
    [InlineData("Launcher", @"D:\Apps\Launcher\Launcher.exe")]
    public void SelfApplication_IsExcluded(string name, string path) =>
        Assert.True(SelfApplicationRules.IsSelfApplication(name, path));

    [Theory]
    // launcher.exe générique d'un autre éditeur : pas notre app.
    [InlineData("Rockstar Games Launcher", @"C:\Program Files\Rockstar Games\Launcher\Launcher.exe")]
    [InlineData("Some Game", @"C:\Games\SomeGame\Launcher.exe")]
    [InlineData("Minecraft Launcher", @"C:\XboxGames\Minecraft Launcher\Content\MinecraftLauncher.exe")]
    public void OtherLaunchers_AreNotSelf(string name, string path) =>
        Assert.False(SelfApplicationRules.IsSelfApplication(name, path));

    [Fact]
    public void SelfApplication_SameInstallDirectoryAsProcess_IsExcluded() =>
        Assert.True(SelfApplicationRules.IsSelfApplication(
            "Renommé", @"C:\Apps\MonDossier\Uninstaller.exe",
            selfExecutablePath: @"C:\Apps\MonDossier\Launcher.exe"));

    [Fact]
    public void ScanCandidates_ExcludeSelf()
    {
        var library = NewLibrary();
        var apps = new[]
        {
            new GameEntry
            {
                Name = "Launcher",
                ExecutablePath = @"C:\Users\Liam\AppData\Local\Programs\Launcher\Launcher.exe"
            },
            new GameEntry
            {
                Name = "Petit Planet",
                ExecutablePath = @"C:\Games\PetitPlanet\PetitPlanet.exe"
            }
        };
        var candidates = GameScanPlanner.SelectCandidates(apps, library);
        Assert.Single(candidates);
        Assert.Equal("Petit Planet", candidates[0].Name);
    }

    [Fact]
    public void SelfInLibrary_IsRemovedByCleanup()
    {
        var library = NewLibrary();
        library.AddGame(new GameEntry
        {
            Name = "Launcher",
            ExecutablePath = @"C:\Users\Liam\AppData\Local\Programs\Launcher\Launcher.exe"
        });
        Assert.Equal(1, GameScanService.RemoveLaunchersFromLibrary(library));
        Assert.Empty(library.Data.Games);
        Assert.True(library.IsIgnored(
            @"C:\Users\Liam\AppData\Local\Programs\Launcher\Launcher.exe"));
    }

    [Fact]
    public void ManualAdd_SelfApplication_IsRefused()
    {
        var library = NewLibrary();
        var outcome = ManualGameAddService.AddConfirmed(library, new GameEntry
        {
            Name = "Launcher",
            ExecutablePath = @"C:\Users\Liam\AppData\Local\Programs\Launcher\Launcher.exe"
        });
        Assert.Equal(ManualAddOutcome.SelfApplication, outcome);
        Assert.Empty(library.Data.Games);
    }

    // ---------- Déduplication Minecraft ----------

    private static GameEntry MinecraftStore() => new()
    {
        Name = "Minecraft",
        ExecutablePath = @"shell:AppsFolder\Microsoft.MinecraftUWP_8wekyb3d8bbwe!App",
        InstallPath = @"C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_1.21_x64__8wekyb3d8bbwe",
        Platform = "Microsoft Store",
        PlatformGameId = "Microsoft.MinecraftUWP_8wekyb3d8bbwe",
        DiscoverySource = "Microsoft Store",
        CoverImageUrl = "https://images.igdb.com/minecraft.jpg"
    };

    private static GameEntry MinecraftLauncher() => new()
    {
        Name = "Minecraft Launcher",
        ExecutablePath = @"C:\XboxGames\Minecraft Launcher\Content\MinecraftLauncher.exe",
        InstallPath = @"C:\XboxGames\Minecraft Launcher\Content",
        DiscoverySource = "Xbox"
    };

    [Fact]
    public void MinecraftStoreAndLauncher_AreDuplicates_DungeonsIsNot()
    {
        Assert.True(DuplicateGameRules.AreDuplicates(
            MinecraftStore(), MinecraftLauncher()));
        Assert.False(DuplicateGameRules.AreDuplicates(
            MinecraftStore(),
            new GameEntry { Name = "Minecraft Dungeons", ExecutablePath = @"C:\Games\Dungeons.exe" }));
        Assert.Null(DuplicateGameRules.DuplicateFamilyKey(
            new GameEntry { Name = "Minecraft Legends" }));
    }

    [Fact]
    public void AddGame_MinecraftDuplicate_KeepsLauncherLaunchAndCover()
    {
        var library = NewLibrary();
        Assert.True(library.AddGame(MinecraftStore()));
        // Le second accès ne crée pas un deuxième jeu : l'entrée
        // gardée lance le Minecraft Launcher, jaquette conservée.
        Assert.False(library.AddGame(MinecraftLauncher()));
        var game = Assert.Single(library.Data.Games);
        Assert.Equal("Minecraft", game.Name);
        Assert.Contains("MinecraftLauncher.exe", game.ExecutablePath);
        Assert.Equal("https://images.igdb.com/minecraft.jpg", game.CoverImageUrl);
        // L'accès Store écarté est ignoré : il ne reviendra pas.
        Assert.True(library.IsIgnored(MinecraftStore().ExecutablePath));
    }

    [Fact]
    public void MergeDuplicateGames_CleansExistingDuplicates()
    {
        var library = NewLibrary();
        var store = MinecraftStore();
        store.PlayTime = TimeSpan.FromHours(3);
        var launcher = MinecraftLauncher();
        launcher.CoverImagePath = @"C:\Covers\minecraft.jpg";
        // Insertion directe des deux doublons (état d'avant v0.9.9).
        library.Data.Games.Add(store);
        library.Data.Games.Add(launcher);
        Assert.Equal(1, library.MergeDuplicateGames());
        var game = Assert.Single(library.Data.Games);
        Assert.Contains("MinecraftLauncher.exe", game.ExecutablePath);
        Assert.Equal(@"C:\Covers\minecraft.jpg", game.CoverImagePath);
        Assert.Equal(TimeSpan.FromHours(3), game.PlayTime);
        Assert.Equal(0, library.MergeDuplicateGames());
    }

    [Fact]
    public void ScanCandidates_MinecraftOnce_PreferringLauncher()
    {
        var library = NewLibrary();
        var candidates = GameScanPlanner.SelectCandidates(
            new[] { MinecraftStore(), MinecraftLauncher() }, library);
        var candidate = Assert.Single(candidates);
        Assert.Contains("MinecraftLauncher.exe", candidate.ExecutablePath);
    }

    // ---------- Jaquette manuelle ----------

    [Fact]
    public void GamesWithoutCover_ListsOnlyMissing()
    {
        var games = new[]
        {
            new GameEntry { Name = "Sans cover" },
            new GameEntry { Name = "Avec URL", CoverImageUrl = "https://x/y.jpg" },
            new GameEntry { Name = "Fichier perdu", CoverImagePath = @"C:\Covers\perdu.jpg" },
            new GameEntry { Name = "Avec fichier", CoverImagePath = @"C:\Covers\ok.jpg" }
        };
        var missing = ManualCoverService.GamesWithoutCover(
            games, path => path.EndsWith("ok.jpg"));
        Assert.Equal(
            new[] { "Fichier perdu", "Sans cover" },
            missing.Select(g => g.Name).ToArray());
    }

    [Fact]
    public void LocalImage_IsValidatedBySignatureAndCopiedToCovers()
    {
        Directory.CreateDirectory(_root);
        string source = Path.Combine(_root, "ma-jaquette.txt"); // extension trompeuse
        File.WriteAllBytes(source, PngBytes);
        string covers = Path.Combine(_root, "Covers");
        var game = new GameEntry { Name = "Jeu Mystère ?" };
        string? path = new ManualCoverService(covers)
            .SetCoverFromLocalFile(game, source);
        Assert.NotNull(path);
        Assert.EndsWith(".png", path);
        Assert.True(File.Exists(path));
        Assert.Equal(path, game.CoverImagePath);
        Assert.DoesNotContain("?", Path.GetFileName(path));
    }

    [Fact]
    public void LocalNonImage_IsRefusedWithoutTouchingGame()
    {
        Directory.CreateDirectory(_root);
        string source = Path.Combine(_root, "faux.png");
        File.WriteAllBytes(source, "pas une image"u8.ToArray());
        var game = new GameEntry { Name = "Jeu" };
        Assert.Null(new ManualCoverService(Path.Combine(_root, "Covers"))
            .SetCoverFromLocalFile(game, source));
        Assert.Null(game.CoverImagePath);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        public required Func<HttpRequestMessage, HttpResponseMessage> Respond;
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(Respond(request));
    }

    [Fact]
    public async Task UrlCover_HttpsImage_IsDownloadedAndPosed()
    {
        var http = new HttpClient(new StubHandler
        {
            Respond = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(JpegBytes)
            }
        });
        var game = new GameEntry { Name = "Jeu URL" };
        string? path = await new ManualCoverService(
                Path.Combine(_root, "Covers"), http)
            .SetCoverFromUrlAsync(game, "https://exemple.fr/cover.jpg");
        Assert.NotNull(path);
        Assert.EndsWith(".jpg", path);
        Assert.Equal(path, game.CoverImagePath);
    }

    [Theory]
    [InlineData("http://exemple.fr/cover.jpg")] // https seulement
    [InlineData("pas une url")]
    [InlineData("")]
    public async Task UrlCover_NonHttps_IsRefused(string url)
    {
        var game = new GameEntry { Name = "Jeu" };
        Assert.Null(await new ManualCoverService(
                Path.Combine(_root, "Covers"))
            .SetCoverFromUrlAsync(game, url));
        Assert.Null(game.CoverImagePath);
    }

    [Fact]
    public async Task UrlCover_NonImageContent_IsRefused()
    {
        var http = new HttpClient(new StubHandler
        {
            Respond = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html>pas une image</html>")
            }
        });
        var game = new GameEntry { Name = "Jeu" };
        Assert.Null(await new ManualCoverService(
                Path.Combine(_root, "Covers"), http)
            .SetCoverFromUrlAsync(game, "https://exemple.fr/cover.jpg"));
        Assert.Null(game.CoverImagePath);
    }

    // ---------- Version / UI guards ----------

    [Fact]
    public void Version_Is099_Everywhere()
    {
        string root = FindRepoRoot();
        foreach (string csproj in new[]
                 {
                     "LumizLauncher/LumizLauncher.csproj",
                     "LumizLauncher.Uninstall/LumizLauncher.Uninstall.csproj",
                     "installer/InstallLauncher/InstallLauncher.csproj",
                     "installer/UninstallLauncher/UninstallLauncher.csproj"
                 })
        {
            string text = File.ReadAllText(Path.Combine(root, csproj));
            Assert.Contains("<Version>10.0.0</Version>", text);
            Assert.Contains("<AssemblyVersion>10.0.0.0</AssemblyVersion>", text);
            Assert.Contains("<FileVersion>10.0.0.0</FileVersion>", text);
        }
    }

    [Fact]
    public void Settings_HasCoverButtonNextToAddGame()
    {
        string settings = File.ReadAllText(Path.Combine(
            FindRepoRoot(), "LumizLauncher/UI/Settings/SettingsView.xaml.cs"));
        Assert.Contains("Ajouter un jeu…", settings);
        Assert.Contains("Ajouter une jaquette…", settings);
        Assert.Contains("ManualCoverService.GamesWithoutCover", settings);
        Assert.Contains("Rechercher automatiquement (IGDB / SteamGridDB)", settings);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
                 { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null && !File.Exists(Path.Combine(
                       dir.FullName, "LumizLauncher", "LumizLauncher.csproj")))
                dir = dir.Parent;
            if (dir is not null) return dir.FullName;
        }
        throw new InvalidOperationException("Racine du dépôt introuvable.");
    }
}
