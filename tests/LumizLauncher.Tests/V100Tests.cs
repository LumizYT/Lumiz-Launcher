using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>v1.0 (Liam, 25/12) : retrait en Paramètres, manette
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
    public void Pin_PersistsAndSortsFirst_ThenUnpin()
    {
        Directory.CreateDirectory(_root);
        var library = new GameLibraryService(new LumizDatabase(
            Path.Combine(_root, "pin.db")));
        library.Load();
        var alpha = new GameEntry { Name = "Alpha", ExecutablePath = @"C:\Games\Alpha\Alpha.exe" };
        var zeta = new GameEntry { Name = "Zeta", ExecutablePath = @"C:\Games\Zeta\Zeta.exe" };
        Assert.True(library.AddGame(alpha));
        Assert.True(library.AddGame(zeta));
        Assert.Equal(true, library.TogglePinned(zeta.Id));
        Assert.Equal("📌 Épinglé", zeta.PinButtonText);
        Assert.Equal(new[] { "Zeta", "Alpha" },
            library.GamesForDisplay().Select(g => g.Name).ToArray());
        library.Load();
        Assert.True(library.Data.Games.Single(g => g.Name == "Zeta").IsPinned);
        Assert.Equal("Zeta", library.GamesForDisplay()[0].Name);
        Assert.Equal(false, library.TogglePinned(zeta.Id));
        library.Load();
        Assert.False(library.Data.Games.Single(g => g.Name == "Zeta").IsPinned);
    }

    [Fact]
    public void Plaquette_TitleGradientPinLaunch_NoPlayTime()
    {
        string root = FindRepoRoot();
        string xaml = File.ReadAllText(Path.Combine(root,
            "LumizLauncher/Modules/GamingHub/Views/GamingHubView.xaml"));
        string code = File.ReadAllText(Path.Combine(root,
            "LumizLauncher/Modules/GamingHub/Views/GamingHubView.xaml.cs"));
        Assert.Contains("PinButtonText", xaml);
        Assert.Contains("TogglePin_Click", xaml);
        Assert.Contains("📌 ÉPINGLÉ", xaml);
        Assert.Contains("LinearGradientBrush", xaml);
        Assert.Contains("Content=\"Lancer\"", xaml);
        Assert.DoesNotContain("Temps :", xaml);
        Assert.DoesNotContain("PlayTime", xaml);
        Assert.DoesNotContain("Dernière session", xaml);
        Assert.DoesNotContain("TrackPlayTime", code);
        Assert.Contains("GamesForDisplay()", code);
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
        // Bibliothèque vide : boutons en WrapPanel pleine colonne,
        // jamais coupés (photo Liam 25/12, bouton « IN » dépassant).
        Assert.Contains("HeroActionsPanel", xaml);
        Assert.Contains("MinHeight=\"352\"", xaml);
        Assert.DoesNotContain(" Height=\"352\"", xaml);
        Assert.Contains("private WrapPanel? _actionButtons;", code);
        Assert.Contains("_actionButtons = new WrapPanel", code);
        Assert.DoesNotContain("new StackPanel { Orientation = Orientation.Horizontal }", code);
        Assert.Contains("TextWrapping = TextWrapping.Wrap", code);
        Assert.Contains("_coverIndexButton.Visibility = hasGames", code);
        // Icône fiable : ApplicationIcon inconditionnel, fenêtre et
        // tray chargent la ressource embarquée, pas le cache Windows.
        Assert.True(File.Exists(Path.Combine(root,
            "LumizLauncher/Assets/Icône.ico")));
        string csproj = File.ReadAllText(Path.Combine(root,
            "LumizLauncher/LumizLauncher.csproj"));
        Assert.Contains("<ApplicationIcon>Assets\\Icône.ico</ApplicationIcon>", csproj);
        Assert.Contains("<Resource Include=\"Assets\\Icône.ico\" />", csproj);
        Assert.DoesNotContain("Exists(", csproj);
        string mainWindow = File.ReadAllText(Path.Combine(root,
            "LumizLauncher/MainWindow.xaml"));
        Assert.Contains("Icon=\"/Assets/Icône.ico\"", mainWindow);
        string tray = File.ReadAllText(Path.Combine(root,
            "LumizLauncher/Infrastructure/Windows/SystemTrayService.cs"));
        Assert.Contains("pack://application:,,,/Assets/Icône.ico", tray);
        string app = File.ReadAllText(Path.Combine(root,
            "LumizLauncher/App.xaml.cs"));
        Assert.Contains("SetCurrentProcessExplicitAppUserModelID", app);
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
