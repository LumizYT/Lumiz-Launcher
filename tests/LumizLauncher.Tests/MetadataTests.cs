using System.Net;
using System.Text;
using LumizLauncher.Core.Data;
using LumizLauncher.Modules.GamingHub.Models;
using LumizLauncher.Modules.GamingHub.Services;
using LumizLauncher.Modules.GamingHub.Services.Metadata;
using Xunit;

namespace LumizLauncher.Tests;

public sealed class MetadataTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-meta-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string> _respond;
        public int Calls;
        public List<string> Urls = new();
        public FakeHandler(Func<HttpRequestMessage, string> respond) => _respond = respond;
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Urls.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_respond(request), Encoding.UTF8, "application/json")
            });
        }
    }

    private const string IgdbPayload = """
        [{"id":1942,"name":"Minecraft","summary":"Sandbox.",
          "first_release_date":1321315200,"rating":84.0,"rating_count":500,
          "genres":[{"name":"Sandbox"}],
          "involved_companies":[
            {"company":{"name":"Mojang Studios"},"developer":true,"publisher":false},
            {"company":{"name":"Mojang"},"developer":false,"publisher":true}],
          "cover":{"url":"//images.igdb.com/igdb/image/upload/t_thumb/co49x5.jpg"},
          "websites":[{"url":"https://minecraft.net"}]}]
        """;

    private static FakeHandler IgdbHandler() => new(request =>
        request.RequestUri!.Host.Contains("twitch")
            ? """{"access_token":"fake-token","expires_in":3600}"""
            : IgdbPayload);

    [Fact]
    public async Task Igdb_recherche_parse_et_cache_sqlite()
    {
        Directory.CreateDirectory(_root);
        var db = new LumizDatabase(_root);
        var handler = IgdbHandler();
        var igdb = new IgdbApiService(
            new IgdbOptions("fake-client-id-0001", "fake-client-secret-0001"),
            new HttpClient(handler), new DatabaseMetadataCache(db));

        var games = await igdb.SearchGamesAsync("Minecraft");
        Assert.Single(games);
        Assert.Equal("Minecraft", games[0].Name);
        Assert.Equal("Mojang", games[0].Publisher);
        Assert.Equal("1942", games[0].IgdbGameId);
        Assert.Null(games[0].PlatformGameId);
        Assert.Contains("t_cover_big", games[0].CoverImageUrl);
        int callsAfterFirst = handler.Calls;

        var again = await igdb.SearchGamesAsync("Minecraft");
        Assert.Single(again);
        Assert.Equal(callsAfterFirst, handler.Calls); // servi par le cache lumiz.db
    }

    [Fact]
    public async Task Igdb_sans_cles_message_clair()
    {
        var igdb = new IgdbApiService(new IgdbOptions(null, null));
        Assert.False(igdb.IsConfigured);
        var ex = await Assert.ThrowsAsync<IgdbUnavailableException>(
            () => igdb.SearchGamesAsync("Minecraft"));
        Assert.Equal(IgdbFailureKind.MissingKeys, ex.Kind);
        Assert.Contains("Paramètres", ex.Message);
        Assert.Contains("Tester IGDB", ex.Message);
    }

    [Fact]
    public async Task SteamGridDb_sans_cle_repli_propre()
    {
        var sgdb = new SteamGridDbApiService(new SteamGridDbOptions(null), _root);
        Assert.False(sgdb.IsConfigured);
        Assert.Null(await sgdb.FindCoverAsync("Minecraft"));
        Assert.Null(await sgdb.DownloadCoverAsync("Minecraft"));
    }

    [Fact]
    public async Task SteamGridDb_jaquette_et_cache_image()
    {
        var handler = new FakeHandler(request =>
        {
            string url = request.RequestUri!.ToString();
            if (url.Contains("search/autocomplete"))
                return """{"success":true,"data":[{"id":123,"name":"Minecraft"}]}""";
            if (url.Contains("grids/game"))
                return """{"success":true,"data":[{"url":"https://cdn.example.test/cover.png","thumb":"https://cdn.example.test/thumb.png"}]}""";
            return "fake-image-bytes";
        });
        var sgdb = new SteamGridDbApiService(
            new SteamGridDbOptions("fake-steamgrid-key-0001"), Path.Combine(_root, "Covers"),
            new HttpClient(handler));

        var artwork = await sgdb.FindCoverAsync("Minecraft");
        Assert.NotNull(artwork);
        Assert.Equal("https://cdn.example.test/cover.png", artwork!.Url);

        string? path = await sgdb.DownloadCoverAsync("Minecraft");
        Assert.NotNull(path);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Reconnaissance_exacte_steam_confirmee()
    {
        var igdb = new IgdbApiService(
            new IgdbOptions("fake-client-id-0001", "fake-client-secret-0001"), new HttpClient(IgdbHandler()));
        var recognition = new GameRecognitionService(igdb);
        var app = new GameEntry
        {
            Name = "Minecraft",
            ExecutablePath = @"C:\Program Files (x86)\Steam\steamapps\common\Minecraft\mc.exe",
            InstallPath = @"C:\Program Files (x86)\Steam\steamapps\common\Minecraft",
            InstalledPublisher = "Mojang"
        };
        var results = await recognition.RecognizeApplicationsAsync(new[] { app });
        Assert.Single(results);
        Assert.Equal(GameRecognitionDecision.Game, results[0].Recognition.Decision);
        Assert.True(results[0].Recognition.Confidence >= 0.95);
        Assert.Equal("Minecraft", results[0].Recognition.MatchedGame!.Name);
    }

    [Fact]
    public async Task Reconnaissance_sans_cles_igdb_erreur_claire()
    {
        // v0.9.7 : plus d'exception globale, cause exacte par candidat,
        // conservé sans décision pour le prochain scan.
        var recognition = new GameRecognitionService(
            new IgdbApiService(new IgdbOptions(null, null)));
        var results = await recognition.RecognizeApplicationsAsync(
            new[] { new GameEntry { Name = "X", ExecutablePath = @"C:\Jeux\X\x.exe" } });
        Assert.Single(results);
        Assert.Equal(GameRecognitionDecision.Unavailable, results[0].Recognition.Decision);
        Assert.Equal(IgdbFailureKind.MissingKeys, results[0].Recognition.UnavailableKind);
        Assert.Contains("IGDB", results[0].Recognition.Reason);
    }

    [Fact]
    public void Detection_boutique_depuis_chemin()
    {
        Assert.Equal("Steam", GameRecognitionService.DetectStore(new GameEntry
            { InstallPath = @"D:\Steam\steamapps\common\Jeu" }));
        Assert.Equal("Epic Games", GameRecognitionService.DetectStore(new GameEntry
            { InstallPath = @"C:\Program Files\Epic Games\Jeu" }));
        Assert.Equal("GOG", GameRecognitionService.DetectStore(new GameEntry
            { InstallPath = @"C:\GOG Games\Jeu" }));
        Assert.Null(GameRecognitionService.DetectStore(new GameEntry
            { InstallPath = @"C:\Jeux\Jeu" }));
    }

    [Fact]
    public void Cache_metadonnees_expiration()
    {
        Directory.CreateDirectory(_root);
        var db = new LumizDatabase(_root);
        db.SetMetadataCache("igdb", "search:x", "[]", TimeSpan.FromHours(1));
        Assert.Equal("[]", db.GetMetadataCache("igdb", "search:x"));
        db.SetMetadataCache("igdb", "search:y", "[]", TimeSpan.FromHours(-1));
        Assert.Null(db.GetMetadataCache("igdb", "search:y"));
    }
}
