using System.Net;
using System.Text;
using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using LumizLauncher.Modules.GamingHub.Services.Metadata;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v0.9.7 : correctif lancement personnel (bug réel 2026-12-24,
/// « le launcher personnel ne se lance pas »). La v0.9.6 avait été
/// publiée sans IncludeNativeLibrariesForSelfExtract : les DLL
/// natives (e_sqlite3, D3DCompiler_47_cor3…) étaient à côté de
/// l'exe, absentes du zip personnel, crash silencieux au démarrage.
/// Propriétés publish verrouillées dans le csproj, garde packaging,
/// filet de sécurité démarrage (journal + dialogue propre).
/// </summary>
public sealed class V097Tests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v097-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        public int Calls;
        public required Func<HttpRequestMessage, HttpResponseMessage> Respond;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Respond(request));
        }
    }

    private static HttpResponseMessage Status(HttpStatusCode code) => new(code)
    {
        Content = new StringContent("{}", Encoding.UTF8, "application/json")
    };

    private static GameEntry App(string name) => new()
    {
        Name = name,
        ExecutablePath = $@"C:\Jeux\{name}\jeu.exe",
        InstallPath = $@"C:\Jeux\{name}"
    };

    private GameLibraryService NewLibrary()
    {
        Directory.CreateDirectory(_root);
        var db = new LumizDatabase(_root);
        db.Initialize();
        var library = new GameLibraryService(db);
        library.Load();
        return library;
    }

    [Fact]
    public void Publication_verrouillee_natives_embarquees_sans_trimming()
    {
        string csproj = ReadRepo("LumizLauncher", "LumizLauncher.csproj");
        Assert.Contains("<PublishSingleFile>true</PublishSingleFile>", csproj);
        Assert.Contains(
            "<IncludeNativeLibrariesForSelfExtract>true" +
            "</IncludeNativeLibrariesForSelfExtract>", csproj);
        Assert.Contains("<PublishTrimmed>false</PublishTrimmed>", csproj);
        Assert.DoesNotContain("<PublishTrimmed>true</PublishTrimmed>", csproj);
        Assert.Contains("<Version>10.0.0</Version>", csproj);
    }

    [Fact]
    public void Demarrage_echec_journalise_et_affiche_pas_silencieux()
    {
        string app = ReadRepo("LumizLauncher", "App.xaml.cs");
        Assert.Contains("DispatcherUnhandledException", app);
        Assert.Contains("startup-error.log", app);
        Assert.Contains("Le démarrage a échoué", app);
        // Le filet est posé avant la création de la fenêtre.
        Assert.True(
            app.IndexOf("DispatcherUnhandledException +=",
                StringComparison.Ordinal) <
            app.IndexOf("MainWindow = new MainWindow()",
                StringComparison.Ordinal));
    }

    [Fact]
    public void Packaging_refuse_sans_dll_natives()
    {
        string packaging = ReadRepo(
            "installer", "packaging", "package_payload.py");
        Assert.Contains("check_native_libraries", packaging);
        Assert.Contains("e_sqlite3.dll", packaging);
        Assert.Contains("D3DCompiler_47_cor3.dll", packaging);
        Assert.Contains("IncludeNativeLibrariesForSelfExtract", packaging);
    }

    [Fact]
    public async Task Igdb_cles_absentes_cause_exacte_candidats_conserves()
    {
        var recognition = new GameRecognitionService(
            new IgdbApiService(new IgdbOptions(null, null)));
        var apps = new[] { App("Minecraft"), App("Roblox") };
        var results = await recognition.RecognizeApplicationsAsync(apps);
        Assert.All(results, r =>
        {
            Assert.Equal(GameRecognitionDecision.Unavailable, r.Recognition.Decision);
            Assert.Equal(IgdbFailureKind.MissingKeys, r.Recognition.UnavailableKind);
        });

        var library = NewLibrary();
        var counters = GameScanService.ApplyResults(library, results, inspected: 2);
        Assert.Equal(2, counters.Unavailable);
        Assert.Equal(IgdbFailureKind.MissingKeys, counters.UnavailableKind);
        Assert.Contains("Clés IGDB absentes", counters.UnavailableHelp);
        // v0.9.8 : configuration intégrée Paramètres, plus de
        // commandes user-secrets à taper.
        Assert.Contains("Paramètres", counters.UnavailableHelp);
        Assert.Contains("Tester IGDB", counters.UnavailableHelp);
        Assert.Empty(library.Data.Decisions); // conservés, retry prochain scan
    }

    [Fact]
    public async Task Igdb_auth_refusee_court_circuit_un_seul_appel()
    {
        var handler = new StubHandler
        {
            Respond = _ => Status(HttpStatusCode.Unauthorized)
        };
        var recognition = new GameRecognitionService(new IgdbApiService(
            new IgdbOptions("fake-client-id-0001", "fake-client-secret-0001"), new HttpClient(handler)));
        var apps = new[] { App("Minecraft"), App("Roblox"), App("Stumble Guys") };
        var results = await recognition.RecognizeApplicationsAsync(apps);
        Assert.All(results, r =>
            Assert.Equal(
                IgdbFailureKind.TwitchTokenRejected, r.Recognition.UnavailableKind));
        // Plus 173 appels voués au même refus : un seul appel jeton.
        Assert.Equal(1, handler.Calls);
        Assert.Contains("Authentification Twitch refusée",
            IgdbApiService.HelpMessage(IgdbFailureKind.TwitchTokenRejected));
    }

    [Fact]
    public async Task Igdb_reseau_cause_reseau_pas_auth()
    {
        var handler = new StubHandler
        {
            Respond = _ => throw new HttpRequestException("DNS introuvable")
        };
        var igdb = new IgdbApiService(
            new IgdbOptions("fake-client-id-0001", "fake-client-secret-0001"), new HttpClient(handler));
        var ex = await Assert.ThrowsAsync<IgdbUnavailableException>(
            () => igdb.SearchGamesAsync("Minecraft"));
        Assert.Equal(IgdbFailureKind.Network, ex.Kind);
        Assert.Contains("Pas de connexion vers Twitch/IGDB",
            IgdbApiService.HelpMessage(IgdbFailureKind.Network));
    }

    [Theory]
    [InlineData(400, IgdbFailureKind.TwitchTokenRejected)]
    [InlineData(401, IgdbFailureKind.TwitchTokenRejected)]
    [InlineData(403, IgdbFailureKind.TwitchTokenRejected)]
    [InlineData(429, IgdbFailureKind.RateLimited)]
    [InlineData(500, IgdbFailureKind.ServerError)]
    [InlineData(503, IgdbFailureKind.ServerError)]
    public void Igdb_classification_http(int status, IgdbFailureKind expected) =>
        Assert.Equal(expected, IgdbApiService.ClassifyStatus(status));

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
