using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>v10.0 (Liam, 25/12) : retrait en Paramètres, manette
/// seulement bibliothèque vide, indexation jaquettes, fond sobre,
/// développeur Laboratoire Lumiz.</summary>
public sealed class V100Tests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(),
        "lumiz-v100-tests-" + Guid.NewGuid().ToString("N"));
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [Fact]
    public void RemoveGame_ThenIgnore_IsDurable()
    {
        Directory.CreateDirectory(_root);
        var library = new GameLibraryService(new LumizDatabase(
            Path.Combine(_root, "test.db")));
        library.Load();
        var game = new GameEntry { Name = "Jeu", ExecutablePath = @"C:\Games\Jeu\Jeu.exe" };
        Assert.True(library.AddGame(game));
        Assert.True(library.RemoveGame(game.Id));
        library.IgnoreApplication(game.ExecutablePath, game.Name);
        library.Load();
        Assert.Empty(library.Data.Games);
        Assert.True(library.IsIgnored(game.ExecutablePath));
        Assert.Empty(GameScanPlanner.SelectCandidates(new[] { game }, library));
    }

    [Fact]
    public void Background_IsCappedPerCycle()
    {
        Assert.Equal(25, BackgroundGameWatchService.MaxCandidatesPerBackgroundCycle);
        Assert.Equal(5, BackgroundGameWatchService.MaxCoverRepairsPerBackgroundCycle);
    }

    [Fact]
    public void UiGuards_V100()
    {
        string root = FindRepoRoot();
        string xaml = File.ReadAllText(Path.Combine(root,
            "LumizLauncher/Modules/GamingHub/Views/GamingHubView.xaml"));
        string code = File.ReadAllText(Path.Combine(root,
            "LumizLauncher/Modules/GamingHub/Views/GamingHubView.xaml.cs"));
        string settings = File.ReadAllText(Path.Combine(root,
            "LumizLauncher/UI/Settings/SettingsView.xaml.cs"));
        Assert.DoesNotContain("Content=\"Retirer\"", xaml);
        Assert.Contains("HeroPanel", xaml);
        Assert.Contains("TopActionsPanel", xaml);
        Assert.Contains("Games.Count > 0", code);
        Assert.Contains("INDEXER LES JAQUETTES", code);
        Assert.Contains("Retirer un jeu…", settings);
        Assert.Contains("AppDialog.Choose", settings);
        Assert.Contains("Développeur\", \"Laboratoire Lumiz\"", settings);
        string identity = File.ReadAllText(Path.Combine(root,
            "LumizLauncher/Core/Services/AppIdentity.cs"));
        Assert.DoesNotContain("PublisherName = \"\"", identity);
        Assert.Contains("PublisherName = \"Laboratoire Lumiz\"", identity);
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
