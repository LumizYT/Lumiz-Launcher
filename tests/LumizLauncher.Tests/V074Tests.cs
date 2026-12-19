using LumizLauncher.Core.Data;
using LumizLauncher.Core.Services;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v0.7.4, correction de cap demandée par Liam le 2026-12-19 :
/// la v0.7.3 avait supprimé les animations et forcé le rendu
/// logiciel, il refuse (« Pk t'enleve les animations »). Retour à
/// l'état visuel v0.7.2. Le vrai bug : sélectionner un autre
/// intervalle restait sur « toutes les 30 minutes », paramètre non
/// pris en compte. Le menu déroulant est remplacé par des boutons
/// d'options à clic direct (WatchIntervalSelector), l'affichage suit
/// la valeur relue en base après écriture.
/// </summary>
public sealed class V074Tests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v074-" + Guid.NewGuid().ToString("N"));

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

    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(
            Path.GetDirectoryName(typeof(V074Tests).Assembly.Location)!);
        while (dir is not null &&
               !Directory.Exists(Path.Combine(dir.FullName, "LumizLauncher")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "LumizLauncher");
    }

    private static string ReadSource(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { SourceRoot() }.Concat(parts).ToArray()));

    private sealed class FakeDiscovery : IGameDiscovery
    {
        public Task<IReadOnlyList<GameEntry>> DiscoverAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GameEntry>>(Array.Empty<GameEntry>());
    }

    private sealed class FakeRecognizer : IGameRecognizer
    {
        public bool IsConfigured => true;
        public Task<IReadOnlyList<(GameEntry, GameRecognitionResult)>> RecognizeAsync(
            IReadOnlyList<GameEntry> applications,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<(GameEntry, GameRecognitionResult)>>(
                Array.Empty<(GameEntry, GameRecognitionResult)>());
    }

    private sealed class FakeSink : IBackgroundNotificationSink
    {
        public bool Notify(string title, string message, string dedupeKey,
            bool showToast) => true;
    }

    // 1. Le bug de Liam : choisir 15 minutes

    [Fact]
    public void Choisir_15_minutes_affiche_15_pas_30()
    {
        var db = NewDatabase();
        Assert.Equal(30, WatchIntervalSelector.CurrentMinutes(db));

        // Le clic retourne la valeur relue en base : c'est elle qui
        // pilote le bouton actif et le texte d'état.
        int displayed = WatchIntervalSelector.Select(db, 15);
        Assert.Equal(15, displayed);
        Assert.Contains("toutes les 15 minutes",
            WatchIntervalSelector.StatusTextFor(displayed));
    }

    [Fact]
    public void Choix_persiste_relu_au_retour_sur_la_page_et_au_redemarrage()
    {
        var db = NewDatabase();
        WatchIntervalSelector.Select(db, 15);

        // Retour sur la page : la vue reconstruite relit la base.
        Assert.Equal(15, WatchIntervalSelector.CurrentMinutes(db));
        // Redémarrage : nouvelle instance sur le même dossier.
        var reopened = new LumizDatabase(_root);
        Assert.Equal(15, WatchIntervalSelector.CurrentMinutes(reopened));
    }

    [Fact]
    public void Chaque_option_choisie_est_affichee_persistee_et_appliquee()
    {
        var db = NewDatabase();
        var watch = new BackgroundGameWatchService(
            db, new FakeDiscovery(), new FakeRecognizer(), new FakeSink());

        foreach (var option in WatchIntervalSelector.Options)
        {
            int displayed = WatchIntervalSelector.Select(db, option.Minutes);
            Assert.Equal(option.Minutes, displayed);
            Assert.Equal(option.Minutes,
                WatchIntervalSelector.CurrentMinutes(new LumizDatabase(_root)));
            // Appliqué par la surveillance sans redémarrage.
            Assert.Equal(TimeSpan.FromMinutes(option.Minutes),
                watch.CurrentInterval);
        }
    }

    [Fact]
    public void Options_et_libelles_dans_l_ordre()
    {
        Assert.Equal(new[] { 15, 30, 60, 120 },
            WatchIntervalSelector.Options.Select(o => o.Minutes).ToArray());
        Assert.Equal("Toutes les 15 minutes", WatchIntervalSelector.LabelFor(15));
        Assert.Equal("Toutes les 30 minutes", WatchIntervalSelector.LabelFor(30));
        Assert.Equal("Toutes les 1 h", WatchIntervalSelector.LabelFor(60));
        Assert.Equal("Toutes les 2 h", WatchIntervalSelector.LabelFor(120));
        Assert.Equal("15 min", WatchIntervalSelector.ShortLabelFor(15));
        Assert.Equal("1 h", WatchIntervalSelector.ShortLabelFor(60));
    }

    [Fact]
    public void Selecteur_sans_menu_deroulant_clic_direct()
    {
        string settings = ReadSource("UI", "Settings", "SettingsView.xaml.cs");
        // Plus aucun ComboBox dans les Paramètres : le popup était le
        // chemin qui perdait le choix en conditions réelles.
        Assert.DoesNotContain("new ComboBox", settings);
        Assert.DoesNotContain(".SelectionChanged +=", settings);
        Assert.DoesNotContain(".DropDownClosed +=", settings);
        // Boutons d'options, clic direct, affichage depuis la valeur relue.
        Assert.Contains("WatchIntervalSelector.Options", settings);
        Assert.Contains("button.Click +=", settings);
        Assert.Contains("RefreshSelection(persisted);", settings);
    }

    // 2. Retour à l'état visuel v0.7.2 demandé par Liam

    [Fact]
    public void Animations_de_transition_restaurees()
    {
        string settings = ReadSource("UI", "Settings", "SettingsView.xaml.cs");
        string mainView = ReadSource("UI", "Views", "MainView.xaml.cs");
        // Fondu entrant + glissement, comme en v0.7.2.
        Assert.Contains("new DoubleAnimation(0, 1, NavigationDuration)", settings);
        Assert.Contains("new DoubleAnimation(10, 0, NavigationDuration)", settings);
        Assert.Contains("new DoubleAnimation(0, 1, NavigationDuration)", mainView);
        Assert.Contains("new DoubleAnimation(10, 0, NavigationDuration)", mainView);
    }

    [Fact]
    public void Aucun_rendu_logiciel_force()
    {
        string app = ReadSource("App.xaml.cs");
        Assert.DoesNotContain("SoftwareOnly", app);
        Assert.DoesNotContain("ProcessRenderMode", app);
    }

    [Fact]
    public void Effets_visuels_restaures_ombres_et_halos()
    {
        string theme = ReadSource("UI", "Themes", "LumizTheme.xaml");
        Assert.Contains("LumizGlow", theme);
        Assert.Contains("LumizSoftShadow", theme);
        Assert.Contains("LumizFocusGlow", theme);
        Assert.Contains("LumizFloatingShadow", theme);
        // Halo violet de la fenêtre principale, retiré en v0.7.3.
        string mainWindow = ReadSource("MainWindow.xaml");
        Assert.Contains("RadialGradientBrush", mainWindow);
    }

    [Fact]
    public void Correctif_anti_fantome_combobox_conserve()
    {
        // Neutre visuellement, conservé : le texte choisi n'est
        // dessiné qu'une fois, jamais en fantôme sous le champ.
        string theme = ReadSource("UI", "Themes", "LumizTheme.xaml");
        Assert.Contains("x:Name=\"SelectionContent\"", theme);
        Assert.Contains(
            "<Setter TargetName=\"SelectionContent\" Property=\"Visibility\" Value=\"Collapsed\"/>",
            theme);
        int editable = theme.IndexOf("PART_EditableTextBox", StringComparison.Ordinal);
        Assert.True(editable >= 0);
        string block = theme[editable..theme.IndexOf("/>", editable,
            StringComparison.Ordinal)];
        Assert.Contains("Visibility=\"Collapsed\"", block);
    }
}
