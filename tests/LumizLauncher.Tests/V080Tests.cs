using System.Text;
using LumizLauncher.Core.Services;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v0.8.0, demandes de Liam le 2026-12-21 : instance unique (bug du
/// 2026-12-20, un icône tray par lancement) et désinstallateur propre
/// autonome, SANS intégration registre « Programmes et
/// fonctionnalités » pour l'instant (elle viendra seulement quand
/// Liam validera l'app terminée à 100 %).
/// </summary>
public sealed class V080Tests
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v080-" + Guid.NewGuid().ToString("N"));

    private string InstallDir => Path.Combine(_root, "install");
    private string DataDir => Path.Combine(_root, "donnees", "Lumiz Launcher");
    private string SecretsDir => Path.Combine(_root, "secrets");
    private string DesktopDir => Path.Combine(_root, "Bureau");
    private string StartMenuDir => Path.Combine(_root, "MenuDemarrer");

    private UninstallPaths Paths() => new(
        InstallDir, DataDir, SecretsDir, DesktopDir, StartMenuDir);

    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(
            Path.GetDirectoryName(typeof(V080Tests).Assembly.Location)!);
        while (dir is not null &&
               !Directory.Exists(Path.Combine(dir.FullName, "LumizLauncher")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "LumizLauncher");
    }

    private static string ReadSource(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { SourceRoot() }.Concat(parts).ToArray()));

    // 1. Instance unique : décisions de lancement

    [Fact]
    public void Premier_lancement_devient_instance_principale()
    {
        Assert.Equal(LaunchDecision.StartAsPrimary,
            SingleInstancePolicy.Decide(mutexAcquired: true,
                backgroundLaunch: false, handoverLaunch: false));
        // Démarrage avec Windows en premier : tray réduit, comme avant.
        Assert.Equal(LaunchDecision.StartAsPrimary,
            SingleInstancePolicy.Decide(mutexAcquired: true,
                backgroundLaunch: true, handoverLaunch: false));
    }

    [Fact]
    public void Second_lancement_signale_l_existant_et_quitte()
    {
        Assert.Equal(LaunchDecision.SignalExistingAndExit,
            SingleInstancePolicy.Decide(mutexAcquired: false,
                backgroundLaunch: false, handoverLaunch: false));
    }

    [Fact]
    public void Lancement_background_en_double_quitte_en_silence()
    {
        // Démarrage avec Windows alors que l'app tourne déjà : la
        // fenêtre existante ne doit surtout pas surgir.
        Assert.Equal(LaunchDecision.ExitSilently,
            SingleInstancePolicy.Decide(mutexAcquired: false,
                backgroundLaunch: true, handoverLaunch: false));
    }

    [Fact]
    public void Relance_apres_reinitialisation_attend_le_passage_de_relais()
    {
        Assert.Equal(LaunchDecision.WaitForHandover,
            SingleInstancePolicy.Decide(mutexAcquired: false,
                backgroundLaunch: false, handoverLaunch: true));
        Assert.True(SingleInstancePolicy.IsHandoverLaunch(
            [SingleInstancePolicy.HandoverArgument]));
        Assert.False(SingleInstancePolicy.IsHandoverLaunch(["--background"]));
        // La relance de réinitialisation porte l'argument, jamais --background.
        var info = AppResetService.BuildRestartStartInfo(
            Path.Combine(InstallDir, "LumizLauncher.exe"));
        Assert.Contains(SingleInstancePolicy.HandoverArgument, info.Arguments);
        Assert.DoesNotContain("--background", info.Arguments);
    }

    [Fact]
    public void Retour_au_premier_plan_selon_etat_fenetre()
    {
        Assert.Equal(ExistingWindowAction.ShowAndActivate,
            SingleInstancePolicy.DecideWindowAction(
                isVisible: false, isMinimized: false));
        Assert.Equal(ExistingWindowAction.RestoreAndActivate,
            SingleInstancePolicy.DecideWindowAction(
                isVisible: true, isMinimized: true));
        Assert.Equal(ExistingWindowAction.ActivateAndFlashIfNeeded,
            SingleInstancePolicy.DecideWindowAction(
                isVisible: true, isMinimized: false));
    }

    [Fact]
    public void Verrou_pris_avant_fenetre_tray_et_scan()
    {
        string app = ReadSource("App.xaml.cs");
        int acquire = app.IndexOf("SingleInstanceGuard.TryAcquire",
            StringComparison.Ordinal);
        Assert.True(acquire >= 0);
        // Un second lancement ne crée ni fenêtre, ni tray, ni scan :
        // le verrou est pris avant les trois, et la sortie du second
        // lancement précède aussi ces créations.
        Assert.True(acquire < app.IndexOf("new MainWindow()",
            StringComparison.Ordinal));
        Assert.True(acquire < app.IndexOf("new SystemTrayService()",
            StringComparison.Ordinal));
        Assert.True(acquire < app.IndexOf("StartBackgroundServices();",
            StringComparison.Ordinal));
        Assert.Contains("SignalExistingInstanceToShowWindow", app);
        Assert.Contains("StartListening", app);
    }

    [Fact]
    public void Quit_et_reinitialisation_liberent_le_verrou()
    {
        string app = ReadSource("App.xaml.cs");
        // OnExit (Quitter du tray) libère le mutex.
        string onExit = app[app.IndexOf("protected override void OnExit",
            StringComparison.Ordinal)..];
        Assert.Contains("_singleInstance?.Dispose()", onExit);
        // Réinitialisation : verrou libéré AVANT la relance, sinon la
        // nouvelle instance quitterait en croyant l'ancienne présente.
        string reset = app[app.IndexOf("public void ResetApplicationAndRestart()",
            StringComparison.Ordinal)..];
        Assert.True(reset.IndexOf("_singleInstance?.Dispose()",
                        StringComparison.Ordinal) <
                    reset.IndexOf("BuildRestartStartInfo",
                        StringComparison.Ordinal));
    }

    [Fact]
    public void Garde_instance_unique_mutex_evenements_et_flash()
    {
        string guard = ReadSource("Infrastructure", "Windows",
            "SingleInstanceGuard.cs");
        Assert.Contains("SingleInstancePolicy.MutexName", guard);
        Assert.Contains("AbandonedMutexException", guard);
        Assert.Contains("ReleaseMutex", guard);
        Assert.Contains("ShowWindowEventName", guard);
        Assert.Contains("QuitEventName", guard);
        Assert.Contains("FlashWindowEx", guard);
        Assert.Contains("BringMainWindowToFront", guard);
        // Le tray passe par le même chemin (état maximisé conservé).
        string tray = ReadSource("Infrastructure", "Windows",
            "SystemTrayService.cs");
        Assert.Contains("SingleInstanceGuard.BringMainWindowToFront()", tray);
        Assert.DoesNotContain("WindowState.Normal", tray);
    }

    // 2. Désinstallateur autonome : plan

    [Fact]
    public void Plan_garder_donnees_ne_touche_pas_aux_donnees()
    {
        string shortcut = Path.Combine(DesktopDir, "Lumiz Launcher.lnk");
        var steps = UninstallPlan.Build(Paths(), deleteData: false,
            [shortcut], [Path.Combine(_root, "donnees",
                "Lumiz Launcher (sauvegarde avant réinitialisation du 2026-12-21 à 19h02)")]);

        Assert.Equal(UninstallStepKind.StopRunningApp, steps[0].Kind);
        Assert.Contains(steps, s => s.Kind == UninstallStepKind.RemoveAutostart);
        Assert.Contains(steps, s => s.Kind == UninstallStepKind.RemoveShortcut
                                    && s.Path == shortcut);
        Assert.Equal(UninstallStepKind.RemoveInstallDirectory, steps[^1].Kind);
        // Données gardées : aucune étape ne vise données/sauvegardes/clés.
        Assert.DoesNotContain(steps,
            s => s.Kind == UninstallStepKind.RemoveDataDirectory);
        Assert.DoesNotContain(steps,
            s => s.Kind == UninstallStepKind.RemoveDataBackupDirectory);
        Assert.DoesNotContain(steps,
            s => s.Kind == UninstallStepKind.RemoveUserSecretsDirectory);
    }

    [Fact]
    public void Plan_supprimer_donnees_inclut_donnees_sauvegardes_et_cles()
    {
        string backup = Path.Combine(_root, "donnees",
            "Lumiz Launcher (sauvegarde avant réinitialisation du 2026-12-21 à 19h02)");
        string unrelated = Path.Combine(_root, "donnees", "Autre dossier");
        var steps = UninstallPlan.Build(Paths(), deleteData: true,
            [], [backup, unrelated]);

        Assert.Contains(steps, s => s.Kind == UninstallStepKind.RemoveDataDirectory
                                    && s.Path == DataDir);
        Assert.Contains(steps,
            s => s.Kind == UninstallStepKind.RemoveDataBackupDirectory
                 && s.Path == backup);
        // Un dossier quelconque à côté des données n'est jamais visé.
        Assert.DoesNotContain(steps, s => s.Path == unrelated);
        Assert.Contains(steps,
            s => s.Kind == UninstallStepKind.RemoveUserSecretsDirectory
                 && s.Path == SecretsDir);
    }

    [Fact]
    public void Plan_refuse_dossiers_dangereux()
    {
        // Racine d'un volume.
        Assert.Throws<ArgumentException>(() =>
            UninstallPlan.ValidateInstallDirectory(
                Path.GetPathRoot(_root)!, DataDir));
        // Installation confondue avec les données, ou parent des données.
        Assert.Throws<ArgumentException>(() =>
            UninstallPlan.ValidateInstallDirectory(DataDir, DataDir));
        Assert.Throws<ArgumentException>(() =>
            UninstallPlan.ValidateInstallDirectory(
                Path.GetDirectoryName(DataDir)!, DataDir));
        Assert.Throws<ArgumentException>(() =>
            UninstallPlan.ValidateInstallDirectory(
                InstallDir, Path.Combine(InstallDir, "donnees")));
    }

    [Fact]
    public void Raccourci_supprime_seulement_s_il_pointe_sur_nous()
    {
        string exe = @"C:\Lumiz\LumizLauncher.exe";
        byte[] ours = Encoding.Unicode.GetBytes("xxx" + exe + "yyy");
        byte[] foreign = Encoding.Unicode.GetBytes(@"C:\Autre\Programme.exe");
        Assert.True(UninstallPlan.ShortcutPointsToExecutable(ours, exe));
        Assert.False(UninstallPlan.ShortcutPointsToExecutable(foreign, exe));
        Assert.False(UninstallPlan.ShortcutPointsToExecutable([], exe));

        // Un raccourci d'un autre nom n'entre jamais dans le plan.
        var steps = UninstallPlan.Build(Paths(), deleteData: false,
            [Path.Combine(DesktopDir, "Mon jeu.lnk")], []);
        Assert.DoesNotContain(steps,
            s => s.Kind == UninstallStepKind.RemoveShortcut);
    }

    [Fact]
    public void Autostart_retire_seulement_si_il_pointe_sur_nous()
    {
        string install = Path.Combine(_root, "install");
        string ours = $"\"{Path.Combine(install, "LumizLauncher.exe")}\" --background";
        Assert.True(UninstallPlan.ShouldRemoveAutostartValue(ours, install));
        Assert.False(UninstallPlan.ShouldRemoveAutostartValue(
            "\"C:\\Autre\\LumizLauncher.exe\" --background", install));
        Assert.False(UninstallPlan.ShouldRemoveAutostartValue(null, install));
        Assert.False(UninstallPlan.ShouldRemoveAutostartValue("", install));
    }

    [Fact]
    public void Seuls_les_fichiers_connus_de_l_app_sont_supprimes()
    {
        Assert.True(UninstallPlan.IsKnownAppFile("LumizLauncher.exe"));
        Assert.True(UninstallPlan.IsKnownAppFile("LumizLauncher.Uninstall.exe"));
        Assert.True(UninstallPlan.IsKnownAppFile("Lumiz.cer"));
        Assert.False(UninstallPlan.IsKnownAppFile("Mon jeu.exe"));
        Assert.False(UninstallPlan.IsKnownAppFile("sauvegarde.zip"));
    }

    [Fact]
    public void Lancement_desinstallation_detecte()
    {
        Assert.True(UninstallPlan.IsUninstallLaunch(
            ["--uninstall"], "LumizLauncher.exe"));
        Assert.True(UninstallPlan.IsUninstallLaunch(
            [], "LumizLauncher.Uninstall.exe"));
        Assert.False(UninstallPlan.IsUninstallLaunch(
            [], "LumizLauncher.exe"));
        Assert.False(UninstallPlan.IsUninstallLaunch(
            ["--background"], "LumizLauncher.exe"));

        // Arguments de la copie temporaire : aller-retour complet.
        var staged = UninstallPlan.BuildStagedArguments(InstallDir, deleteData: true);
        Assert.True(UninstallPlan.IsStagedLaunch(staged));
        Assert.Equal(InstallDir, UninstallPlan.ParseInstallDirectory(staged));
        Assert.Equal(true, UninstallPlan.ParseDeleteDataChoice(staged));
        var stagedKeep = UninstallPlan.BuildStagedArguments(
            InstallDir, deleteData: false);
        Assert.Equal(false, UninstallPlan.ParseDeleteDataChoice(stagedKeep));
    }

    [Fact]
    public void Confirmation_francaise_claire_jeux_projets_intacts()
    {
        string message = UninstallPlan.BuildConfirmationMessage(
            Paths(), shortcutCount: 1, dataBackupCount: 2);
        Assert.Contains("Désinstaller Lumiz Launcher ?", message);
        Assert.Contains("Ne seront JAMAIS touchés : tes jeux et tes projets",
            message);
        Assert.Contains("Garder mes données", message);
        Assert.Contains("Supprimer mes données", message);
        Assert.Contains(DataDir, message);
        Assert.Contains(InstallDir, message);
    }

    [Fact]
    public void Desinstallateur_arret_propre_sans_tuer_le_processus()
    {
        string service = ReadSource("Infrastructure", "Windows",
            "UninstallService.cs");
        // Arrêt propre via l'événement d'instance unique, jamais de kill.
        Assert.Contains("SignalExistingInstanceToQuit", service);
        Assert.DoesNotContain(".Kill(", service);
        // Copie temporaire pour pouvoir supprimer le dossier d'origine.
        Assert.Contains("Path.GetTempPath()", service);
        Assert.Contains("BuildStagedArguments", service);
        // Seuls les fichiers connus de l'app sont supprimés.
        Assert.Contains("IsKnownAppFile", ReadSource("Core", "Services",
            "UninstallPlan.cs"));
        Assert.Contains("AppFileNames", service);
        // Bouton dans les Paramètres, confirmation dans le désinstallateur.
        string settings = ReadSource("UI", "Settings", "SettingsView.xaml.cs");
        Assert.Contains("Désinstaller {AppIdentity.DefaultDisplayName}", settings);
        Assert.Contains("UninstallPlan.UninstallerFileName", settings);
    }

    // 3. Aucune intégration registre Programmes et fonctionnalités

    [Fact]
    public void Aucune_ecriture_registre_uninstall()
    {
        // Décision de Liam : pas d'intégration « Programmes et
        // fonctionnalités » tant que l'app n'est pas validée à 100 %.
        // La clé registre Uninstall n'est lue qu'à un seul endroit
        // (découverte des applications installées, lecture seule) et
        // n'est écrite nulle part.
        var files = Directory.EnumerateFiles(SourceRoot(), "*.cs",
            SearchOption.AllDirectories).ToList();
        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            if (!text.Contains(@"CurrentVersion\Uninstall",
                    StringComparison.Ordinal))
                continue;
            Assert.EndsWith("ApplicationDiscoveryService.cs", file);
            Assert.DoesNotContain("CreateSubKey", text);
            Assert.DoesNotContain("SetValue", text);
            Assert.DoesNotContain("DeleteValue", text);
            Assert.DoesNotContain("DeleteSubKey", text);
            Assert.Contains("OpenSubKey", text);
        }
        // Le désinstallateur ne touche au registre que pour la clé Run.
        string service = ReadSource("Infrastructure", "Windows",
            "UninstallService.cs");
        Assert.Contains("AutostartCommand.RunKeyPath", service);
        Assert.DoesNotContain(@"CurrentVersion\Uninstall", service);
    }

    [Fact]
    public void Version_courante_081_partout()
    {
        string csproj = File.ReadAllText(
            Path.Combine(SourceRoot(), "LumizLauncher.csproj"));
        Assert.Contains("<Version>10.0.0</Version>", csproj);
        Assert.Contains("<AssemblyVersion>10.0.0.0</AssemblyVersion>", csproj);
        Assert.Contains("<FileVersion>10.0.0.0</FileVersion>", csproj);
    }
}
