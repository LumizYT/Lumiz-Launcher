using System.Globalization;
using System.Text.Json;
using LumizLauncher.Modules.GamingHub.Models;
using Microsoft.Extensions.Configuration;
using System.Net.Http;

namespace LumizLauncher.Modules.GamingHub.Services;

public class RawgApiService
{
    private readonly HttpClient _httpClient;
    private readonly string _apiKey;

    public RawgApiService()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<RawgApiService>()
            .Build();

        _apiKey = configuration["Rawg:ApiKey"]
            ?? throw new InvalidOperationException(
                "La clé API RAWG est introuvable.");

        _httpClient = new HttpClient
        {
            BaseAddress = new Uri("https://api.rawg.io/api/")
        };
    }

    public async Task<IReadOnlyList<GameEntry>> SearchGamesAsync(
        string gameName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(gameName))
            return Array.Empty<GameEntry>();

        var url = $"games?key={Uri.EscapeDataString(_apiKey)}" +
                  $"&search={Uri.EscapeDataString(gameName)}&page_size=10";

        using var response = await _httpClient.GetAsync(
            url, cancellationToken);

        response.EnsureSuccessStatusCode();

        await using var stream =
            await response.Content.ReadAsStreamAsync(cancellationToken);

        using var document = await JsonDocument.ParseAsync(
            stream, cancellationToken: cancellationToken);

        var games = new List<GameEntry>();

        if (!document.RootElement.TryGetProperty(
                "results", out var results))
            return games;

        foreach (var result in results.EnumerateArray())
        {
            var id = result.GetProperty("id").GetInt32();

            var name = result.TryGetProperty("name", out var nameElement)
                ? nameElement.GetString()
                : null;

            if (string.IsNullOrWhiteSpace(name))
                continue;

            var cover = result.TryGetProperty(
                "background_image", out var imageElement)
                ? imageElement.GetString()
                : null;

            var releaseDate = result.TryGetProperty(
                "released", out var dateElement)
                ? dateElement.GetString()
                : null;

            games.Add(new GameEntry
            {
                Name = name,
                Platform = "RAWG",
                PlatformGameId = id.ToString(),
                CoverImageUrl = cover,
                ReleaseDate = DateTime.TryParse(
                    releaseDate,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var date)
                        ? date
                        : null,
                VerificationSource = "RAWG",
                MetadataLastUpdated = DateTime.UtcNow
            });
        }

        return games;
    }

    public async Task<GameEntry?> GetGameDetailsAsync(
        string gameId,
        CancellationToken cancellationToken = default)
    {
        var url = $"games/{Uri.EscapeDataString(gameId)}" +
                  $"?key={Uri.EscapeDataString(_apiKey)}";

        using var response = await _httpClient.GetAsync(
            url, cancellationToken);

        response.EnsureSuccessStatusCode();

        await using var stream =
            await response.Content.ReadAsStreamAsync(cancellationToken);

        using var document = await JsonDocument.ParseAsync(
            stream, cancellationToken: cancellationToken);

        var root = document.RootElement;

        string? GetString(string property)
        {
            return root.TryGetProperty(property, out var element)
                ? element.GetString()
                : null;
        }

        List<string> GetNames(string property)
        {
            if (!root.TryGetProperty(property, out var element))
                return new List<string>();

            return element.EnumerateArray()
                .Select(item => item.TryGetProperty(
                    "name", out var name)
                        ? name.GetString()
                        : null)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name!)
                .ToList();
        }

        var game = new GameEntry
        {
            Name = GetString("name") ?? string.Empty,
            Description = GetString("description_raw"),
            Developer = string.Join(", ", GetNames("developers")),
            Publisher = string.Join(", ", GetNames("publishers")),
            Genres = GetNames("genres"),
            WebsiteUrl = GetString("website"),
            CoverImageUrl = GetString("background_image"),
            Platform = "RAWG",
            PlatformGameId = gameId,
            VerificationSource = "RAWG",
            MetadataLastUpdated = DateTime.UtcNow
        };

        var releaseDate = GetString("released");

        if (DateTime.TryParse(
            releaseDate,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date))
        {
            game.ReleaseDate = date;
        }

        return game;
    }
}