using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v1.1 (Liam, 25/12 21 h 37) : jeux en double sur les deux apps
/// (Stumble Guys, Aniimo, Meccha Chameleon, plaquettes complètes et
/// incomplètes). Déduplication générale toutes sources, registre
/// caché persistant des titres vus pendant l'indexation : deuxième
/// copie du même titre enlevée, homonymes et éditions distinctes
/// préservés, doublons déjà présents fusionnés.
/// </summary>
public sealed class V110Tests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(),
        "lumiz-v110-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private GameLibraryService NewLibrary(string name = "test.db")
    {
        Directory.CreateDirectory(_root);
        var library = new GameLibraryService(
            new LumizDatabase(Path.Combine(_root, name)));
        library.Load();
        return library;
    }

    private static GameEntry SteamGame(string name, string folder, string appId) => new()
    {
        Name = name,
        ExecutablePath = $@"C:\SteamLibrary\steamapps\common\{folder}\{folder.Replace(" ", "")}.exe",
        InstallPath = $@"C:\SteamLibrary\steamapps\common\{folder}",
        Platform = "Steam",
        PlatformGameId = appId,
        DiscoverySource = "Steam",
        CoverImageUrl = "https://images.igdb.com/" +
            name.ToLowerInvariant().Replace(" ", "-") + ".jpg"
    };

    private static GameEntry RegistryCopy(string name, string exe) => new()
    {
        Name = name,
        ExecutablePath = exe,
        InstallPath = Path.GetDirectoryName(exe) ?? string.Empty,
        DiscoverySource = "Registre"
    };

    [Theory]
    [InlineData("Stumble Guys", "1677740")]
    [InlineData("Aniimo", "1234560")]
    [InlineData("Meccha Chameleon", "2345670")]
    public void PhotoDuplicates_SameTitleOtherSource_AreDuplicates(
        string name, string appId)
    {
        var steam = SteamGame(name, name, appId);
        var copy = RegistryCopy(name,
            $@"C:\Program Files\{name}\{name.Replace(" ", "")}Launcher.exe");
        Assert.True(DuplicateGameRules.AreDuplicates(steam, copy));
        Assert.Equal(
            DuplicateGameRules.CanonicalTitle(name),
            DuplicateGameRules.CanonicalTitle(copy));
    }

    [Fact]
    public void ExistingDuplicates_MergeKeepingSteamPinManualCover()
    {
        var library = NewLibrary();
        var steam = SteamGame("Stumble Guys", "Stumble Guys", "1677740");
        var copy = RegistryCopy("Stumble Guys",
            @"C:\Program Files\Stumble Guys\StumbleGuysLauncher.exe");
        copy.IsPinned = true;
        copy.IsManuallyAdded = true;
        copy.CoverImagePath = @"C:\Covers\stumble.jpg";
        library.Data.Games.Add(copy);
        library.Data.Games.Add(steam);

        Assert.Equal(1, library.MergeDuplicateGames());
        var kept = Assert.Single(library.Data.Games);
        Assert.Equal("Steam", kept.Platform);
        Assert.Equal("1677740", kept.PlatformGameId);
        Assert.True(kept.IsPinned);
        Assert.True(kept.IsManuallyAdded);
        Assert.Equal(@"C:\Covers\stumble.jpg", kept.CoverImagePath);
        Assert.True(library.IsIgnored(copy.ExecutablePath));
        Assert.Contains(library.Data.SeenGames,
            r => r.State == "duplicate" &&
                 r.CanonicalTitle == "stumble guys");
        Assert.Equal(0, library.MergeDuplicateGames());
    }

    [Fact]
    public void SameGame_SteamAndEpic_MergesOnce()
    {
        var library = NewLibrary();
        Assert.True(library.AddGame(SteamGame("Aniimo", "Aniimo", "1234560")));
        var epic = new GameEntry
        {
            Name = "Aniimo",
            ExecutablePath = @"C:\Epic Games\Aniimo\Aniimo.exe",
            InstallPath = @"C:\Epic Games\Aniimo",
            Platform = "Epic Games",
            PlatformGameId = "AniimoEpicApp",
            DiscoverySource = "Epic Games"
        };
        Assert.False(library.AddGame(epic));
        Assert.Single(library.Data.Games);
        Assert.True(library.IsIgnored(epic.ExecutablePath));
    }

    [Fact]
    public void Homonyms_DifferentYearAndPublisher_StaySeparate()
    {
        var library = NewLibrary();
        var old = SteamGame("Doom", "Doom", "2280");
        old.ReleaseYear = 1993;
        old.Publisher = "id Software";
        var remake = RegistryCopy("Doom", @"C:\Games\Doom2016\DOOMx64.exe");
        remake.ReleaseYear = 2016;
        remake.Publisher = "Bethesda Softworks";
        Assert.False(DuplicateGameRules.AreDuplicates(old, remake));
        Assert.True(library.AddGame(old));
        Assert.True(library.AddGame(remake));
        Assert.Equal(2, library.Data.Games.Count);
        Assert.Equal(0, library.MergeDuplicateGames());
    }

    [Theory]
    [InlineData("Jeu Mystère", "Jeu Mystère Deluxe Edition")]
    [InlineData("Jeu Mystère", "Jeu Mystère Remastered")]
    [InlineData("Jeu Mystère", "Jeu Mystère Demo")]
    public void DistinctEditions_StaySeparate(string first, string second)
    {
        var a = RegistryCopy(first, @"C:\Games\Mystere\Mystere.exe");
        var b = RegistryCopy(second, @"C:\Games\MystereDeluxe\Mystere.exe");
        Assert.False(DuplicateGameRules.AreDuplicates(a, b));
    }

    [Fact]
    public void StrongIdentity_SteamProtocolAndIgdbId_Merge()
    {
        var steam = SteamGame("Meccha Chameleon", "Meccha Chameleon", "2345670");
        var shortcut = new GameEntry
        {
            Name = "Meccha Chameleon",
            ExecutablePath = "steam://rungameid/2345670",
            DiscoverySource = "Raccourci"
        };
        Assert.True(DuplicateGameRules.AreDuplicates(steam, shortcut));

        var igdbA = RegistryCopy("Aniimo", @"C:\Games\Aniimo\Aniimo.exe");
        igdbA.IgdbGameId = "424242";
        var igdbB = RegistryCopy("Aniimo (Steam)", @"D:\Jeux\Aniimo\Launch.exe");
        igdbB.IgdbGameId = "424242";
        Assert.True(DuplicateGameRules.AreDuplicates(igdbA, igdbB));
    }

    [Fact]
    public void SeenRegistry_PersistsAndBlocksRemovedTitleCopy()
    {
        var library = NewLibrary("registry.db");
        var game = SteamGame("Aniimo", "Aniimo", "1234560");
        Assert.True(library.AddGame(game));
        Assert.True(library.RemoveGameAndSuppress(game.Id));

        var copy = RegistryCopy("Aniimo", @"D:\Jeux\Aniimo\Aniimo.exe");
        Assert.False(library.AddGame(copy));
        Assert.Empty(library.Data.Games);
        Assert.True(library.IsIgnored(copy.ExecutablePath));

        // Registre persistant après rechargement complet.
        var reloaded = NewLibrary("registry.db");
        Assert.Contains(reloaded.Data.SeenGames,
            r => r.CanonicalTitle == "aniimo" && r.State == "removed");
        var another = RegistryCopy("Aniimo", @"E:\Games\Aniimo\Aniimo.exe");
        Assert.Empty(GameScanPlanner.SelectCandidates(
            new[] { another }, reloaded));
        Assert.Empty(reloaded.Data.Games);

        // Ajout manuel explicite : Liam fait foi, le jeu revient.
        another.IsManuallyAdded = true;
        Assert.True(reloaded.AddGame(another));
        Assert.Single(reloaded.Data.Games);
    }

    [Fact]
    public void ScanPlanner_DuplicateCandidates_OneAnalyzed()
    {
        var library = NewLibrary();
        var candidates = GameScanPlanner.SelectCandidates(new[]
        {
            RegistryCopy("Stumble Guys",
                @"C:\Program Files\Stumble Guys\StumbleGuysLauncher.exe"),
            SteamGame("Stumble Guys", "Stumble Guys", "1677740"),
            RegistryCopy("Petit Planet", @"C:\Games\PetitPlanet\PetitPlanet.exe")
        }, library);
        Assert.Equal(2, candidates.Count);
        Assert.Contains(candidates, c => c.Platform == "Steam");
    }

    [Fact]
    public void ScanPlanner_DuplicateOfLibrary_SuppressedBeforeIgdb()
    {
        var library = NewLibrary();
        Assert.True(library.AddGame(
            SteamGame("Meccha Chameleon", "Meccha Chameleon", "2345670")));
        var copy = RegistryCopy("Meccha Chameleon",
            @"C:\Users\Liam\Desktop\MecchaChameleon.exe");
        copy.DiscoverySource = "Raccourci";
        Assert.Empty(GameScanPlanner.SelectCandidates(new[] { copy }, library));
        Assert.True(library.IsIgnored(copy.ExecutablePath));
        Assert.Single(library.Data.Games);
    }

    [Fact]
    public void MergeSources_DeduplicatesAllSources()
    {
        var merged = GameLibraryDiscoveryRules.MergeSources(new[]
        {
            RegistryCopy("Aniimo", @"C:\Program Files\Aniimo\AniimoLauncher.exe"),
            SteamGame("Aniimo", "Aniimo", "1234560"),
            RegistryCopy("Aniimo Deluxe Edition", @"C:\Games\AniimoDeluxe\Aniimo.exe")
        });
        Assert.Equal(2, merged.Count);
        Assert.Contains(merged, g => g.Platform == "Steam");
    }

    [Fact]
    public void ManualDuplicate_MergesPinCoverManual()
    {
        var library = NewLibrary();
        var steam = SteamGame("Stumble Guys", "Stumble Guys", "1677740");
        steam.IsPinned = true;
        Assert.True(library.AddGame(steam));
        var manual = RegistryCopy("Stumble Guys", @"D:\Jeux\Stumble\Stumble.exe");
        manual.CoverImagePath = @"C:\Covers\manual.jpg";
        var outcome = ManualGameAddService.AddConfirmed(library, manual);
        Assert.Equal(ManualAddOutcome.AlreadyInLibrary, outcome);
        var kept = Assert.Single(library.Data.Games);
        Assert.True(kept.IsManuallyAdded);
        Assert.True(kept.IsPinned);
        Assert.Equal(@"C:\Covers\manual.jpg", kept.CoverImagePath);
    }

    [Fact]
    public void ApplyResults_DuplicateNeedsReview_NoQuestionNoDefer()
    {
        var library = NewLibrary();
        Assert.True(library.AddGame(SteamGame("Aniimo", "Aniimo", "1234560")));
        var copy = RegistryCopy("Aniimo", @"D:\Jeux\Aniimo\Aniimo.exe");
        bool notified = false;
        var counters = GameScanService.ApplyResults(
            library,
            new[]
            {
                (copy, new GameRecognitionResult
                {
                    Decision = GameRecognitionDecision.NeedsReview,
                    Confidence = 0.75,
                    Reason = "Doute",
                    MatchedGame = copy
                })
            },
            inspected: 1,
            notifyReview: (_, _) => notified = true);
        Assert.False(notified);
        Assert.Equal(0, counters.Uncertain);
        Assert.Empty(library.DeferredReviews);
        Assert.Single(library.Data.Games);
    }

    [Fact]
    public void IgdbIdAndRegistry_PersistInDatabase()
    {
        var library = NewLibrary("persist.db");
        var game = SteamGame("Aniimo", "Aniimo", "1234560");
        game.IgdbGameId = "98765";
        Assert.True(library.AddGame(game));
        var reloaded = NewLibrary("persist.db");
        var kept = Assert.Single(reloaded.Data.Games);
        Assert.Equal("1234560", kept.PlatformGameId);
        Assert.Equal("98765", kept.IgdbGameId);
        Assert.Contains(reloaded.Data.SeenGames,
            r => r.CanonicalTitle == "aniimo" && r.State == "present" &&
                 r.IgdbGameId == "98765");
        Assert.Equal(7, LumizDatabase.CurrentSchemaVersion);
    }

    [Fact]
    public void Version110_Guards()
    {
        string root = FindRepoRoot();
        foreach (string rel in new[]
        {
            "LumizLauncher/LumizLauncher.csproj",
            "installer/InstallLauncher/InstallLauncher.csproj",
            "installer/UninstallLauncher/UninstallLauncher.csproj",
            "LumizLauncher.Uninstall/LumizLauncher.Uninstall.csproj"
        })
        {
            string text = File.ReadAllText(Path.Combine(root, rel));
            Assert.Contains("<Version>1.1.0</Version>", text);
            Assert.Contains("<AssemblyVersion>1.1.0.0</AssemblyVersion>", text);
            Assert.Contains("<FileVersion>1.1.0.0</FileVersion>", text);
        }
        string readme = File.ReadAllText(Path.Combine(root, "README.md"));
        Assert.Contains("Version : 1.1.0", readme);
        Assert.Contains("releases/download/v1.1.0/Install%20Launcher.exe", readme);
        Assert.True(File.Exists(Path.Combine(root,
            "docs/release-notes-v1.1.0.md")));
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
        throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }
}
