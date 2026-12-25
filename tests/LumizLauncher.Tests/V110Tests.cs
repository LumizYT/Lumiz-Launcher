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
        Assert.Equal(8, LumizDatabase.CurrentSchemaVersion);
    }

    [Fact]
    public void PhotoLibrary_DistinctGamesAndCopies_ExactlyOnePlaquetteEach()
    {
        // Régression retour réel 25/12 22 h 08 : après la v1.1, il ne
        // restait que Stumble Guys, What The Golf?, Roblox, Minecraft,
        // Fortnite et Genshin Impact. Aniimo, Meccha Chameleon, Petit
        // Planet et Among Us avaient disparu — les DEUX copies. Les
        // copies incomplètes vivaient sous le dossier parent de la
        // boutique (Steam, HoYoPlay, Epic Games) : ce dossier parent
        // ne doit jamais fusionner des jeux distincts entre eux.
        var library = NewLibrary("photo.db");
        GameEntry Copy(string name, string exe, string install) => new()
        {
            Name = name,
            ExecutablePath = exe,
            InstallPath = install,
            DiscoverySource = "Registre"
        };
        var games = new List<GameEntry>
        {
            SteamGame("Stumble Guys", "Stumble Guys", "1677740"),
            SteamGame("Aniimo", "Aniimo", "1234560"),
            SteamGame("Meccha Chameleon", "Meccha Chameleon", "2345670"),
            new()
            {
                Name = "What The Golf?",
                ExecutablePath = @"C:\GOG Games\What The Golf\WhatTheGolf.exe",
                InstallPath = @"C:\GOG Games\What The Golf",
                Platform = "GOG", PlatformGameId = "123", DiscoverySource = "GOG"
            },
            new()
            {
                Name = "Roblox",
                ExecutablePath = @"C:\Users\Liam\AppData\Local\Roblox\Versions\version-1\RobloxPlayerBeta.exe",
                InstallPath = @"C:\Users\Liam\AppData\Local\Roblox\Versions\version-1",
                Platform = "Dossier portable", DiscoverySource = "Dossier portable"
            },
            new()
            {
                Name = "Petit Planet",
                ExecutablePath = @"C:\Program Files\HoYoPlay\games\Petit Planet\PetitPlanet.exe",
                InstallPath = @"C:\Program Files\HoYoPlay\games\Petit Planet",
                Platform = "HoYoPlay", DiscoverySource = "HoYoPlay"
            },
            new()
            {
                Name = "Minecraft",
                ExecutablePath = @"C:\XboxGames\Minecraft\Content\Minecraft.Windows.exe",
                InstallPath = @"C:\XboxGames\Minecraft\Content",
                Platform = "Xbox", DiscoverySource = "Xbox"
            },
            new()
            {
                Name = "Among Us",
                ExecutablePath = @"C:\Program Files\Epic Games\AmongUs\Among Us.exe",
                InstallPath = @"C:\Program Files\Epic Games\AmongUs",
                Platform = "IGDB", DiscoverySource = "Registre"
            },
            new()
            {
                Name = "Fortnite",
                ExecutablePath = @"C:\Program Files\Epic Games\Fortnite\FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe",
                InstallPath = @"C:\Program Files\Epic Games\Fortnite",
                Platform = "Epic Games", PlatformGameId = "Fortnite",
                DiscoverySource = "Epic Games"
            },
            new()
            {
                Name = "Genshin Impact",
                ExecutablePath = @"C:\Program Files\HoYoPlay\games\Genshin Impact game\GenshinImpact.exe",
                InstallPath = @"C:\Program Files\HoYoPlay\games\Genshin Impact game",
                Platform = "HoYoPlay", DiscoverySource = "HoYoPlay"
            },
            // Deuxièmes copies incomplètes, sous le dossier parent boutique.
            Copy("Stumble Guys", @"C:\SteamLibrary\StumbleGuys.exe", @"C:\SteamLibrary"),
            Copy("Aniimo", @"C:\SteamLibrary\Aniimo.exe", @"C:\SteamLibrary"),
            Copy("Meccha Chameleon", @"C:\SteamLibrary\MecchaChameleon.exe", @"C:\SteamLibrary"),
            Copy("Petit Planet", @"C:\Program Files\HoYoPlay\PetitPlanet.exe", @"C:\Program Files\HoYoPlay"),
            Copy("Among Us", @"C:\Program Files\Epic Games\AmongUs.exe", @"C:\Program Files\Epic Games"),
            Copy("Minecraft Launcher",
                @"C:\Program Files (x86)\Minecraft Launcher\MinecraftLauncher.exe",
                @"C:\Program Files (x86)\Minecraft Launcher")
        };
        foreach (var game in games)
            library.Data.Games.Add(game);
        library.Save(); // plaquettes persistées, comme la vraie bibliothèque

        library.MergeDuplicateGames();

        var names = library.Data.Games.Select(g => g.Name)
            .OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[]
        {
            "Among Us", "Aniimo", "Fortnite", "Genshin Impact",
            "Meccha Chameleon", "Minecraft", "Petit Planet", "Roblox",
            "Stumble Guys", "What The Golf?"
        }, names);
        Assert.Equal(10, library.GamesForDisplay().Count);
        // Idempotent : un deuxième passage ne retire plus rien.
        Assert.Equal(0, library.MergeDuplicateGames());
        Assert.Equal(10, library.Data.Games.Count);
        // Et après rechargement complet, toujours exactement une
        // plaquette par jeu, compteur compris.
        var reloaded = NewLibrary("photo.db");
        reloaded.MergeDuplicateGames();
        Assert.Equal(10, reloaded.Data.Games.Count);
        Assert.Equal(10, reloaded.GamesForDisplay().Count);
    }

    [Theory]
    [InlineData("Aniimo", "Stumble Guys")]
    [InlineData("Petit Planet", "Genshin Impact")]
    [InlineData("Among Us", "Fortnite")]
    public void DistinctGames_SameParentStoreFolder_AreNotDuplicates(
        string first, string second)
    {
        var copy = RegistryCopy(first,
            $@"C:\SteamLibrary\{first.Replace(" ", "")}.exe");
        copy.InstallPath = @"C:\SteamLibrary";
        var other = SteamGame(second, second, "999");
        Assert.False(DuplicateGameRules.AreDuplicates(copy, other));
        Assert.False(DuplicateGameRules.AreDuplicates(other, copy));
    }

    [Fact]
    public void GroupDuplicates_BridgeCopy_DoesNotChainDistinctGames()
    {
        var stumble = SteamGame("Stumble Guys", "Stumble Guys", "1677740");
        var aniimoCopy = RegistryCopy("Aniimo", @"C:\SteamLibrary\Aniimo.exe");
        aniimoCopy.InstallPath = @"C:\SteamLibrary";
        var aniimo = SteamGame("Aniimo", "Aniimo", "1234560");
        var groups = DuplicateGameRules.GroupDuplicates(
            new[] { stumble, aniimoCopy, aniimo });
        Assert.Equal(2, groups.Count);
        Assert.Contains(groups, g => g.Count == 1 && g[0].Name == "Stumble Guys");
        Assert.Contains(groups, g => g.Count == 2 &&
            g.All(x => x.Name == "Aniimo"));
    }

    [Fact]
    public void MergeDuplicateGames_SameIdCopies_KeepsExactlyOneAfterReload()
    {
        var library = NewLibrary("same-id.db");
        var kept = SteamGame("Aniimo", "Aniimo", "1234560");
        var copy = RegistryCopy("Aniimo", @"D:\Jeux\Aniimo\Aniimo.exe");
        copy.Id = kept.Id; // collision d'id héritée : ne doit pas tuer la gardée
        library.Data.Games.Add(kept);
        library.Data.Games.Add(copy);
        library.MergeDuplicateGames();
        Assert.Single(library.Data.Games);
        var reloaded = NewLibrary("same-id.db");
        Assert.Single(reloaded.Data.Games);
        Assert.Equal("Aniimo", reloaded.Data.Games[0].Name);
    }

    [Fact]
    public void MissingGame_StaleRegistryDuplicate_ScanRestoresAndCounts()
    {
        // État laissé par le bug : plaquette gardée disparue, registre
        // « present » + « duplicate », copie ignorée. Le scan doit
        // restaurer exactement une plaquette et la compter ajoutée,
        // pas écarter la copie comme doublon d'un jeu absent.
        var library = NewLibrary("missing.db");
        var kept = SteamGame("Aniimo", "Aniimo", "1234560");
        Assert.True(library.AddGame(kept));
        var copy = RegistryCopy("Aniimo", @"D:\Jeux\Aniimo\Aniimo.exe");
        Assert.True(library.SuppressDuplicateCandidate(copy));
        Assert.True(library.RemoveGame(kept.Id)); // disparition bug, pas un retrait Liam
        Assert.Empty(library.Data.Games);

        var reloaded = NewLibrary("missing.db");
        // Restauration dès le chargement depuis le registre confirmé…
        Assert.Single(reloaded.Data.Games);
        Assert.Equal("Aniimo", reloaded.Data.Games[0].Name);
        // …et le scan ne crée pas de deuxième plaquette.
        Assert.Empty(GameScanPlanner.SelectCandidates(new[] { copy }, reloaded));
        Assert.Single(reloaded.Data.Games);
    }

    [Fact]
    public void MissingGame_OnlyDuplicateRegistry_ScanCandidateRestoresCounted()
    {
        var library = NewLibrary("missing-copy.db");
        var kept = SteamGame("Meccha Chameleon", "Meccha Chameleon", "2345670");
        Assert.True(library.AddGame(kept));
        var copy = RegistryCopy("Meccha Chameleon", @"D:\Jeux\Meccha\MecchaChameleon.exe");
        Assert.True(library.SuppressDuplicateCandidate(copy));
        Assert.True(library.RemoveGame(kept.Id));
        // Simule un registre où seule la ligne duplicate subsiste.
        library.Data.SeenGames.RemoveAll(r => r.State == "present");

        var candidates = GameScanPlanner.SelectCandidates(new[] { copy }, library);
        var candidate = Assert.Single(candidates);
        var counters = GameScanService.ApplyResults(
            library,
            new[]
            {
                (candidate, new GameRecognitionResult
                {
                    Decision = GameRecognitionDecision.Game,
                    Confidence = 0.98,
                    Reason = "Certain",
                    MatchedGame = candidate
                })
            },
            inspected: 1);
        Assert.Equal(1, counters.Added);
        Assert.Single(library.Data.Games);
    }

    [Fact]
    public void RemovedGame_ExplicitTombstone_ScanNeverRestores()
    {
        var library = NewLibrary("removed.db");
        var game = SteamGame("Petit Planet", "Petit Planet", "555");
        Assert.True(library.AddGame(game));
        Assert.True(library.RemoveGameAndSuppress(game.Id));
        var copy = RegistryCopy("Petit Planet", @"D:\Jeux\PetitPlanet\PetitPlanet.exe");
        Assert.Empty(GameScanPlanner.SelectCandidates(new[] { copy }, library));
        Assert.False(library.AddGame(copy));
        var reloaded = NewLibrary("removed.db");
        Assert.Empty(reloaded.Data.Games);
        Assert.Empty(GameScanPlanner.SelectCandidates(new[] { copy }, reloaded));
    }

    [Fact]
    public void ManualReaddAfterRemoved_ClearsTombstone_GameStaysSingle()
    {
        var library = NewLibrary("manual-readd.db");
        var game = SteamGame("Among Us", "Among Us", "945360");
        Assert.True(library.AddGame(game));
        Assert.True(library.RemoveGameAndSuppress(game.Id));
        var manual = RegistryCopy("Among Us", @"D:\Jeux\AmongUs\Among Us.exe");
        manual.IsManuallyAdded = true;
        Assert.True(library.AddGame(manual));
        var copy = RegistryCopy("Among Us", @"E:\Games\AmongUs\Among Us.exe");
        Assert.False(library.AddGame(copy));
        Assert.Single(library.Data.Games);
        Assert.DoesNotContain(library.Data.SeenGames,
            r => r.CanonicalTitle == "among us" && r.State == "removed");
        var reloaded = NewLibrary("manual-readd.db");
        Assert.Single(reloaded.Data.Games);
    }

    [Fact]
    public void ApplyResults_DuplicateConfirmed_CountsSkippedNotAdded()
    {
        var library = NewLibrary();
        Assert.True(library.AddGame(SteamGame("Aniimo", "Aniimo", "1234560")));
        var copy = RegistryCopy("Aniimo", @"D:\Jeux\Aniimo\Aniimo.exe");
        var counters = GameScanService.ApplyResults(
            library,
            new[]
            {
                (copy, new GameRecognitionResult
                {
                    Decision = GameRecognitionDecision.Game,
                    Confidence = 0.98,
                    Reason = "Certain",
                    MatchedGame = copy
                })
            },
            inspected: 1);
        Assert.Equal(0, counters.Added);
        Assert.Equal(1, counters.Skipped);
        Assert.Single(library.Data.Games);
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
