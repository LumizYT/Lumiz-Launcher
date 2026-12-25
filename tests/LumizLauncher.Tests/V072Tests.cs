using LumizLauncher.Core.Data;
using LumizLauncher.Core.Services;
using LumizLauncher.Modules.Notes.Models;
using LumizLauncher.Modules.ProjectManager.Models;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v0.7.2 : bouton « Réinitialiser l'app » demandé par Liam (confirmation,
/// renommage daté sans perte, redémarrage à neuf, clés user secrets
/// intactes), plus deux retours de sa vidéo : menus déroulants/cases à
/// cocher qui clignotent et se superposent, et intervalle de vérification
/// choisi à 15 minutes qui restait affiché 30.
/// </summary>
public class V072Tests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v072-" + Guid.NewGuid().ToString("N"));

    private string DataDirectory => Path.Combine(
        _root, "Laboratoire Lumiz", "Lumiz Launcher");

    // Simule l'emplacement des user secrets : hors du dossier de données.
    private string SecretsDirectory => Path.Combine(_root, "UserSecrets", "971992a4");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private LumizDatabase SeedExistingData()
    {
        Directory.CreateDirectory(DataDirectory);
        var db = new LumizDatabase(DataDirectory);
        db.Initialize();
        db.SaveProjects(new[]
        {
            new ProjectEntry { Name = "Projet à conserver en sauvegarde" }
        });
        db.SaveNotes(new[]
        {
            new NoteEntry { Title = "Note", Content = "Contenu" }
        });
        BackgroundPreferences.MarkFirstGameScanCompleted(db);
        BackgroundPreferences.SetWatchIntervalMinutes(db, 15);
        Directory.CreateDirectory(Path.Combine(DataDirectory, "GamingHub", "Covers"));
        File.WriteAllText(
            Path.Combine(DataDirectory, "GamingHub", "Covers", "jaquette.txt"),
            "jaquette");
        Directory.CreateDirectory(SecretsDirectory);
        File.WriteAllText(
            Path.Combine(SecretsDirectory, "secrets.json"),
            "{\"SteamGridDb\":{\"ApiKey\":\"simulee\"}}");
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return db;
    }

    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(
            Path.GetDirectoryName(typeof(V072Tests).Assembly.Location)!);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "LumizLauncher")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "LumizLauncher");
    }

    private static string ReadSource(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { SourceRoot() }.Concat(parts).ToArray()));

    // 1. Réinitialisation : confirmation

    [Fact]
    public void Sans_confirmation_rien_n_est_touche()
    {
        SeedExistingData();
        bool locksReleased = false;

        var result = AppResetService.TryReset(
            userConfirmed: false, DataDirectory,
            releaseLocks: () => locksReleased = true);

        Assert.Null(result);
        Assert.False(locksReleased);
        Assert.True(File.Exists(Path.Combine(DataDirectory, "lumiz.db")));
        Assert.Single(Directory.GetDirectories(
            Path.Combine(_root, "Laboratoire Lumiz")));
    }

    [Fact]
    public void Confirmation_explique_zero_sauvegarde_et_cles_intactes()
    {
        string message = AppResetService.BuildConfirmationMessage(
            DataDirectory, new DateTime(2026, 12, 19, 17, 30, 0));

        Assert.Contains("jeux, projets, notes et réglages repartent à zéro",
            message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("premier enregistrement des jeux sera à refaire", message);
        Assert.Contains("Rien n'est supprimé définitivement", message);
        Assert.Contains("sauvegarde avant réinitialisation du 2026-12-19 à 17h30",
            message);
        Assert.Contains("clés IGDB et SteamGridDB", message);
        Assert.Contains("restent intactes", message);
    }

    // 2. Réinitialisation : renommage daté sans perte

    [Fact]
    public void Reset_renomme_en_sauvegarde_datee_sans_perte()
    {
        SeedExistingData();
        var now = new DateTime(2026, 12, 19, 17, 30, 0);

        var result = AppResetService.TryReset(
            userConfirmed: true, DataDirectory, now,
            releaseLocks: Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools);

        Assert.NotNull(result);
        Assert.Equal(DataDirectory, result!.DataDirectory);
        Assert.NotNull(result.BackupDirectory);
        Assert.Contains(
            "Lumiz Launcher (sauvegarde avant réinitialisation du 2026-12-19 à 17h30)",
            result.BackupDirectory);
        // Anciennes données intégralement conservées dans la sauvegarde.
        Assert.True(File.Exists(Path.Combine(result.BackupDirectory!, "lumiz.db")));
        Assert.Equal("jaquette", File.ReadAllText(Path.Combine(
            result.BackupDirectory!, "GamingHub", "Covers", "jaquette.txt")));
        // Nouveau dossier présent et vide.
        Assert.True(Directory.Exists(DataDirectory));
        Assert.Empty(Directory.EnumerateFileSystemEntries(DataDirectory));
    }

    [Fact]
    public void Reset_repete_n_ecrase_jamais_une_sauvegarde()
    {
        SeedExistingData();
        var now = new DateTime(2026, 12, 19, 17, 30, 0);
        var first = AppResetService.TryReset(true, DataDirectory, now);
        File.WriteAllText(Path.Combine(DataDirectory, "nouveau.txt"), "neuf");

        var second = AppResetService.TryReset(true, DataDirectory, now);

        Assert.NotNull(first!.BackupDirectory);
        Assert.NotNull(second!.BackupDirectory);
        Assert.NotEqual(first.BackupDirectory, second.BackupDirectory);
        Assert.EndsWith("(2)", second.BackupDirectory);
        Assert.True(File.Exists(Path.Combine(first.BackupDirectory!, "lumiz.db")));
        Assert.True(File.Exists(Path.Combine(second.BackupDirectory!, "nouveau.txt")));
    }

    [Fact]
    public void Reset_sans_donnees_existantes_cree_un_dossier_neuf()
    {
        var result = AppResetService.TryReset(true, DataDirectory);

        Assert.NotNull(result);
        Assert.Null(result!.BackupDirectory);
        Assert.True(Directory.Exists(DataDirectory));
        Assert.Empty(Directory.EnumerateFileSystemEntries(DataDirectory));
    }

    [Fact]
    public void Reset_refuse_une_racine_de_volume()
    {
        Assert.Throws<ArgumentException>(() =>
            AppResetService.TryReset(true, Path.GetPathRoot(_root)!));
    }

    // 3. Réinitialisation : redémarrage à neuf, secrets intacts

    [Fact]
    public void Apres_reset_la_base_repart_comme_neuve_et_les_secrets_sont_intacts()
    {
        SeedExistingData();

        var result = AppResetService.TryReset(
            true, DataDirectory, new DateTime(2026, 12, 19, 17, 30, 0),
            releaseLocks: Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools);
        Assert.NotNull(result);

        // Nouvelle instance sur le dossier recréé = premier lancement.
        var fresh = new LumizDatabase(DataDirectory);
        fresh.Initialize();
        Assert.Empty(fresh.LoadLibrary().Games);
        Assert.Empty(fresh.LoadProjects());
        Assert.Empty(fresh.LoadNotes());
        Assert.False(BackgroundPreferences.HasCompletedFirstGameScan(fresh));
        Assert.Equal(30, BackgroundPreferences.GetWatchIntervalMinutes(fresh));

        // Les user secrets, hors du dossier renommé, n'ont pas bougé.
        Assert.Contains("simulee", File.ReadAllText(
            Path.Combine(SecretsDirectory, "secrets.json")));
    }

    [Fact]
    public void Relance_meme_executable_fenetre_visible()
    {
        var info = AppResetService.BuildRestartStartInfo(
            Path.Combine(_root, "app", "LumizLauncher.exe"));

        Assert.EndsWith("LumizLauncher.exe", info.FileName);
        Assert.Equal(Path.Combine(_root, "app"), info.WorkingDirectory);
        Assert.True(info.UseShellExecute);
        Assert.DoesNotContain("--background", info.Arguments);
    }

    [Fact]
    public void Bouton_reset_dans_general_confirmation_defaut_non_et_sequence_verrous()
    {
        string settings = ReadSource("UI", "Settings", "SettingsView.xaml.cs");
        Assert.Contains("Réinitialiser l'app", settings);
        Assert.Contains("LumizDangerButtonStyle", settings);
        Assert.Contains("BuildConfirmationMessage", settings);
        Assert.Contains("AppDialog.Confirm", settings);
        Assert.DoesNotContain("MessageBox", settings);
        Assert.Contains("ResetApplicationAndRestart", settings);

        string app = ReadSource("App.xaml.cs");
        // v0.9.0 : plus de renommage dans le processus en cours
        // (verrous jaquettes/base/tâches de fond = cause de l'erreur).
        // Marqueur posé, relance, renommage au démarrage suivant
        // avant fenêtre/base/tray/scan.
        int stopWatch = app.IndexOf("StopAndWait", StringComparison.Ordinal);
        int request = app.IndexOf("RequestResetOnRestart", StringComparison.Ordinal);
        int disposeTray = app.IndexOf("_systemTray?.Dispose()", request, StringComparison.Ordinal);
        int restart = app.IndexOf("BuildRestartStartInfo", StringComparison.Ordinal);
        int apply = app.IndexOf("ApplyPendingReset", StringComparison.Ordinal);
        int mainWindow = app.IndexOf("MainWindow = new MainWindow()", StringComparison.Ordinal);
        Assert.True(stopWatch >= 0 && stopWatch < request,
            "La surveillance doit être arrêtée avant la demande de reset.");
        Assert.True(disposeTray > request && disposeTray < restart,
            "Le tray doit être fermé avant la relance, pas d'icône fantôme.");
        Assert.True(apply >= 0 && apply < mainWindow,
            "Le reset en attente doit être appliqué avant la fenêtre/base.");
        Assert.DoesNotContain("AppResetService.TryReset", app);
    }

    // 4. Intervalle : sélection persistée et relue

    [Fact]
    public void Intervalle_choisi_est_persiste_et_relu_a_chaque_valeur()
    {
        Directory.CreateDirectory(DataDirectory);
        var db = new LumizDatabase(DataDirectory);
        db.Initialize();
        Assert.Equal(30, BackgroundPreferences.GetWatchIntervalMinutes(db));

        foreach (int minutes in BackgroundPreferences.AllowedWatchIntervalMinutes)
        {
            BackgroundPreferences.SetWatchIntervalMinutes(db, minutes);
            // Relecture par une nouvelle instance, comme un réaffichage
            // de la page Paramètres : 15 doit rester 15, pas revenir à 30.
            var reread = new LumizDatabase(DataDirectory);
            Assert.Equal(minutes,
                BackgroundPreferences.GetWatchIntervalMinutes(reread));
        }
    }

    [Fact]
    public void Selecteur_intervalle_persiste_et_relit_la_valeur_enregistree()
    {
        // v0.7.4 : le menu déroulant ne prenait toujours pas le choix
        // en réel, remplacé par des boutons d'options à clic direct.
        // Le clic écrit et relit la valeur persistée, l'affichage suit
        // cette valeur relue. Voir V074Tests pour le comportement.
        string settings = ReadSource("UI", "Settings", "SettingsView.xaml.cs");
        Assert.Contains(
            "int persisted = WatchIntervalSelector.Select(database, minutes);",
            settings);
        Assert.Contains("RefreshSelection(persisted);", settings);
        Assert.Contains(
            "RefreshSelection(WatchIntervalSelector.CurrentMinutes(database));",
            settings);
        Assert.DoesNotContain("new ComboBox", settings);
    }

    // 5. Popups et transitions : plus de clignotement ni de traces

    [Fact]
    public void Popup_combobox_opaque_sans_animation_ni_ombre()
    {
        string theme = ReadSource("UI", "Themes", "LumizTheme.xaml");
        int popup = theme.IndexOf("PART_Popup", StringComparison.Ordinal);
        Assert.True(popup >= 0);
        string popupBlock = theme[popup..theme.IndexOf("</Popup>", popup, StringComparison.Ordinal)];
        Assert.Contains("PopupAnimation=\"None\"", popupBlock);
        Assert.DoesNotContain("PopupAnimation=\"Fade\"", popupBlock);
        Assert.DoesNotContain("Effect=", popupBlock);
        Assert.Contains("Background=\"{StaticResource LumizRaised}\"", popupBlock);
    }

    [Fact]
    public void Transitions_sans_fondu_sortant_et_horloges_retirees()
    {
        // Borné aux méthodes de navigation : le panneau contextuel de
        // MainView garde son propre fondu, sans rapport.
        foreach (var (source, method) in new[]
        {
            (ReadSource("UI", "Settings", "SettingsView.xaml.cs"),
                "private void NavigateCategory"),
            (ReadSource("UI", "Views", "MainView.xaml.cs"),
                "private void NavigateTo")
        })
        {
            int start = source.IndexOf(method, StringComparison.Ordinal);
            Assert.True(start >= 0, method);
            string body = source[start..Math.Min(source.Length, start + 3000)];
            // Plus d'enchaînement fondu sortant -> remplacement : c'est
            // lui qui laissait l'autre page en transparence.
            Assert.DoesNotContain("fadeOut", body);
            // Horloges retirées à la fin de la transition.
            Assert.Contains("BeginAnimation(UIElement.OpacityProperty, null)", body);
            Assert.Contains("_navigationGeneration", source);
        }
    }
}
