using System.Net;
using System.Text;
using System.Text.Json;
using LumizLauncher.Core.Services;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v0.9.0, chantier B core :
/// 1. Reset : cause racine = renommage du dossier de données depuis
///    le processus qui tient les verrous (jaquettes WPF, base, tâches
///    de fond). Correctif : marqueur + renommage au démarrage suivant.
/// 2. Plus aucune MessageBox Windows : dialogues propres violet-cyan.
/// 3. Deux saveurs compile-time Liam / Public.
/// 4. Nom d'affichage public par commande terminal.
/// 5. Bug report public : texte + version seulement, file locale,
///    rate-limit, endpoint HTTPS configurable sans IP privée.
/// Les tests compilent en saveur Liam (défaut) ; la saveur publique
/// est prouvée par les branches #if du source, le csproj conditionnel
/// et le build des deux saveurs (rapport de livraison).
/// </summary>
public sealed class V090Tests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "launcher-v090-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string DataDir => Path.Combine(_root, "Laboratoire Lumiz", "Lumiz Launcher");
    private string SecretsDir => Path.Combine(_root, "UserSecrets", "cles");

    private void SeedData()
    {
        Directory.CreateDirectory(Path.Combine(DataDir, "GamingHub", "Covers"));
        File.WriteAllText(Path.Combine(DataDir, "lumiz.db"), "base");
        File.WriteAllText(
            Path.Combine(DataDir, "GamingHub", "Covers", "jeu.jpg"), "img");
        Directory.CreateDirectory(SecretsDir);
        File.WriteAllText(Path.Combine(SecretsDir, "secrets.json"), "{}");
    }

    // ---- 1. Reset ----

    [Fact]
    public void Reset_marqueur_puis_renommage_au_demarrage_suivant()
    {
        SeedData();
        // Ancien processus : il tient un handle ouvert sur une
        // jaquette (comme WPF sous Windows) pendant la demande.
        using (var locked = new FileStream(
                   Path.Combine(DataDir, "GamingHub", "Covers", "jeu.jpg"),
                   FileMode.Open, FileAccess.Read, FileShare.None))
        {
            // La demande ne renomme rien : elle pose le marqueur à
            // côté des données, sans toucher au dossier verrouillé.
            string marker = AppResetService.RequestResetOnRestart(
                DataDir, new DateTime(2026, 12, 24, 10, 30, 0));
            Assert.True(File.Exists(marker));
            Assert.True(File.Exists(Path.Combine(DataDir, "lumiz.db")));
            Assert.Equal(
                Path.GetDirectoryName(DataDir),
                Path.GetDirectoryName(marker));
        }
        // Nouveau processus (ancien quitté, verrous libérés) :
        // renommage en sauvegarde datée, dossier neuf vide, marqueur
        // consommé, clés user secrets intactes.
        var result = AppResetService.ApplyPendingReset(
            DataDir, new DateTime(2026, 12, 24, 10, 31, 0));
        Assert.NotNull(result);
        Assert.NotNull(result!.BackupDirectory);
        Assert.Contains("sauvegarde avant réinitialisation du 2026-12-24 à 10h31",
            result.BackupDirectory);
        Assert.True(File.Exists(Path.Combine(result.BackupDirectory!, "lumiz.db")));
        Assert.True(Directory.Exists(DataDir));
        Assert.Empty(Directory.GetFileSystemEntries(DataDir));
        Assert.False(AppResetService.HasPendingReset(DataDir));
        Assert.True(File.Exists(Path.Combine(SecretsDir, "secrets.json")));
        // Aucun marqueur : rien à appliquer, pas de boucle.
        Assert.Null(AppResetService.ApplyPendingReset(DataDir));
    }

    [Fact]
    public void Reset_sans_donnees_et_sauvegardes_jamais_ecrasees()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DataDir)!);
        AppResetService.RequestResetOnRestart(DataDir);
        var first = AppResetService.ApplyPendingReset(
            DataDir, new DateTime(2026, 12, 24, 11, 0, 0));
        Assert.NotNull(first);
        Assert.Null(first!.BackupDirectory);
        File.WriteAllText(Path.Combine(DataDir, "lumiz.db"), "v2");
        AppResetService.RequestResetOnRestart(DataDir);
        var second = AppResetService.ApplyPendingReset(
            DataDir, new DateTime(2026, 12, 24, 11, 0, 0));
        Assert.NotNull(second!.BackupDirectory);
        AppResetService.RequestResetOnRestart(DataDir);
        File.WriteAllText(Path.Combine(DataDir, "lumiz.db"), "v3");
        var third = AppResetService.ApplyPendingReset(
            DataDir, new DateTime(2026, 12, 24, 11, 0, 0));
        Assert.NotEqual(second.BackupDirectory, third!.BackupDirectory);
        Assert.True(File.Exists(Path.Combine(second.BackupDirectory!, "lumiz.db")));
    }

    [Fact]
    public void Reset_cause_verrous_documentee_et_aucun_renommage_en_cours()
    {
        string app = ReadRepo("LumizLauncher", "App.xaml.cs");
        Assert.Contains("RequestResetOnRestart", app);
        Assert.Contains("ApplyPendingReset", app);
        Assert.DoesNotContain("AppResetService.TryReset", app);
        Assert.True(
            app.IndexOf("ApplyPendingReset", StringComparison.Ordinal) <
            app.IndexOf("MainWindow = new MainWindow()", StringComparison.Ordinal),
            "Renommage avant fenêtre/base/tray/scan.");
        string service = ReadRepo("LumizLauncher", "Core", "Services",
            "AppResetService.cs");
        Assert.Contains("jaquettes WPF", service);
        Assert.Contains("ApiCredentialsStore.FileName", service); // clés DPAPI conservées v0.9.8
    }

    // ---- 2. Dialogues propres ----

    [Fact]
    public void Aucune_messagebox_windows_dialogues_propres_partout()
    {
        string appRoot = Path.Combine(FindRepoRoot(), "LumizLauncher");
        foreach (string file in Directory.EnumerateFiles(
                     appRoot, "*.cs", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            // Hors commentaires : aucun appel MessageBox.
            foreach (string line in text.Split('\n'))
            {
                if (line.TrimStart().StartsWith("///")) continue;
                Assert.DoesNotContain("MessageBox.", line);
            }
        }
        string dialog = ReadRepo("LumizLauncher", "UI", "Dialogs", "AppDialog.cs");
        Assert.Contains("LumizAccentGradient", dialog);
        Assert.Contains("LumizPrimaryButtonStyle", dialog);
        Assert.Contains("LumizDangerButtonStyle", dialog);
        Assert.Contains("DoubleAnimation", dialog); // animations conservées
        // Sélecteurs fichiers natifs conservés.
        string settings = ReadRepo("LumizLauncher", "UI", "Settings",
            "SettingsView.xaml.cs");
        Assert.Contains("OpenFileDialog", settings);
        Assert.Contains("OpenFolderDialog", settings);
    }

    // ---- 3. Saveurs ----

    [Fact]
    public void Saveur_liam_par_defaut_identite_inchangee()
    {
        Assert.False(AppIdentity.IsPublicFlavor);
        Assert.Equal("Lumiz Launcher", AppIdentity.DefaultDisplayName);
        Assert.Equal("Laboratoire Lumiz", AppIdentity.PublisherName);
        Assert.False(AppIdentity.BugReportEnabled);
        Assert.False(AppIdentity.DisplayNameCustomizable);
        Assert.Equal(
            Path.Combine("C:", "Local", "Laboratoire Lumiz", "Lumiz Launcher"),
            AppIdentity.DataDirectory(Path.Combine("C:", "Local")));
        Assert.Equal("lumiz.db", AppIdentity.DatabaseFileName);
    }

    [Fact]
    public void Saveurs_compile_time_csproj_et_branches()
    {
        string csproj = ReadRepo("LumizLauncher", "LumizLauncher.csproj");
        Assert.Contains("LauncherFlavor", csproj);
        Assert.Contains("PUBLIC_LAUNCHER", csproj);
        Assert.Contains("LIAM_LAUNCHER", csproj);
        Assert.Contains("<AssemblyName>Launcher</AssemblyName>", csproj);
        Assert.Contains("<AssemblyName>LumizLauncher</AssemblyName>", csproj);
        Assert.Contains("<Version>10.0.0</Version>", csproj);
        // Secrets distincts par saveur.
        Assert.Contains("971992a4-7e6a-44c4-b568-7336591d5983", csproj);
        Assert.Contains("29da673b-0b05-46ca-896d-05aa1aa58d1a", csproj);

        string identity = ReadRepo("LumizLauncher", "Core", "Services",
            "AppIdentity.cs");
        string publicBranch = identity[
            identity.IndexOf("#if PUBLIC_LAUNCHER", StringComparison.Ordinal)..
            identity.IndexOf("#else", StringComparison.Ordinal)];
        // v10.0 : seule trace Lumiz publique = développeur Laboratoire Lumiz.
        Assert.Contains("PublisherName = \"Laboratoire Lumiz\"", publicBranch);
        Assert.DoesNotContain("Lumiz Launcher", publicBranch);
        Assert.Contains("\"Launcher\"", publicBranch);
        Assert.Contains("BugReportEnabled = true", publicBranch);

        // Bouton bug : code sous #if PUBLIC_LAUNCHER uniquement.
        string settings = ReadRepo("LumizLauncher", "UI", "Settings",
            "SettingsView.xaml.cs");
        int bugSection = settings.IndexOf(
            "private void AddBugReportSection", StringComparison.Ordinal);
        Assert.True(bugSection > 0);
        Assert.Contains("#if PUBLIC_LAUNCHER",
            settings[..bugSection]);
        string bugWindow = ReadRepo("LumizLauncher", "UI", "Dialogs",
            "BugReportWindow.cs");
        Assert.StartsWith("#if PUBLIC_LAUNCHER", bugWindow.TrimStart());
    }

    [Fact]
    public void Aucun_texte_visible_lumiz_hors_branches_liam()
    {
        // Les littéraux visibles Lumiz ne vivent que dans des
        // branches #else (saveur Liam) ou des constantes Liam.
        string appRoot = Path.Combine(FindRepoRoot(), "LumizLauncher");
        foreach (string file in Directory.EnumerateFiles(
                     appRoot, "*.xaml", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("Text=\"LUMIZ", text);
            Assert.DoesNotContain("Text=\"Lumiz", text);
            Assert.DoesNotContain("Title=\"Lumiz", text);
            Assert.DoesNotContain("LABORATOIRE LUMIZ\"", text);
        }
    }

    // ---- 4. Nom d'affichage ----

    [Fact]
    public void Nom_affichage_validation_persistance_reset()
    {
        string dir = Path.Combine(_root, "Launcher");
        Assert.Equal("Lumiz Launcher", DisplayNameService.Load(
            Path.Combine(_root, "absent")));
        string saved = DisplayNameService.Save(dir, "  Mon   Espace  ");
        Assert.Equal("Mon Espace", saved);
        Assert.Equal("Mon Espace", DisplayNameService.Load(dir));
        DisplayNameService.Reset(dir);
        Assert.Equal("Lumiz Launcher", DisplayNameService.Load(dir));
        // Invalides : vide, trop long, caractère interdit, symboles seuls.
        Assert.Null(DisplayNameService.TryNormalize("", out _));
        Assert.Null(DisplayNameService.TryNormalize(
            new string('a', 41), out _));
        Assert.Null(DisplayNameService.TryNormalize("a/b", out _));
        Assert.Null(DisplayNameService.TryNormalize("!!!", out _));
        Assert.Equal("Café 2", DisplayNameService.TryNormalize("Café 2", out _));
    }

    [Fact]
    public void Nom_affichage_commande_terminal_parse()
    {
        var set = DisplayNameService.Parse(
            ["--set-display-name", "Mon Nom"]);
        Assert.Equal(DisplayNameService.CliAction.Set, set.Action);
        Assert.Equal("Mon Nom", set.Name);
        Assert.Equal(DisplayNameService.CliAction.Reset,
            DisplayNameService.Parse(["--reset-display-name"]).Action);
        Assert.Equal(DisplayNameService.CliAction.Get,
            DisplayNameService.Parse(["--get-display-name"]).Action);
        Assert.Equal(DisplayNameService.CliAction.Invalid,
            DisplayNameService.Parse(["--set-display-name"]).Action);
        Assert.Equal(DisplayNameService.CliAction.Invalid,
            DisplayNameService.Parse(["--set-display-name", "a/b"]).Action);
        Assert.Equal(DisplayNameService.CliAction.None,
            DisplayNameService.Parse(["--background"]).Action);
        // Placeholder public : branche #if du service.
        string service = ReadRepo("LumizLauncher", "Core", "Services",
            "DisplayNameService.cs");
        Assert.Contains("Rechercher dans {displayName}", service);
        Assert.Contains("Launcher.exe --set-display-name", service);
    }

    // ---- 5. Bug report ----

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<(string Url, string Body)> Requests { get; } = [];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.Created;
        public bool Throw { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Throw) throw new HttpRequestException("hors ligne simulé");
            string body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.RequestUri!.ToString(), body));
            return new HttpResponseMessage(Status)
            {
                Content = new StringContent("{}", Encoding.UTF8,
                    "application/json")
            };
        }
    }

    private BugReportService NewBugService(
        RecordingHandler handler, Func<DateTimeOffset>? clock = null) =>
        new(Path.Combine(_root, "Launcher"), "0.9.0", handler, clock);

    [Fact]
    public void Bug_report_payload_minimal_sans_info_perso()
    {
        var service = NewBugService(new RecordingHandler());
        var payload = service.BuildPayload("  Le bouton X ne répond pas.  ");
        string json = BugReportService.SerializePayload(payload);
        using var doc = JsonDocument.Parse(json);
        var keys = doc.RootElement.EnumerateObject()
            .Select(p => p.Name).OrderBy(k => k).ToArray();
        Assert.Equal(
            ["appVersion", "flavor", "message", "reportId",
             "schemaVersion", "submittedAtUtc"], keys);
        Assert.Equal("0.9.0", doc.RootElement.GetProperty("appVersion").GetString());
        Assert.Equal("Le bouton X ne répond pas.",
            doc.RootElement.GetProperty("message").GetString());
        Assert.DoesNotContain(Environment.MachineName, json);
        Assert.DoesNotContain(Environment.UserName, json);
        Assert.DoesNotContain(_root, json);
    }

    [Fact]
    public async Task Bug_report_envoi_https_et_file_videe()
    {
        var handler = new RecordingHandler();
        var service = NewBugService(handler);
        var result = await service.SubmitAsync("Crash au scan",
            "https://rapports.example.fr/launcher/bug-reports");
        Assert.Equal(BugReportOutcome.Sent, result.Outcome);
        Assert.Single(handler.Requests);
        Assert.StartsWith("https://", handler.Requests[0].Url);
        Assert.Equal(0, service.QueuedCount);
    }

    [Fact]
    public async Task Bug_report_hors_ligne_file_locale_puis_flush()
    {
        var handler = new RecordingHandler { Throw = true };
        var now = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        var service = NewBugService(handler, () => now);
        var result = await service.SubmitAsync("Bug hors ligne",
            "https://rapports.example.fr/launcher/bug-reports");
        Assert.Equal(BugReportOutcome.QueuedOffline, result.Outcome);
        Assert.Equal(1, service.QueuedCount);
        // Retour de connexion, minute suivante (rate-limit respecté) :
        handler.Throw = false;
        now = now.AddMinutes(2);
        int sent = await service.FlushQueueAsync(
            "https://rapports.example.fr/launcher/bug-reports");
        Assert.Equal(1, sent);
        Assert.Equal(0, service.QueuedCount);
    }

    [Fact]
    public async Task Bug_report_endpoint_reel_par_defaut_envoi_immediat()
    {
        // Régression v0.9.7 : le payload v0.9.5 contenait encore
        // example.invalid, donc aucun envoi malgré Funnel actif.
        var handler = new RecordingHandler();
        var service = NewBugService(handler);
        var result = await service.SubmitAsync("Bug serveur réel");
        Assert.Equal(BugReportOutcome.Sent, result.Outcome);
        Assert.Single(handler.Requests);
        Assert.Equal("https://serveurlumiz-1.tail8fd622.ts.net:8443/launcher/bug-reports", handler.Requests[0].Url);
        Assert.Equal(0, service.QueuedCount);
        Assert.Equal(BugReportService.DefaultEndpoint,
            service.ResolveEndpoint());
        Assert.Equal(BugReportService.DefaultEndpoint,
            service.ResolveEndpoint(
                "https://example.invalid/launcher/bug-reports"));
    }

    [Fact]
    public async Task Bug_report_file_existante_reessayee_au_demarrage()
    {
        var handler = new RecordingHandler { Throw = true };
        var now = new DateTimeOffset(2026, 12, 24, 17, 13, 0,
            TimeSpan.Zero);
        var service = NewBugService(handler, () => now);
        var queued = await service.SubmitAsync("Rapport déjà en file");
        Assert.Equal(BugReportOutcome.QueuedOffline, queued.Outcome);
        Assert.Contains("Pas de connexion", queued.UserMessage);
        Assert.Equal(1, service.QueuedCount);

        // Nouveau démarrage simulé : même dossier, connexion revenue,
        // aucun endpoint passé explicitement (défaut réel intégré).
        handler.Throw = false;
        now = now.AddMinutes(2);
        var restarted = NewBugService(handler, () => now);
        Assert.Equal(1, await restarted.FlushQueueAsync());
        Assert.Equal("https://serveurlumiz-1.tail8fd622.ts.net:8443/launcher/bug-reports", handler.Requests.Single().Url);
        Assert.Equal(0, restarted.QueuedCount);
    }

    [Fact]
    public async Task Bug_report_erreur_serveur_message_sans_connexion()
    {
        var handler = new RecordingHandler
        {
            Status = HttpStatusCode.InternalServerError
        };
        var service = NewBugService(handler);
        var result = await service.SubmitAsync("Bug refusé serveur");
        Assert.Equal(BugReportOutcome.QueuedServerError, result.Outcome);
        Assert.DoesNotContain("Pas de connexion", result.UserMessage);
        Assert.Contains("serveur de rapports", result.UserMessage);
        Assert.Equal(1, service.QueuedCount);
    }

    [Fact]
    public void Bug_report_endpoint_https_sans_ip_privee_ni_secret()
    {
        Assert.True(BugReportService.TryValidateEndpoint(
            "https://rapports.example.fr/launcher/bug-reports", out _));
        Assert.False(BugReportService.TryValidateEndpoint(
            "http://rapports.example.fr/bug", out _));
        Assert.False(BugReportService.TryValidateEndpoint(
            "https://192.168.1.10/bug", out _));
        Assert.False(BugReportService.TryValidateEndpoint(
            "https://10.0.0.5/bug", out _));
        Assert.False(BugReportService.TryValidateEndpoint(
            "https://172.16.0.9/bug", out _));
        Assert.False(BugReportService.TryValidateEndpoint(
            "https://127.0.0.1/bug", out _));
        Assert.False(BugReportService.TryValidateEndpoint(
            "https://user:secret@rapports.example.fr/bug", out _));
        Assert.False(BugReportService.TryValidateEndpoint(
            "https://serveur.local/bug", out _));
        // Dev serveur local uniquement.
        Assert.True(BugReportService.TryValidateEndpoint(
            "http://localhost:8080/launcher/bug-reports", out _));
    }

    [Fact]
    public async Task Bug_report_rate_limit_client()
    {
        var handler = new RecordingHandler();
        var now = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        var service = NewBugService(handler, () => now);
        const string endpoint = "https://rapports.example.fr/launcher/bug-reports";
        Assert.Equal(BugReportOutcome.Sent,
            (await service.SubmitAsync("un", endpoint)).Outcome);
        // Deuxième envoi dans la minute : conservé en file, pas envoyé.
        var second = await service.SubmitAsync("deux", endpoint);
        Assert.Equal(BugReportOutcome.RateLimited, second.Outcome);
        Assert.Single(handler.Requests);
        Assert.Equal(1, service.QueuedCount);
    }

    [Fact]
    public void Bug_report_contrat_documente()
    {
        string contract = ReadRepo("docs", "bug-report-contract.md");
        Assert.Contains("schemaVersion", contract);
        Assert.Contains("reportId", contract);
        Assert.Contains("Idempotency-Key", contract);
        Assert.Contains("429", contract);
        Assert.DoesNotContain("192.168.", contract);
    }

    [Fact]
    public void Integration_versions_090_et_dialogues_installer()
    {
        // Intégration finale v0.9.0 : application, désinstallateur
        // privé, installateur public et désinstallateur public
        // partagent la même version.
        foreach (string[] parts in new[]
                 {
                     new[] { "LumizLauncher", "LumizLauncher.csproj" },
                     new[] { "LumizLauncher.Uninstall", "LumizLauncher.Uninstall.csproj" },
                     new[] { "installer", "InstallLauncher", "InstallLauncher.csproj" },
                     new[] { "installer", "UninstallLauncher", "UninstallLauncher.csproj" },
                 })
        {
            string csproj = ReadRepo(parts);
            Assert.Contains("<Version>10.0.0</Version>", csproj);
            Assert.Contains("<AssemblyVersion>10.0.0.0</AssemblyVersion>", csproj);
            Assert.Contains("<FileVersion>10.0.0.0</FileVersion>", csproj);
        }

        // Aucune boîte système Windows dans l'installateur ni le
        // désinstallateur public : dialogue propre partagé.
        string installerRoot = Path.Combine(FindRepoRoot(), "installer");
        foreach (string file in Directory.EnumerateFiles(
                     installerRoot, "*.cs", SearchOption.AllDirectories))
        {
            foreach (string line in File.ReadAllLines(file))
            {
                if (line.TrimStart().StartsWith("///")) continue;
                Assert.DoesNotContain("MessageBox.", line);
            }
        }
        string dialog = ReadRepo(
            "installer", "InstallLauncher", "Core", "LauncherDialog.cs");
        Assert.Contains("class LauncherDialog", dialog);
        string uninstallCsproj = ReadRepo(
            "installer", "UninstallLauncher", "UninstallLauncher.csproj");
        Assert.Contains("LauncherDialog.cs", uninstallCsproj);
        Assert.Contains("uninstaller.ico", uninstallCsproj);

        // README public : installation, nom d'affichage, bug sans
        // info personnelle, désinstallation, endpoint réel.
        string readme = ReadRepo("README.md");
        Assert.Contains("Install Launcher", readme);
        Assert.Contains("%LocalAppData%\\Programs\\Launcher", readme);
        Assert.Contains("--set-display-name", readme);
        Assert.Contains("Rechercher dans Mon Nom", readme);
        Assert.Contains("Signalez un bug", readme);
        Assert.Contains("Uninstall Launcher.exe", readme);
        Assert.Contains("https://serveurlumiz-1.tail8fd622.ts.net:8443/launcher/bug-reports", readme);
        Assert.Contains("0.9.0", readme);
    }

    private static string ReadRepo(params string[] parts) =>
        File.ReadAllText(Path.Combine([FindRepoRoot(), .. parts]));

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
