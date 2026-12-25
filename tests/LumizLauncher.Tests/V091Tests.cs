using System.Net;
using System.Text;
using LumizLauncher.Core.Services;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v0.9.1 : vue admin bugs saveur Liam seulement. Public =
/// signaler seulement, aucun code admin ; Liam = voir, aucun
/// bouton signaler. Endpoint admin boucle locale/Tailscale,
/// token Bearer, lu/résolu sans suppression.
/// </summary>
public sealed class V091Tests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v091-" + Guid.NewGuid().ToString("N"));

    public V091Tests() => Directory.CreateDirectory(_root);
    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private sealed class Handler(
        Func<HttpRequestMessage, HttpResponseMessage> respond)
        : HttpMessageHandler
    {
        public HttpRequestMessage? Last;
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Last = request;
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };

    [Fact]
    public void Saveur_liam_admin_sans_signaler()
    {
        Assert.True(AppIdentity.BugAdminEnabled);
        Assert.False(AppIdentity.BugReportEnabled);
        Assert.Equal("Lumiz Launcher", AppIdentity.DefaultDisplayName);
    }

    [Fact]
    public void Admin_exclu_du_binaire_public_signaler_exclu_de_liam()
    {
        string root = FindRepoRoot();
        string csproj = File.ReadAllText(Path.Combine(
            root, "LumizLauncher", "LumizLauncher.csproj"));
        Assert.Contains("BugAdminService.cs", csproj);
        Assert.Contains("BugAdminWindow.cs", csproj);
        Assert.Contains("'$(LauncherFlavor)'=='Public'", csproj);
        string identity = File.ReadAllText(Path.Combine(
            root, "LumizLauncher", "Core", "Services", "AppIdentity.cs"));
        Assert.Contains("BugAdminEnabled = false", identity);
        Assert.Contains("BugAdminEnabled = true", identity);
        string settings = File.ReadAllText(Path.Combine(
            root, "LumizLauncher", "UI", "Settings", "SettingsView.xaml.cs"));
        Assert.Contains("AddBugAdminSection", settings);
        Assert.Contains("Voir les bugs signalés", settings);
        Assert.Contains("<Version>10.0.0</Version>", csproj);
    }

    [Theory]
    [InlineData("http://localhost:8765/launcher/admin/bug-reports", true)]
    [InlineData("http://127.0.0.1:8765/launcher/admin/bug-reports", true)]
    [InlineData("https://serveur.exemple.ts.net/launcher/admin/bug-reports", true)]
    [InlineData("http://100.100.1.2:8765/launcher/admin/bug-reports", true)]
    [InlineData("https://example.com/launcher/admin/bug-reports", false)]
    [InlineData("http://192.168.1.10:8765/launcher/admin/bug-reports", false)]
    [InlineData("https://user:pass@localhost/launcher/admin/bug-reports", false)]
    [InlineData("", false)]
    public void Endpoint_admin_boucle_locale_ou_tailscale_seulement(
        string candidate, bool expected) =>
        Assert.Equal(expected,
            BugAdminService.TryValidateAdminEndpoint(candidate, out _));

    [Fact]
    public async Task Non_configure_etat_honnete_aucun_rapport_invente()
    {
        var service = new BugAdminService(_root, null, null);
        BugAdminResult result = await service.FetchReportsAsync();
        Assert.Equal(BugAdminOutcome.NotConfigured, result.Outcome);
        Assert.Empty(result.Reports);
        Assert.Contains("non connectée", result.UserMessage);
    }

    [Fact]
    public async Task Lecture_admin_token_bearer_et_champs_minimaux()
    {
        var handler = new Handler(_ => Json(
            "{\"reports\":[{\"reportId\":\"3f6b2c1e-0000-4000-8000-000000000000\"," +
            "\"appVersion\":\"0.9.0\",\"message\":\"ça plante\",\"submittedAtUtc\":\"2026-12-24T09:00:00Z\"," +
            "\"receivedAtUtc\":\"2026-12-24T09:01:00Z\",\"status\":\"new\",\"sourceHash\":\"secret\"}]}"));
        var service = new BugAdminService(_root,
            "http://localhost:8765/launcher/admin/bug-reports",
            "token-de-test", handler);
        BugAdminResult result = await service.FetchReportsAsync();
        Assert.Equal(BugAdminOutcome.Ok, result.Outcome);
        Assert.Single(result.Reports);
        Assert.Equal("ça plante", result.Reports[0].Message);
        Assert.Equal("Bearer", handler.Last!.Headers.Authorization!.Scheme);
        Assert.Equal("token-de-test",
            handler.Last.Headers.Authorization.Parameter);
    }

    [Fact]
    public async Task Token_refuse_401_explique()
    {
        var handler = new Handler(_ => Json("{}", HttpStatusCode.Unauthorized));
        var service = new BugAdminService(_root,
            "http://localhost:8765/launcher/admin/bug-reports",
            "mauvais", handler);
        BugAdminResult result = await service.FetchReportsAsync();
        Assert.Equal(BugAdminOutcome.Unauthorized, result.Outcome);
        Assert.Empty(result.Reports);
    }

    [Fact]
    public async Task Marquer_lu_resolu_patch_sans_suppression()
    {
        var methods = new List<HttpMethod>();
        var handler = new Handler(req =>
        {
            methods.Add(req.Method);
            return Json("{}");
        });
        var service = new BugAdminService(_root,
            "http://localhost:8765/launcher/admin/bug-reports",
            "token-de-test", handler);
        Assert.True(await service.SetStatusAsync(
            "3f6b2c1e-0000-4000-8000-000000000000",
            BugAdminService.StatusRead));
        Assert.True(await service.SetStatusAsync(
            "3f6b2c1e-0000-4000-8000-000000000000",
            BugAdminService.StatusResolved));
        Assert.All(methods, m => Assert.Equal(HttpMethod.Patch, m));
        Assert.False(await service.SetStatusAsync(
            "3f6b2c1e-0000-4000-8000-000000000000", "deleted"));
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
        throw new InvalidOperationException("Racine introuvable");
    }
}
