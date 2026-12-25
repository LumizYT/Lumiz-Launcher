using System.Net;
using System.Text;
using LumizLauncher.Core.Data;
using LumizLauncher.Core.Services;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services.Metadata;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v0.9.8 : configuration intégrée IGDB/SteamGridDB (bug réel
/// 24/12, authentification refusée dans les deux saveurs, 185
/// inspectées, 0 ajoutée, 173 candidats conservés). Nettoyage des
/// collages, stockage chiffré propre à chaque saveur, repli anciens
/// user secrets des deux coffres, causes exactes par étape,
/// cache négatif invalidé, aucun redémarrage.
/// </summary>
public sealed class V098Tests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v098-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    /// <summary>Protecteur factice réversible (tests Linux, pas DPAPI).</summary>
    private sealed class FakeProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plain) =>
            plain.Select(b => (byte)(b ^ 0x5A)).ToArray();
        public byte[] Unprotect(byte[] protectedBytes) => Protect(protectedBytes);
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

    private static HttpResponseMessage Json(HttpStatusCode code, string body) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private const string Id = "fake-client-id-0001";
    private const string Secret = "fake-client-secret-0001";
    private const string SgKey = "fake-steamgrid-key-0001";

    [Theory]
    [InlineData("  abcdefghij1234567890  ", "abcdefghij1234567890")]
    [InlineData("\"abcdefghij1234567890\"", "abcdefghij1234567890")]
    [InlineData("“abcdefghij1234567890”", "abcdefghij1234567890")]
    [InlineData("'abcdefghij1234567890'", "abcdefghij1234567890")]
    [InlineData("Igdb:ClientId = \"abcdefghij1234567890\"",
        "abcdefghij1234567890")]
    [InlineData("abcd efghij 1234567890", "abcdefghij1234567890")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    public void Nettoyage_collage(string raw, string? expected) =>
        Assert.Equal(expected, CredentialCleaner.Clean(raw));

    [Fact]
    public void Format_invalide_sans_reveler_la_valeur()
    {
        string? problem = CredentialCleaner.FormatProblem("Client ID", "zz9");
        Assert.NotNull(problem);
        Assert.DoesNotContain("zz9", problem);
        Assert.Null(CredentialCleaner.FormatProblem("Client ID", Id));
    }

    [Fact]
    public void Stockage_chiffre_aucun_secret_en_clair()
    {
        var store = new ApiCredentialsStore(
            _root, new FakeProtector(), () => ApiCredentials.Empty);
        store.Save(new ApiCredentials(
            " \"" + Id + "\" ", Secret, SgKey));
        string file = File.ReadAllText(store.FilePath);
        Assert.DoesNotContain(Id, file);
        Assert.DoesNotContain(Secret, file);
        Assert.DoesNotContain(SgKey, file);
        ApiCredentials loaded = store.Load();
        Assert.Equal(Id, loaded.IgdbClientId); // guillemets nettoyés
        Assert.Equal(Secret, loaded.IgdbClientSecret);
        Assert.Equal(SgKey, loaded.SteamGridDbApiKey);
    }

    [Fact]
    public void Repli_anciens_user_secrets_champ_par_champ()
    {
        var legacy = new ApiCredentials(Id, Secret, SgKey);
        var store = new ApiCredentialsStore(
            _root, new FakeProtector(), () => legacy);
        // Rien d'intégré : tout vient du repli.
        Assert.Equal(Id, store.Load().IgdbClientId);
        // Intégré partiel : il gagne, le reste vient du repli.
        store.Save(new ApiCredentials("nouveau-client-id-9999", null, null));
        ApiCredentials merged = store.Load();
        Assert.Equal("nouveau-client-id-9999", merged.IgdbClientId);
        Assert.Equal(Secret, merged.IgdbClientSecret);
        Assert.Equal(SgKey, merged.SteamGridDbApiKey);
    }

    [Fact]
    public void Anciens_coffres_les_deux_saveurs_lus()
    {
        string appData = Path.Combine(_root, "AppData");
        // Clés dans le coffre de l'AUTRE saveur seulement : retrouvées.
        string other = LegacyUserSecrets.VaultIdsInOrder[1];
        string path = LegacyUserSecrets.SecretsFilePath(appData, other);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path,
            "{\"Igdb\":{\"ClientId\":\"" + Id + "\"," +
            "\"ClientSecret\":\"" + Secret + "\"}," +
            "\"SteamGridDb:ApiKey\":\"" + SgKey + "\"}");
        ApiCredentials loaded = LegacyUserSecrets.Load(appData);
        Assert.Equal(Id, loaded.IgdbClientId);
        Assert.Equal(Secret, loaded.IgdbClientSecret);
        Assert.Equal(SgKey, loaded.SteamGridDbApiKey);
        Assert.Equal(2, LegacyUserSecrets.VaultIdsInOrder.Count);
        Assert.Contains("971992a4-7e6a-44c4-b568-7336591d5983",
            LegacyUserSecrets.VaultIdsInOrder);
        Assert.Contains("29da673b-0b05-46ca-896d-05aa1aa58d1a",
            LegacyUserSecrets.VaultIdsInOrder);
    }

    [Fact]
    public async Task Igdb_jeton_twitch_refuse_cause_etape_http()
    {
        var handler = new StubHandler
        {
            Respond = _ => Json(HttpStatusCode.BadRequest,
                "{\"status\":400,\"message\":\"invalid client\"}")
        };
        var igdb = new IgdbApiService(
            new IgdbOptions(Id, Secret), new HttpClient(handler));
        ApiTestResult result = await igdb.TestConnectionAsync();
        Assert.False(result.Success);
        Assert.Equal(400, result.HttpStatus);
        Assert.Contains("Twitch (jeton)", result.Message);
        Assert.Contains("invalid client", result.Message);
        Assert.DoesNotContain(Secret, result.Message);
        Assert.DoesNotContain(Id, result.Message);
    }

    [Fact]
    public async Task Igdb_api_refusee_apres_jeton_ok()
    {
        var handler = new StubHandler
        {
            Respond = request => request.RequestUri!.Host.Contains("twitch")
                ? Json(HttpStatusCode.OK,
                    "{\"access_token\":\"jeton-factice\",\"expires_in\":3600}")
                : Json(HttpStatusCode.Unauthorized,
                    "{\"message\":\"Invalid Client ID\"}")
        };
        var igdb = new IgdbApiService(
            new IgdbOptions(Id, Secret), new HttpClient(handler));
        var ex = await Assert.ThrowsAsync<IgdbUnavailableException>(
            () => igdb.SearchGamesAsync("Minecraft"));
        Assert.Equal(IgdbFailureKind.IgdbApiRejected, ex.Kind);
        Assert.Equal(401, ex.HttpStatus);
        Assert.Equal("IGDB (API)", ex.Stage);
    }

    [Fact]
    public async Task Igdb_400_api_parametres_pas_auth()
    {
        var handler = new StubHandler
        {
            Respond = request => request.RequestUri!.Host.Contains("twitch")
                ? Json(HttpStatusCode.OK,
                    "{\"access_token\":\"jeton-factice\",\"expires_in\":3600}")
                : Json(HttpStatusCode.BadRequest,
                    "{\"message\":\"Syntax Error\"}")
        };
        var igdb = new IgdbApiService(
            new IgdbOptions(Id, Secret), new HttpClient(handler));
        var ex = await Assert.ThrowsAsync<IgdbUnavailableException>(
            () => igdb.SearchGamesAsync("Minecraft"));
        Assert.Equal(IgdbFailureKind.BadRequest, ex.Kind);
        Assert.Contains("pas un refus d'authentification",
            IgdbApiService.HelpMessage(IgdbFailureKind.BadRequest));
        Assert.Equal(IgdbFailureKind.BadRequest,
            IgdbApiService.ClassifyStatus(400, tokenEndpoint: false));
        Assert.Equal(IgdbFailureKind.TwitchTokenRejected,
            IgdbApiService.ClassifyStatus(400, tokenEndpoint: true));
    }

    [Fact]
    public async Task Igdb_format_invalide_aucun_appel_reseau()
    {
        var handler = new StubHandler
        {
            Respond = _ => Json(HttpStatusCode.OK, "[]")
        };
        var igdb = new IgdbApiService(
            new IgdbOptions("zz9", Secret), new HttpClient(handler));
        ApiTestResult result = await igdb.TestConnectionAsync();
        Assert.False(result.Success);
        Assert.Equal(0, handler.Calls);
        var ex = await Assert.ThrowsAsync<IgdbUnavailableException>(
            () => igdb.SearchGamesAsync("Minecraft"));
        Assert.Equal(IgdbFailureKind.InvalidFormat, ex.Kind);
    }

    [Fact]
    public async Task Igdb_test_ok_invalide_cache_negatif()
    {
        Directory.CreateDirectory(_root);
        var db = new LumizDatabase(_root);
        db.Initialize();
        var cache = new DatabaseMetadataCache(db);
        cache.Set("igdb", "search:v084:minecraft", "[]", TimeSpan.FromDays(30));
        cache.Set("igdb", "search:v084:roblox",
            "[{\"id\":1,\"name\":\"Roblox\"}]", TimeSpan.FromDays(30));
        var handler = new StubHandler
        {
            Respond = request => request.RequestUri!.Host.Contains("twitch")
                ? Json(HttpStatusCode.OK,
                    "{\"access_token\":\"jeton-factice\",\"expires_in\":3600}")
                : Json(HttpStatusCode.OK, "[{\"id\":1942,\"name\":\"Minecraft\"}]")
        };
        var igdb = new IgdbApiService(
            new IgdbOptions(Id, Secret), new HttpClient(handler), cache);
        ApiTestResult result = await igdb.TestConnectionAsync();
        Assert.True(result.Success);
        Assert.Null(cache.Get("igdb", "search:v084:minecraft")); // négatif parti
        Assert.NotNull(cache.Get("igdb", "search:v084:roblox")); // positif gardé
    }

    [Fact]
    public async Task Cles_appliquees_sans_redemarrage()
    {
        // Fournisseur relu à chaque usage : sauvegarde Paramètres
        // visible par un service déjà démarré (arrière-plan).
        var current = new ApiCredentials(null, null, null);
        var handler = new StubHandler
        {
            Respond = request => request.RequestUri!.Host.Contains("twitch")
                ? Json(HttpStatusCode.OK,
                    "{\"access_token\":\"jeton-factice\",\"expires_in\":3600}")
                : Json(HttpStatusCode.OK, "[{\"id\":1942,\"name\":\"Minecraft\"}]")
        };
        var igdb = new IgdbApiService(
            () => new IgdbOptions(current.IgdbClientId, current.IgdbClientSecret),
            new HttpClient(handler));
        Assert.False(igdb.IsConfigured);
        current = new ApiCredentials(Id, Secret, null);
        Assert.True(igdb.IsConfigured);
        Assert.Single(await igdb.SearchGamesAsync("Minecraft"));
    }

    [Theory]
    [InlineData(401, SteamGridFailureKind.InvalidKey)]
    [InlineData(403, SteamGridFailureKind.InvalidKey)]
    [InlineData(429, SteamGridFailureKind.RateLimited)]
    [InlineData(500, SteamGridFailureKind.ServerError)]
    [InlineData(503, SteamGridFailureKind.ServerError)]
    [InlineData(400, SteamGridFailureKind.BadRequest)]
    public void SteamGrid_classification_http(
        int status, SteamGridFailureKind expected) =>
        Assert.Equal(expected, SteamGridDbApiService.ClassifyStatus(status));

    [Fact]
    public async Task SteamGrid_cle_invalide_placeholder_pas_de_cache_negatif()
    {
        Directory.CreateDirectory(_root);
        var db = new LumizDatabase(_root);
        db.Initialize();
        var cache = new DatabaseMetadataCache(db);
        var handler = new StubHandler
        {
            Respond = _ => Json(HttpStatusCode.Unauthorized,
                "{\"success\":false,\"errors\":[\"Invalid API key\"]}")
        };
        var sgdb = new SteamGridDbApiService(
            new SteamGridDbOptions(SgKey), Path.Combine(_root, "Covers"),
            new HttpClient(handler), cache);
        // Jaquette : null (placeholder), jamais d'exception bloquante.
        Assert.Null(await sgdb.DownloadCoverAsync("Minecraft"));
        Assert.Equal(SteamGridFailureKind.InvalidKey, sgdb.LastFailure!.Kind);
        // Aucun cache négatif écrit sur échec : retry possible.
        Assert.Null(cache.Get("steamgriddb", "cover:minecraft"));
        ApiTestResult test = await sgdb.TestConnectionAsync();
        Assert.False(test.Success);
        Assert.Equal(401, test.HttpStatus);
        Assert.DoesNotContain(SgKey, test.Message);
    }

    [Fact]
    public async Task SteamGrid_reseau_et_429_distinques()
    {
        var network = new SteamGridDbApiService(
            new SteamGridDbOptions(SgKey), _root,
            new HttpClient(new StubHandler
            {
                Respond = _ => throw new HttpRequestException("DNS")
            }));
        ApiTestResult netResult = await network.TestConnectionAsync();
        Assert.False(netResult.Success);
        Assert.Contains("Pas de connexion", netResult.Message);

        var limited = new SteamGridDbApiService(
            new SteamGridDbOptions(SgKey), _root,
            new HttpClient(new StubHandler
            {
                Respond = _ => Json(HttpStatusCode.TooManyRequests, "{}")
            }));
        ApiTestResult limitResult = await limited.TestConnectionAsync();
        Assert.Equal(429, limitResult.HttpStatus);
        Assert.Contains("429", limitResult.Message);
    }

    [Fact]
    public async Task SteamGrid_test_ok_invalide_cache_negatif()
    {
        Directory.CreateDirectory(_root);
        var db = new LumizDatabase(_root);
        db.Initialize();
        var cache = new DatabaseMetadataCache(db);
        cache.Set("steamgriddb", "cover:minecraft", "{}", TimeSpan.FromDays(30));
        var sgdb = new SteamGridDbApiService(
            new SteamGridDbOptions(SgKey), Path.Combine(_root, "Covers"),
            new HttpClient(new StubHandler
            {
                Respond = _ => Json(HttpStatusCode.OK,
                    "{\"success\":true,\"data\":[{\"id\":123}]}")
            }), cache);
        ApiTestResult result = await sgdb.TestConnectionAsync();
        Assert.True(result.Success);
        Assert.Null(cache.Get("steamgriddb", "cover:minecraft"));
    }

    [Fact]
    public async Task SteamGrid_sans_cle_cause_absente()
    {
        var sgdb = new SteamGridDbApiService(
            new SteamGridDbOptions(null), _root);
        ApiTestResult result = await sgdb.TestConnectionAsync();
        Assert.False(result.Success);
        Assert.Contains("absente", result.Message);
        Assert.Null(await sgdb.DownloadCoverAsync("Minecraft"));
        Assert.Equal(SteamGridFailureKind.MissingKey, sgdb.LastFailure!.Kind);
    }

    [Fact]
    public void Version_098_partout()
    {
        foreach (string[] parts in new[]
                 {
                     new[] { "LumizLauncher", "LumizLauncher.csproj" },
                     new[] { "LumizLauncher.Uninstall",
                         "LumizLauncher.Uninstall.csproj" },
                     new[] { "installer", "InstallLauncher",
                         "InstallLauncher.csproj" },
                     new[] { "installer", "UninstallLauncher",
                         "UninstallLauncher.csproj" }
                 })
        {
            string csproj = ReadRepo(parts);
            Assert.Contains("<Version>10.0.0</Version>", csproj);
            Assert.Contains("<AssemblyVersion>10.0.0.0</AssemblyVersion>", csproj);
            Assert.Contains("<FileVersion>10.0.0.0</FileVersion>", csproj);
        }
    }

    [Fact]
    public void Parametres_champs_masques_et_tests()
    {
        string settings = ReadRepo(
            "LumizLauncher", "UI", "Settings", "SettingsView.xaml.cs");
        Assert.Contains("Clés API (IGDB / SteamGridDB)", settings);
        Assert.Contains("PasswordBox", settings);
        Assert.Contains("Tester IGDB", settings);
        Assert.Contains("Tester SteamGridDB", settings);
        Assert.Contains("Enregistrer les clés", settings);
        string store = ReadRepo(
            "LumizLauncher", "Core", "Services", "ApiCredentials.cs");
        Assert.Contains("CryptProtectData", store); // DPAPI CurrentUser
        Assert.Contains("CurrentUser", store);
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
